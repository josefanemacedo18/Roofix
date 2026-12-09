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
public sealed class CmdLinhaDeVida : ToolCommand { protected override string ToolId => Tools.LinhaDeVida; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdAncoragens : ToolCommand { protected override string ToolId => Tools.Ancoragens; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdGuardaCorpo : ToolCommand { protected override string ToolId => Tools.GuardaCorpo; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdEscada : ToolCommand { protected override string ToolId => Tools.Escada; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdAlcapao : ToolCommand { protected override string ToolId => Tools.Alcapao; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdPassarela : ToolCommand { protected override string ToolId => Tools.Passarela; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdFotovoltaico : ToolCommand { protected override string ToolId => Tools.Fotovoltaico; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdCaixaDagua : ToolCommand { protected override string ToolId => Tools.CaixaDagua; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdArCondicionado : ToolCommand { protected override string ToolId => Tools.ArCondicionado; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdMastro : ToolCommand { protected override string ToolId => Tools.Mastro; }
[Transaction(TransactionMode.Manual)]
public sealed class CmdSpda : ToolCommand { protected override string ToolId => Tools.Spda; }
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

/// <summary>Validação: regras técnicas, NR-35, completude, regras do escritório e checklist.</summary>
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
                foreach (var id in ids) { var e = doc.GetElement(id); if (e is DirectShape) Storage.SetLocked(e, w.Action == "travar"); }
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

/// <summary>Sugere alternativas de estrutura mais econômicas e aplica a escolhida.</summary>
[Transaction(TransactionMode.Manual)]
public sealed class CmdOtimizar : RoofixCommand
{
    protected override Result Run(UIApplication app)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var roofs = Picker.Roofs(uidoc, false);
        if (roofs.Count == 0) return Result.Cancelled;
        var m = RoofReader.Analyze(doc, roofs[0], out _);
        if (m.Planes.Count == 0 || m.Planes.All(p => p.IsFlat)) { TaskDialog.Show("Roofix", "A otimização de estrutura se aplica a telhados inclinados."); return Result.Cancelled; }
        var pd = Storage.Load(doc);
        var lot = LotService.FindSingle(pd, Tools.Estrutura, roofs[0].UniqueId);
        var tpl = lot?.TemplateJson != null ? CoverTemplate.FromJson(lot.TemplateJson) : Storage.Template(pd);
        var existing = LotService.Results(pd, roofs[0].UniqueId);
        RoofixEngine.ApplyOpenings(m, existing.SelectMany(x => x.PlaneOpenings));
        tpl.Framing.ExtraLoadByPlane = existing.Where(x => x.Tool != Tools.Estrutura).SelectMany(x => x.ExtraLoads).GroupBy(k => k.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value));
        List<Optimizer.Option> options;
        using (new WaitCursor()) options = Optimizer.SuggestFraming(m, tpl, Session.Catalog);
        if (options.Count == 0) { TaskDialog.Show("Roofix", "Nenhuma alternativa válida foi encontrada para este telhado."); return Result.Cancelled; }
        var w = new OptimizerWindow(options, Optimizer.Hints(m, tpl, existing));
        if (Theme.ShowModal(w, app.MainWindowHandle) != true || string.IsNullOrEmpty(w.Action)) return Result.Cancelled;
        var errs = TemplateEditor.ApplyAction(tpl, w.Action);
        if (errs.Count > 0) { TaskDialog.Show("Roofix", string.Join("\n", errs)); return Result.Failed; }
        uidoc.Selection.SetElementIds(new[] { roofs[0].Id });
        return Workflow.Run(app, new[] { Tools.Estrutura }, tpl, "Estrutura (alternativa)");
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
            MainContent = "Perfis, telhas, calhas, camadas, classes de madeira, aços, módulos FV, caixas d'água e preços ficam em:\n" + file,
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
        var els = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => e is DirectShape && Storage.Read(e) != null).ToList();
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
        public bool AllowElement(Element e) => e is DirectShape && Storage.Read(e) != null;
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
            MainContent = "Geração de coberturas completas no Revit: estrutura de madeira, aço e LSF, telhamento, calhas e rufos, lajes, platibandas, aberturas, segurança (NR-35), equipamentos, fotovoltaico, SPDA, telhados verdes, quantitativos, custos e validação.\n\n" +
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
