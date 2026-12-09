using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Roofix.Core.Engine;
using Roofix.Core.Export;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Intelligence;
using Roofix.Core.Model;
using Roofix.Core.Quantities;
using Roofix.Core.Settings;
using Roofix.Core.Validation;
using Roofix.Revit.Infrastructure;
using Roofix.Revit.Services;
using Roofix.Revit.UI;

namespace Roofix.Revit.Commands;

/// <summary>Base de todos os comandos: trata cancelamento e erros, registra log e garante documento de projeto.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public abstract class RoofixCommand : IExternalCommand
{
    protected virtual bool NeedsProject => true;

    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        try
        {
            if (NeedsProject)
            {
                var doc = data.Application.ActiveUIDocument?.Document;
                if (doc == null) { TaskDialog.Show("Roofix", "Abra um projeto do Revit."); return Result.Cancelled; }
                if (doc.IsFamilyDocument) { TaskDialog.Show("Roofix", "O Roofix trabalha em projetos, não em famílias."); return Result.Cancelled; }
                if (doc.IsReadOnly) { TaskDialog.Show("Roofix", "O projeto está somente leitura."); return Result.Cancelled; }
            }
            App.Suppress = true;
            return Run(data.Application);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        catch (OperationCanceledException) { return Result.Cancelled; }
        catch (Exception ex)
        {
            Session.Log($"{GetType().Name}: {ex}");
            var td = new TaskDialog("Roofix")
            {
                MainInstruction = "Ocorreu um erro inesperado.",
                MainContent = ex.Message,
                ExpandedContent = ex.ToString(),
                FooterText = "Registro: " + Session.LogFile
            };
            td.Show();
            return Result.Failed;
        }
        finally { App.Suppress = false; }
    }

    protected abstract Result Run(UIApplication app);

    protected static Document Doc(UIApplication app) => app.ActiveUIDocument.Document;

    /// <summary>Telhados alvo: seleção atual (ou elementos Roofix → seu telhado); se nada estiver selecionado retorna null (= todos).</summary>
    protected static HashSet<string> SelectedRoofIds(UIDocument uidoc, ProjectData pd)
    {
        var ids = new HashSet<string>();
        foreach (var id in uidoc.Selection.GetElementIds())
        {
            var e = uidoc.Document.GetElement(id);
            if (e == null) continue;
            if (RoofReader.IsRoofLike(e)) ids.Add(e.UniqueId);
            var tag = Storage.Read(e);
            if (tag != null) { var lot = pd.Lots.FirstOrDefault(l => l.Id == tag.Lot); if (lot != null) ids.Add(lot.RoofId); }
        }
        return ids.Count == 0 ? null : ids;
    }
}

/// <summary>Comando de uma ferramenta de geração.</summary>
public abstract class ToolCommand : RoofixCommand
{
    protected abstract string ToolId { get; }
    protected override Result Run(UIApplication app) => Workflow.Run(app, new[] { ToolId });
}

[Transaction(TransactionMode.Manual)]
public sealed class CmdEstrutura : ToolCommand { protected override string ToolId => Tools.Estrutura; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdCobertura : ToolCommand { protected override string ToolId => Tools.Cobertura; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdCumeeira : ToolCommand { protected override string ToolId => Tools.Cumeeira; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdDrenagem : ToolCommand { protected override string ToolId => Tools.Drenagem; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdLaje : ToolCommand { protected override string ToolId => Tools.Laje; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdPlatibanda : ToolCommand { protected override string ToolId => Tools.Platibanda; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdLanternim : ToolCommand { protected override string ToolId => Tools.Lanternim; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdVentilacao : ToolCommand { protected override string ToolId => Tools.Ventilacao; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdTelhadoVerde : ToolCommand { protected override string ToolId => Tools.TelhadoVerde; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdInvertida : ToolCommand { protected override string ToolId => Tools.Invertida; }

/// <summary>Gerar tudo: assistente com modelo pronto + comando em português + conjunto de ferramentas.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdGerarTudo : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var roofs = Picker.Roofs(uidoc, true);
        if (roofs.Count == 0) return Result.Cancelled;
        uidoc.Selection.SetElementIds(roofs.Select(r => r.Id).ToList());
        var m = RoofReader.Analyze(uidoc.Document, roofs[0], out _);
        if (m.Planes.Count == 0) { TaskDialog.Show("Roofix", "O telhado selecionado não tem faces superiores planas."); return Result.Cancelled; }
        var pd = Storage.Load(uidoc.Document);
        var w = new AssistantWindow(Session.AllPresets(), Storage.Template(pd), RoofixEngine.DefaultSet(m), Session.Catalog,
            Session.Usage.FavoriteTools(5).Where(t => !t.Contains('+')));
        if (Theme.ShowModal(w, app.MainWindowHandle) != true) return Result.Cancelled;
        return Workflow.Run(app, w.ToolIds, w.Cover, "Gerar cobertura completa");
    }
}

static class TakeoffJson
{
    static readonly JsonSerializerOptions O = new()
    {
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    public static string Write(Takeoff t) { try { return JsonSerializer.Serialize(t, O); } catch { return null; } }
    public static Takeoff Read(string s) { try { return string.IsNullOrEmpty(s) ? null : JsonSerializer.Deserialize<Takeoff>(s, O); } catch { return null; } }
}

/// <summary>Quantitativos, custos, romaneio, plano de corte, etapas e exportação.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdQuantitativos : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var pd = Storage.Load(doc);
        LotService.Purge(doc, pd);
        var roofIds = SelectedRoofIds(uidoc, pd);
        var lots = pd.Lots.Where(l => roofIds == null || roofIds.Contains(l.RoofId)).ToList();
        if (lots.Count == 0) { TaskDialog.Show("Roofix", "Nenhum elemento gerado pelo Roofix" + (roofIds == null ? " neste projeto." : " no telhado selecionado.")); return Result.Cancelled; }
        var results = lots.Select(l => ResultStore.Deserialize(l.ResultJson)).Where(r => r != null).ToList();
        double area = 0;
        foreach (var rid in lots.Select(l => l.RoofId).Distinct())
        {
            var roof = doc.GetElement(rid);
            if (roof == null) continue;
            try { area += RoofReader.Analyze(doc, roof, out _).TotalArea; } catch { }
        }
        var tpl = Storage.Template(pd);
        var elements = results.SelectMany(r => r.Elements).ToList();
        var t = QuantityEngine.Build(elements, results.SelectMany(r => r.Items), Session.Catalog, tpl.General, area);
        var previous = roofIds == null ? TakeoffJson.Read(pd.LastTakeoffJson) : null;
        var title = roofIds == null ? doc.Title : string.Join(", ", lots.Select(l => l.RoofName).Distinct());
        var w = new ResultsWindow(t, title, (folder, dstv) =>
        {
            try
            {
                var files = Exporters.ExportAll(t, elements, Session.Catalog, title, folder, dstv, tpl.Framing.SteelGrade);
                if (Theme.Ask($"{files.Count} arquivo(s) exportado(s) em:\n{folder}\n\nAbrir a pasta?") == System.Windows.MessageBoxResult.Yes)
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Session.Log("Exportar: " + ex); Theme.Inform("Não foi possível exportar: " + ex.Message + "\nVerifique se algum arquivo está aberto no Excel."); }
        }, previous);
        Theme.ShowModal(w, app.MainWindowHandle);
        if (roofIds == null)
        {
            var json = TakeoffJson.Write(t);
            if (json != null && json != pd.LastTakeoffJson)
            {
                using var tr = new Transaction(doc, "Roofix: guardar quantitativo");
                tr.Start();
                pd.LastTakeoffJson = json;
                Storage.Save(doc, pd);
                tr.Commit();
            }
        }
        return Result.Succeeded;
    }
}

/// <summary>Validação: regras técnicas, completude, regras do escritório e checklist.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdValidar : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var pd = Storage.Load(doc);
        LotService.Purge(doc, pd);
        var roofIds = SelectedRoofIds(uidoc, pd) ?? pd.Lots.Select(l => l.RoofId).ToHashSet();
        if (roofIds.Count == 0)
        {
            var picked = Picker.Roofs(uidoc, true);
            roofIds = picked.Select(p => p.UniqueId).ToHashSet();
            if (roofIds.Count == 0) return Result.Cancelled;
        }
        var tpl = Storage.Template(pd);
        var issues = new List<Issue>();
        var checklist = new List<ChecklistItem>();
        foreach (var rid in roofIds)
        {
            var roof = doc.GetElement(rid);
            if (roof == null) continue;
            var m = RoofReader.Analyze(doc, roof, out _);
            var results = LotService.Results(pd, rid);
            var t = QuantityEngine.Build(results.SelectMany(r => r.Elements), results.SelectMany(r => r.Items), Session.Catalog, tpl.General, m.TotalArea);
            var lotTpl = pd.Lots.Where(l => l.RoofId == rid && l.TemplateJson != null).Select(l => CoverTemplate.FromJson(l.TemplateJson)).FirstOrDefault() ?? tpl;
            foreach (var i in Validator.Run(m, results, lotTpl, Session.Catalog, t, pd.OfficeRules))
            {
                if (roofIds.Count > 1) i.Message = $"[{roof.Name}] {i.Message}";
                issues.Add(i);
            }
            var work = lotTpl.Framing.System.ToString().Contains("Aco", StringComparison.OrdinalIgnoreCase) && m.ProjectedArea > 300 ? "galpão industrial" : "residencial";
            foreach (var c in Validator.Checklist(work, m, results))
            {
                if (roofIds.Count > 1) c.Text = $"[{roof.Name}] {c.Text}";
                checklist.Add(c);
            }
        }
        var w = new ValidationWindow(issues, checklist, pd.OfficeRules, keys =>
        {
            var keySet = keys.ToHashSet();
            var ids = pd.Lots.SelectMany(l => l.Elements.Where(kv => keySet.Contains(kv.Key))).Select(kv => doc.GetElement(kv.Value)).Where(e => e != null).Select(e => e.Id).ToList();
            if (ids.Count > 0) { uidoc.Selection.SetElementIds(ids); try { uidoc.ShowElements(ids); } catch { } }
        });
        Theme.ShowModal(w, app.MainWindowHandle);
        if ((w.Rules ?? "") != (pd.OfficeRules ?? ""))
        {
            var bad = Validator.EvaluateRules(w.Rules, new Dictionary<string, double>()).Where(i => i.Code == "REGRA_INVALIDA").ToList();
            if (bad.Count > 0) TaskDialog.Show("Roofix", "Regras com erro de sintaxe:\n" + string.Join("\n", bad.Select(b => b.Message)));
            using var tr = new Transaction(doc, "Roofix: regras do escritório");
            tr.Start();
            pd.OfficeRules = w.Rules;
            Storage.Save(doc, pd);
            tr.Commit();
        }
        return Result.Succeeded;
    }
}

/// <summary>Gerenciador de lotes.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdLotes : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var pd = Storage.Load(doc);
        LotService.Purge(doc, pd);
        if (pd.Lots.Count == 0) { TaskDialog.Show("Roofix", "Nenhum lote gerado neste projeto."); return Result.Cancelled; }
        var rows = pd.Lots.OrderBy(l => l.RoofName).ThenBy(l => l.Tool).Select(l => new LotRow
        {
            Id = l.Id, Ferramenta = l.Tool, Telhado = l.RoofName + (doc.GetElement(l.RoofId) == null ? " (excluído)" : ""),
            Elementos = l.Elements.Count + l.Natives.Count,
            Alertas = l.Errors > 0 ? $"{l.Errors} erro(s)" : l.Warnings > 0 ? $"{l.Warnings} atenção" : "—",
            Atualizado = l.Updated.ToString("dd/MM/yyyy HH:mm"),
            Resumo = string.Join(" · ", l.Summary.Take(4).Select(kv => $"{kv.Key}: {kv.Value}"))
        }).ToList();
        var w = new LotsWindow(rows);
        if (Theme.ShowModal(w, app.MainWindowHandle) != true) return Result.Cancelled;
        var lots = w.Action == "regenerar-todos" ? pd.Lots.ToList() : pd.Lots.Where(l => w.SelectedIds.Contains(l.Id)).ToList();
        var ids = lots.SelectMany(l => LotService.ElementIds(doc, l)).ToList();
        switch (w.Action)
        {
            case "selecionar":
                uidoc.Selection.SetElementIds(ids);
                if (ids.Count > 0) try { uidoc.ShowElements(ids); } catch { }
                return Result.Succeeded;
            case "isolar":
            {
                if (ids.Count == 0) return Result.Cancelled;
                var v = uidoc.ActiveView;
                using var t = new Transaction(doc, "Roofix: isolar");
                t.Start();
                try { v.IsolateElementsTemporary(ids); } catch { TaskDialog.Show("Roofix", "A vista ativa não permite isolar elementos."); }
                t.Commit();
                return Result.Succeeded;
            }
            case "travar":
            case "destravar":
            {
                using var t = new Transaction(doc, "Roofix: " + w.Action);
                t.Start();
                foreach (var id in ids) { var e = doc.GetElement(id); if (e is DirectShape or FamilyInstance) Storage.SetLocked(e, w.Action == "travar"); }
                t.Commit();
                TaskDialog.Show("Roofix", $"{ids.Count} elemento(s) {(w.Action == "travar" ? "travado(s)" : "destravado(s)")}.");
                return Result.Succeeded;
            }
            case "excluir":
            {
                using var t = new Transaction(doc, "Roofix: excluir lote");
                WarningSwallower.Attach(t);
                t.Start();
                int n = 0;
                foreach (var l in lots) n += LotService.Delete(doc, pd, l, keepLocked: true);
                Storage.Save(doc, pd);
                t.Commit();
                TaskDialog.Show("Roofix", $"{n} elemento(s) excluído(s).");
                return Result.Succeeded;
            }
            default:
            {
                ApplyReport rep;
                Workflow.PrebakeFamilies(doc, lots, pd);
                using (var tg = new TransactionGroup(doc, "Roofix: regenerar"))
                {
                    tg.Start();
                    using (var t0 = new Transaction(doc, "Roofix: parâmetros")) { t0.Start(); SharedParams.Ensure(doc); t0.Commit(); }
                    using var t = new Transaction(doc, "Roofix: regenerar");
                    WarningSwallower.Attach(t);
                    t.Start();
                    rep = Workflow.Regenerate(doc, Workflow.Ordered(lots), pd);
                    Storage.Save(doc, pd);
                    if (t.Commit() != TransactionStatus.Committed) { tg.RollBack(); TaskDialog.Show("Roofix", "Não foi possível regenerar."); return Result.Failed; }
                    tg.Assimilate();
                }
                TaskDialog.Show("Roofix", "Regeneração concluída: " + rep + (rep.Messages.Count > 0 ? "\n\n" + string.Join("\n", rep.Messages.Take(15)) : ""));
                return Result.Succeeded;
            }
        }
    }
}

/// <summary>Regenera todos os lotes do(s) telhado(s) selecionado(s) (ou do projeto).</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdRegenerar : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var pd = Storage.Load(doc);
        LotService.Purge(doc, pd);
        var roofIds = SelectedRoofIds(uidoc, pd);
        var lots = pd.Lots.Where(l => roofIds == null || roofIds.Contains(l.RoofId)).ToList();
        if (lots.Count == 0) { TaskDialog.Show("Roofix", "Nada para regenerar."); return Result.Cancelled; }
        if (roofIds == null && TaskDialog.Show("Roofix", $"Regenerar todos os {lots.Count} lotes do projeto?", TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No) != TaskDialogResult.Yes)
            return Result.Cancelled;
        ApplyReport rep;
        Workflow.PrebakeFamilies(doc, lots, pd);
        using (var tg = new TransactionGroup(doc, "Roofix: regenerar"))
        {
            tg.Start();
            using (var t0 = new Transaction(doc, "Roofix: parâmetros")) { t0.Start(); SharedParams.Ensure(doc); t0.Commit(); }
            using var t = new Transaction(doc, "Roofix: regenerar");
            WarningSwallower.Attach(t);
            t.Start();
            rep = Workflow.Regenerate(doc, Workflow.Ordered(lots), pd);
            Storage.Save(doc, pd);
            if (t.Commit() != TransactionStatus.Committed) { tg.RollBack(); return Result.Failed; }
            tg.Assimilate();
        }
        TaskDialog.Show("Roofix", "Regeneração concluída: " + rep + (rep.Messages.Count > 0 ? "\n\n" + string.Join("\n", rep.Messages.Take(15)) : ""));
        return Result.Succeeded;
    }
}

sealed class WaitCursor : IDisposable
{
    readonly System.Windows.Input.Cursor _old = System.Windows.Input.Mouse.OverrideCursor;
    public WaitCursor() => System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
    public void Dispose() => System.Windows.Input.Mouse.OverrideCursor = _old;
}

/// <summary>Configurações do projeto e modelos de cobertura.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdConfiguracoes : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var doc = Doc(app);
        var pd = Storage.Load(doc);
        var w = new TemplateWindow(Storage.Template(pd), Session.AllPresets(), Workflow.Choices(doc), Session.SavePreset);
        if (Theme.ShowModal(w, app.MainWindowHandle) != true || w.Result == null) return Result.Cancelled;
        using var t = new Transaction(doc, "Roofix: configurações");
        t.Start();
        pd.TemplateJson = w.Result.ToJson();
        Storage.Save(doc, pd);
        t.Commit();
        return Result.Succeeded;
    }
}

/// <summary>Abre o catálogo (perfis, telhas, preços…) para edição e recarrega.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdCatalogo : RoofixCommand
{
    protected override bool NeedsProject => false;
    protected override Result Run(UIApplication app)
    {
        var file = Session.EnsureCatalogFile();
        var td = new TaskDialog("Roofix")
        {
            MainInstruction = "Catálogo do Roofix",
            MainContent = "Perfis, telhas, calhas, condutores, camadas, classes de madeira, aços e preços ficam em:\n" + file,
            CommonButtons = TaskDialogCommonButtons.Close
        };
        td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Editar catálogo", "Abre o arquivo no editor de texto. Salve e volte aqui para recarregar.");
        td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Recarregar catálogo", "Lê novamente o arquivo (após editar).");
        td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, "Abrir pasta de dados", "Catálogo, modelos salvos e registro de erros.");
        switch (td.Show())
        {
            case TaskDialogResult.CommandLink1:
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{file}\"") { UseShellExecute = true });
                break;
            case TaskDialogResult.CommandLink2:
                Session.ReloadCatalog();
                TaskDialog.Show("Roofix", !string.IsNullOrEmpty(Session.Catalog.LoadError) ? "Erro no catálogo (usando o padrão): " + Session.Catalog.LoadError : $"Catálogo recarregado: {Session.Catalog.Profiles.Count} perfis, {Session.Catalog.Tiles.Count} telhas.");
                break;
            case TaskDialogResult.CommandLink3:
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Session.DataDir}\"") { UseShellExecute = true });
                break;
        }
        return Result.Succeeded;
    }
}

/// <summary>Colore as peças pela utilização estrutural na vista ativa (ou limpa).</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdColorir : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var view = uidoc.ActiveView;
        if (view is ViewSheet || view.ViewType is ViewType.Schedule or ViewType.DrawingSheet or ViewType.ProjectBrowser)
        { TaskDialog.Show("Roofix", "Abra uma vista de modelo (3D, planta ou corte)."); return Result.Cancelled; }
        var pd = Storage.Load(doc);
        var td = new TaskDialog("Roofix") { MainInstruction = "Colorir por utilização", MainContent = "Verde < 70% · Amarelo < 90% · Laranja ≤ 100% · Vermelho > 100% (reprovada)", CommonButtons = TaskDialogCommonButtons.Cancel };
        td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Colorir peças na vista ativa");
        td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Limpar cores");
        var ans = td.Show();
        if (ans != TaskDialogResult.CommandLink1 && ans != TaskDialogResult.CommandLink2) return Result.Cancelled;
        var util = new Dictionary<string, double>();
        foreach (var l in pd.Lots)
        {
            var r = ResultStore.Deserialize(l.ResultJson);
            if (r == null) continue;
            foreach (var e in r.Elements) if (e.Utilization > 0 && l.Elements.TryGetValue(e.Key, out var uid)) util[uid] = e.Utilization;
        }
        var solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().FirstOrDefault(f => f.GetFillPattern().IsSolidFill);
        int n = 0;
        using var t = new Transaction(doc, "Roofix: colorir");
        t.Start();
        foreach (var l in pd.Lots)
            foreach (var uid in l.Elements.Values)
            {
                var e = doc.GetElement(uid);
                if (e == null) continue;
                var ogs = new OverrideGraphicSettings();
                if (ans == TaskDialogResult.CommandLink1)
                {
                    if (!util.TryGetValue(uid, out var u)) continue;
                    var c = u > 1.0 ? new Color(198, 40, 40) : u > 0.9 ? new Color(239, 108, 0) : u > 0.7 ? new Color(249, 199, 39) : new Color(67, 160, 71);
                    ogs.SetProjectionLineColor(c);
                    if (solid != null) { ogs.SetSurfaceForegroundPatternId(solid.Id); ogs.SetSurfaceForegroundPatternColor(c); ogs.SetCutForegroundPatternId(solid.Id); ogs.SetCutForegroundPatternColor(c); }
                }
                try { view.SetElementOverrides(e.Id, ogs); n++; } catch { }
            }
        t.Commit();
        TaskDialog.Show("Roofix", ans == TaskDialogResult.CommandLink1 ? $"{n} peça(s) coloridas." : "Cores removidas.");
        return Result.Succeeded;
    }
}

/// <summary>Trava/destrava os elementos selecionados contra regeneração.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdTravar : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var els = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => e is DirectShape or FamilyInstance && Storage.Read(e) != null).ToList();
        if (els.Count == 0)
        {
            var refs = uidoc.Selection.PickObjects(ObjectType.Element, new RoofixFilter(), "Roofix: selecione as peças a travar/destravar e clique em Concluir");
            els = refs.Select(r => doc.GetElement(r)).ToList();
        }
        if (els.Count == 0) return Result.Cancelled;
        bool lockIt = !els.All(e => Storage.Read(e)?.Locked == true);
        using var t = new Transaction(doc, lockIt ? "Roofix: travar" : "Roofix: destravar");
        t.Start();
        foreach (var e in els) Storage.SetLocked(e, lockIt);
        t.Commit();
        TaskDialog.Show("Roofix", $"{els.Count} peça(s) {(lockIt ? "travada(s): não serão alteradas ao regenerar" : "destravada(s)")}.");
        return Result.Succeeded;
    }

    sealed class RoofixFilter : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is DirectShape or FamilyInstance && Storage.Read(e) != null;
        public bool AllowReference(Reference r, XYZ p) => true;
    }
}

/// <summary>Mostra/oculta o painel Roofix.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdPainel : RoofixCommand
{
    protected override bool NeedsProject => false;
    protected override Result Run(UIApplication app)
    {
        var pane = app.GetDockablePane(App.PaneId);
        if (pane == null) return Result.Failed;
        if (pane.IsShown()) pane.Hide(); else pane.Show();
        return Result.Succeeded;
    }
}

[Transaction(TransactionMode.Manual)]
public sealed class CmdSobre : RoofixCommand
{
    protected override bool NeedsProject => false;
    protected override Result Run(UIApplication app)
    {
        var v = typeof(App).Assembly.GetName().Version;
        var td = new TaskDialog("Roofix")
        {
            MainInstruction = $"Roofix {v?.ToString(3)}",
            MainContent = "Complemento ao telhado nativo do Revit: telhas do catálogo brasileiro em 3D ou textura, cumeeiras e espigões, madeiramento e ferragem com seção ideal (famílias do Revit), calhas paramétricas, rufos e condutores, corte de detalhamento, lajes impermeabilizadas, telhado verde, quantitativos, plano de corte e validação (NBR 7190, 8800, 14762, 10844, 6123, 15575).\n\n" +
                "Os dimensionamentos são estimativas de pré-projeto e devem ser verificados por profissional habilitado.",
            FooterText = "Dados e registro: " + Session.DataDir
        };
        td.Show();
        return Result.Succeeded;
    }
}

/// <summary>Disponibilidade: botões que precisam de projeto aberto.</summary>
public sealed class ProjectAvailability : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication app, CategorySet selected) => app.ActiveUIDocument?.Document is { IsFamilyDocument: false };
}

/// <summary>
/// Corte de detalhamento a partir do modelo: clique na borda (beiral) ou na cumeeira e o corte nasce perpendicular a ela,
/// recortado justo no detalhe, na escala e estilo escolhidos, nível de detalhe Fino e sem anotações.
/// </summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdCorte : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var roofs = Picker.Roofs(uidoc, false);
        if (roofs.Count == 0) return Result.Cancelled;
        var roof = roofs[0];
        var m = RoofReader.Analyze(doc, roof, out _);
        if (m.Planes.Count == 0) { TaskDialog.Show("Roofix", "O telhado selecionado não tem faces superiores planas."); return Result.Cancelled; }
        var pd = Storage.Load(doc);
        var tpl = Storage.Template(pd);
        var w = new SettingsWindow("Corte de detalhamento", "Desenho 2D: vista de desenho com hachuras por material e penas da NBR 6492, montada com as peças, a inclinação e o beiral deste telhado (sem textos nem cotas, a não ser que você peça). Corte do modelo: vista de corte do 3D gerado.",
            tpl.Detail, Workflow.Choices(doc));
        if (Theme.ShowModal(w, app.MainWindowHandle) != true) return Result.Cancelled;
        var s = tpl.Detail;
        // beiral real deste telhado: o do lote de madeiramento, se houver
        var overhang = tpl.Framing.Overhang;
        try
        {
            var fl = LotService.FindSingle(pd, Tools.Estrutura, roof.UniqueId);
            if (fl?.TemplateJson != null) overhang = CoverTemplate.FromJson(fl.TemplateJson).Framing.Overhang;
        }
        catch { }

        if (s.Mode == DetailMode.DesenhoComHachuras && s.Cut != DetailCut.Transversal)
            return Drafting(app, doc, pd, tpl, roof, m);
        if (s.Cut == DetailCut.Platibanda) s.Cut = DetailCut.Beiral; // no corte do modelo, a platibanda é o próprio beiral clicado

        var prompt = s.Cut switch
        {
            DetailCut.Beiral => "clique na borda do beiral onde passa o corte",
            DetailCut.Cumeeira => "clique na cumeeira onde passa o corte",
            _ => "clique na água do telhado onde passa o corte (perpendicular ao beiral mais próximo)"
        };
        Reference pick;
        try
        {
            pick = uidoc.Selection.PickObject(s.Cut == DetailCut.Transversal ? ObjectType.PointOnElement : ObjectType.Edge, new OnlyRoof(roof.Id), "Roofix: " + prompt);
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
        var gp = pick.GlobalPoint ?? (roof.GetGeometryObjectFromReference(pick) as Edge)?.Evaluate(0.5);
        if (gp == null) return Result.Cancelled;
        var click = Conv.V(gp);

        // aresta de referência
        bool Wanted(RoofEdge e) => s.Cut switch
        {
            DetailCut.Cumeeira => e.Type is EdgeType.Cumeeira || e.IsHorizontal && e.PlaneIds.Count > 1,
            _ => e.IsHorizontal && e.Type is EdgeType.Beiral or EdgeType.Borda
        };
        var edge = m.Edges.Where(Wanted).OrderBy(e => DistXY(click, e)).FirstOrDefault() ?? m.Edges.Where(e => e.IsHorizontal).OrderBy(e => DistXY(click, e)).FirstOrDefault();
        if (edge == null) { TaskDialog.Show("Roofix", "Nenhuma borda horizontal encontrada perto do clique."); return Result.Cancelled; }
        var d = (edge.B - edge.A).Horizontal.Normalize();
        var outward = s.Cut == DetailCut.Cumeeira ? Vec3.UnitZ.Cross(d).Normalize() : Roofix.Core.Covering.RoofGeometryHelpers.OutwardOf(m, edge).Horizontal.Normalize();
        // ponto do corte: projeção do clique na aresta (beiral/cumeeira) ou o próprio clique (transversal)
        var t = Math.Clamp((click - edge.A).Horizontal.Dot(d), 0.05, Math.Max(edge.Length - 0.05, 0.05));
        var at = s.Cut == DetailCut.Transversal ? click : edge.A + d * t;

        // eixos da vista: X = para fora (o beiral à direita), Y = vertical, Z = para o observador
        var bx = outward; var by = Vec3.UnitZ; var bz = bx.Cross(by).Normalize();
        double x0, x1, y0, y1;
        var mg = s.Margin;
        var ez = edge.A.Z;
        switch (s.Cut)
        {
            case DetailCut.Beiral:
                x0 = -(Math.Max(overhang, 0) + 0.6 + mg); x1 = 0.35 + mg;
                y0 = ez - 0.7 - mg; y1 = ez + 0.35 + mg;
                break;
            case DetailCut.Cumeeira:
                x0 = -(1.0 + mg); x1 = 1.0 + mg;
                y0 = ez - 1.0 - mg; y1 = ez + 0.35 + mg;
                break;
            default:
                var xs = m.Planes.SelectMany(p => p.Outer).Select(p => (p - at).Dot(bx)).ToList();
                x0 = xs.Min() - 0.5 - mg; x1 = xs.Max() + 0.5 + mg;
                y0 = m.LevelElevation - 0.4 - mg; y1 = m.MaxZ + 0.4 + mg;
                break;
        }
        var origin = new Vec3(at.X, at.Y, 0);

        View view = null;
        using (var tr = new Transaction(doc, "Roofix: corte de detalhamento"))
        {
            tr.Start();
            var types = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
            var detailType = types.FirstOrDefault(v => v.ViewFamily == ViewFamily.Detail);
            var sectionType = types.FirstOrDefault(v => v.ViewFamily == ViewFamily.Section);
            var box = new BoundingBoxXYZ
            {
                Transform = MakeTransform(origin, bx, by, bz),
                Min = new XYZ(Conv.ToFt(x0), Conv.ToFt(y0), -Conv.ToFt(s.Depth)),
                Max = new XYZ(Conv.ToFt(x1), Conv.ToFt(y1), Conv.ToFt(0.02))
            };
            ViewSection vs = null;
            if (detailType != null) try { vs = ViewSection.CreateDetail(doc, detailType.Id, box); } catch { vs = null; }
            if (vs == null && sectionType != null) vs = ViewSection.CreateSection(doc, sectionType.Id, box);
            if (vs == null) { tr.RollBack(); TaskDialog.Show("Roofix", "O projeto não tem tipo de vista de corte/detalhe."); return Result.Failed; }
            var kind = s.Cut switch { DetailCut.Beiral => "beiral", DetailCut.Cumeeira => "cumeeira", _ => "corte transversal" };
            var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name));
            var name = $"Roofix · Detalhe {kind} · {roof.Name}";
            for (int k = 2; taken.Contains(name); k++) name = $"Roofix · Detalhe {kind} · {roof.Name} ({k})";
            try { vs.Name = name; } catch { }
            if (!string.IsNullOrWhiteSpace(s.ViewTemplate))
            {
                var vt = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().FirstOrDefault(v => v.IsTemplate && v.Name == s.ViewTemplate);
                if (vt != null) try { vs.ViewTemplateId = vt.Id; } catch { }
            }
            try { vs.Scale = Math.Max(1, s.Scale); } catch { }
            try { vs.DetailLevel = ViewDetailLevel.Fine; } catch { }
            try
            {
                vs.DisplayStyle = s.Style switch
                {
                    DetailStyle.Linhas => DisplayStyle.HLR,
                    DetailStyle.CoresConsistentes => DisplayStyle.FlatColors,
                    DetailStyle.Realista => DisplayStyle.RealisticWithEdges,
                    _ => DisplayStyle.ShadingWithEdges
                };
            }
            catch { }
            try { vs.CropBoxActive = true; vs.CropBoxVisible = false; } catch { }
            try { vs.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE)?.Set(1); } catch { }
            if (s.HideAnnotations)
                foreach (var bic in new[] { BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids, BuiltInCategory.OST_Sections, BuiltInCategory.OST_Elev,
                    BuiltInCategory.OST_Callouts, BuiltInCategory.OST_CLines, BuiltInCategory.OST_Dimensions, BuiltInCategory.OST_TextNotes,
                    BuiltInCategory.OST_ReferenceViewer, BuiltInCategory.OST_SectionBox })
                    try { var c = Category.GetCategory(doc, bic); if (c != null && vs.CanCategoryBeHidden(c.Id)) vs.SetCategoryHidden(c.Id, true); } catch { }
            view = vs;
            // guarda as escolhas do corte para a próxima vez
            pd.TemplateJson = tpl.ToJson();
            Storage.Save(doc, pd);
            tr.Commit();
        }
        try { uidoc.ActiveView = view; } catch { uidoc.RequestViewChange(view); }
        return Result.Succeeded;
    }

    /// <summary>Detalhe 2D (vista de desenho) com as peças, inclinação e beiral deste telhado e as escolhas dos lotes já gerados.</summary>
    static Result Drafting(UIApplication app, Document doc, ProjectData pd, CoverTemplate tpl, Element roof, RoofModel m)
    {
        var s = tpl.Detail;
        CoverTemplate From(string tool)
        {
            try { var l = LotService.FindSingle(pd, tool, roof.UniqueId) ?? pd.Lots.LastOrDefault(x => x.Tool == tool && x.RoofId == roof.UniqueId); return l?.TemplateJson != null ? CoverTemplate.FromJson(l.TemplateJson) : null; }
            catch { return null; }
        }
        var fr = (From(Tools.Estrutura) ?? tpl).Framing;
        var cv = (From(Tools.Cobertura) ?? tpl).Covering;
        var dr = (From(Tools.Drenagem) ?? tpl).Drainage;
        var cat = Session.Catalog;
        var slopes = m.Planes.Where(p => !p.IsFlat).Select(p => p.SlopePercent).OrderBy(x => x).ToList();
        var inp = new Roofix.Core.Detail.DetailInput
        {
            Kind = s.Cut switch { DetailCut.Platibanda => Roofix.Core.Detail.DetailKind.Platibanda, DetailCut.Cumeeira => Roofix.Core.Detail.DetailKind.Cumeeira, _ => Roofix.Core.Detail.DetailKind.Beiral },
            SlopePct = slopes.Count > 0 ? slopes[slopes.Count / 2] : 35,
            Overhang = fr.Overhang,
            WallThickness = s.WallThickness,
            Slab = s.Slab == DetailSlab.ComLaje || s.Slab == DetailSlab.ConformeEstrutura && fr.Support == SupportMode.PontaletesSobreLaje,
            SlabThickness = s.SlabThickness,
            Trusses = fr.Support == SupportMode.Tesouras && fr.UseTrusses,
            ParapetHeight = s.ParapetHeight,
            Underlay = s.Underlay, Soffit = s.Soffit, Gutter = s.EaveGutter, Annotate = s.Annotate,
            Tile = cat.Tile(cv.Tile),
            GutterSpec = cat.Gutter(dr.Gutter),
            Rafter = cat.Profile(fr.RafterProfile), Batten = cat.Profile(fr.BattenProfile), Purlin = cat.Profile(fr.PurlinProfile),
            Plate = cat.Profile(fr.WallPlateProfile), Fascia = cat.Profile(fr.FasciaProfile), Chord = cat.Profile(fr.TopChordProfile), Post = cat.Profile(fr.PostProfile)
        };
        // perfis metálicos não entram neste desenho (madeiramento): usa as peças de madeira padrão
        foreach (var pr in new[] { nameof(inp.Rafter), nameof(inp.Batten), nameof(inp.Purlin), nameof(inp.Plate), nameof(inp.Chord), nameof(inp.Post) })
        {
            var prop = typeof(Roofix.Core.Detail.DetailInput).GetProperty(pr);
            if (prop.GetValue(inp) is Roofix.Core.Catalog.Profile p && !p.IsWood) prop.SetValue(inp, null);
        }
        var drawing = Roofix.Core.Detail.DetailBuilder.Build(inp, cat);
        View view;
        int failed;
        using (var tr = new Transaction(doc, "Roofix: detalhe 2D"))
        {
            tr.Start();
            var drafter = new DetailDrafter(doc);
            var kind = s.Cut switch { DetailCut.Platibanda => "platibanda", DetailCut.Cumeeira => "cumeeira", _ => "beiral" };
            view = drafter.Draw(drawing, $"Roofix · Detalhe {kind} · {roof.Name}", s.Scale);
            failed = drafter.Failed;
            pd.TemplateJson = tpl.ToJson();
            Storage.Save(doc, pd);
            tr.Commit();
        }
        try { app.ActiveUIDocument.ActiveView = view; } catch { app.ActiveUIDocument.RequestViewChange(view); }
        if (failed > 0) Session.Log($"Detalhe 2D: {failed} elemento(s) não puderam ser desenhados.");
        return Result.Succeeded;
    }

    static double DistXY(Vec3 p, RoofEdge e)
    {
        var a = e.A.XY; var b = e.B.XY; var q = p.XY;
        var ab = b - a; var l2 = ab.Dot(ab);
        var t = l2 < 1e-12 ? 0 : Math.Clamp((q - a).Dot(ab) / l2, 0, 1);
        return (a + ab * t - q).Length + Math.Abs(p.Z - (e.A.Z + (e.B.Z - e.A.Z) * t)) * 0.25;
    }

    static Transform MakeTransform(Vec3 origin, Vec3 x, Vec3 y, Vec3 z)
    {
        var tf = Transform.Identity;
        tf.Origin = Conv.P(origin);
        tf.BasisX = Conv.D(x); tf.BasisY = Conv.D(y); tf.BasisZ = Conv.D(z);
        return tf;
    }

    sealed class OnlyRoof : ISelectionFilter
    {
        readonly ElementId _id;
        public OnlyRoof(ElementId id) => _id = id;
        public bool AllowElement(Element e) => e != null && e.Id == _id;
        public bool AllowReference(Reference r, XYZ p) => true;
    }
}
