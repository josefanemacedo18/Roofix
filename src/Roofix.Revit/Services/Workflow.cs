using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Roofix.Core.Engine;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;
using Roofix.Revit.Infrastructure;
using Roofix.Revit.UI;

namespace Roofix.Revit.Services;

/// <summary>Fluxos de geração no Revit: selecionar → configurar com prévia → aplicar em lote → relatório.</summary>
public static class Workflow
{
    /// <summary>Listas para os campos de escolha (catálogo + projeto).</summary>
    public static Func<string, IEnumerable<string>> Choices(Document doc)
    {
        var cat = Session.Catalog;
        var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).Select(l => l.Name).ToList();
        var roofTypes = new FilteredElementCollector(doc).OfClass(typeof(RoofType)).Cast<RoofType>().Select(t => t.Name).OrderBy(x => x).ToList();
        var wallTypes = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().Where(t => t.Kind == WallKind.Basic).Select(t => t.Name).OrderBy(x => x).ToList();
        return key =>
        {
            var parts = key.Split(':');
            switch (parts[0])
            {
                case "profiles":
                    if (parts.Length > 1 && Enum.TryParse<Core.Catalog.MaterialKind>(parts[1], out var mk)) return cat.ProfileNames(mk);
                    return cat.ProfileNames();
                case "tiles": return cat.Tiles.Select(t => t.Name);
                case "gutters": return cat.Gutters.Select(t => t.Name);
                case "downpipes": return cat.Downpipes.Select(t => t.Name);
                case "layers": return cat.Layers.Where(l => parts.Length < 2 || string.Equals(l.Kind, parts[1], StringComparison.OrdinalIgnoreCase)).Select(l => l.Name);
                case "wood": return cat.WoodClasses.Select(w => w.Name);
                case "steel": return cat.SteelGrades.Select(w => w.Name);
                case "pv": return cat.PvModules.Select(w => w.Name);
                case "tanks": return cat.WaterTanks.Select(w => w.Name);
                case "levels": return levels;
                case "roofTypes": return roofTypes;
                case "wallTypes": return wallTypes;
                default: return Array.Empty<string>();
            }
        };
    }

    public static (double, double) ProfileSize(string name)
    {
        var p = Session.Catalog.Profile(name);
        return p == null ? (0.05, 0.05) : (Math.Max(p.Width, 0.003), Math.Max(p.Depth, 0.003));
    }

    public static string[] SectionsFor(string toolId) => toolId switch
    {
        Tools.Estrutura => new[] { "Framing" },
        Tools.Cobertura => new[] { "Covering" },
        Tools.Drenagem => new[] { "Drainage" },
        _ => new[] { Tools.Get(toolId)?.SettingsName ?? "General" }
    };

    sealed class Target
    {
        public Element Roof;
        public RoofModel Model;
        public List<GenResult> Existing;
    }

    static CoverTemplate StartTemplate(ProjectData pd, IEnumerable<string> tools, string roofId)
    {
        foreach (var tool in tools)
        {
            var lot = LotService.FindSingle(pd, tool, roofId);
            if (lot?.TemplateJson != null) return CoverTemplate.FromJson(lot.TemplateJson);
        }
        return Storage.Template(pd);
    }

    /// <summary>Ferramenta única ou conjunto (Gerar tudo). Retorna false se o usuário cancelou.</summary>
    public static Result Run(UIApplication app, IReadOnlyList<string> toolIds, CoverTemplate presetTemplate = null, string title = null)
    {
        var uidoc = app.ActiveUIDocument;
        if (uidoc == null) { TaskDialog.Show("Roofix", "Abra um projeto do Revit."); return Result.Cancelled; }
        var doc = uidoc.Document;
        if (doc.IsFamilyDocument) { TaskDialog.Show("Roofix", "O Roofix trabalha em projetos, não em famílias."); return Result.Cancelled; }
        if (toolIds.Count == 0) return Result.Cancelled;
        var infos = toolIds.Select(Tools.Get).Where(i => i != null).ToList();
        bool needsPoints = infos.Any(i => i.Input != InputKind.Nenhuma);
        var roofs = Picker.Roofs(uidoc, allowMultiple: !needsPoints);
        if (roofs.Count == 0) return Result.Cancelled;

        var pd = Storage.Load(doc);
        LotService.Purge(doc, pd);
        var template = presetTemplate?.Clone() ?? StartTemplate(pd, toolIds, roofs[0].UniqueId);
        Session.Usage.RecordTool(string.Join("+", toolIds));

        var input = new ToolInput();
        var main = infos[0];
        if (needsPoints)
        {
            input.Points = Picker.Points(uidoc, main.Prompt ?? "indique os pontos", single: main.Input == InputKind.Ponto);
            if (input.Points.Count == 0) return Result.Cancelled;
            if (main.Id == Tools.CaixaDagua) input.BaseZ = input.Points[0].Z;
            if (main.Id == Tools.Passarela && input.Points.Count < 2) { TaskDialog.Show("Roofix", "Indique pelo menos dois pontos para a passarela."); return Result.Cancelled; }
        }

        var targets = new List<Target>();
        foreach (var r in roofs)
        {
            var m = RoofReader.Analyze(doc, r, out _);
            if (m.Planes.Count == 0) { TaskDialog.Show("Roofix", $"'{r.Name}': nenhuma face superior plana foi encontrada."); continue; }
            var others = pd.Lots.Where(l => l.RoofId == r.UniqueId && !(toolIds.Contains(l.Tool) && (Tools.Get(l.Tool)?.SingleLot ?? true)))
                .Select(l => ResultStore.Deserialize(l.ResultJson)).Where(x => x != null).ToList();
            targets.Add(new Target { Roof = r, Model = m, Existing = others });
        }
        if (targets.Count == 0) return Result.Cancelled;

        // apoios extras (tesouras existentes) para verificar caixa d'água/AC
        foreach (var t in targets)
            foreach (var fr in t.Existing.Where(x => x.Tool == Tools.Estrutura))
                foreach (var e in fr.Elements.Where(e => e.Role == Role.BanzoInferior)) { input.SupportLines.Add(e.Start.XY); input.SupportLines.Add(e.End.XY); }

        List<(Target T, List<GenResult> R)> last = null;
        PreviewData Compute(CoverTemplate tpl)
        {
            var data = new PreviewData { Model = targets[0].Model };
            last = new();
            foreach (var t in targets)
            {
                var res = needsPoints
                    ? toolIds.Select(id => RoofixEngine.Run(id, t.Model, tpl, Session.Catalog, input, t.Existing.LastOrDefault(x => x.Tool == Tools.Estrutura))).ToList()
                    : RoofixEngine.RunSet(t.Model, tpl, Session.Catalog, toolIds, t.Existing);
                last.Add((t, res));
                data.Results.AddRange(res);
            }
            return data;
        }

        var sections = toolIds.SelectMany(SectionsFor).Distinct().ToArray();
        var desc = infos.Count == 1 ? main.Description : "Gera o conjunto selecionado respeitando as dependências: cargas de equipamentos entram na estrutura, aberturas são contornadas e o forro acompanha o banzo inferior.";
        var win = new ToolWindow(title ?? (infos.Count == 1 ? main.Label : "Gerar cobertura completa"), desc + (targets.Count > 1 ? $"\n{targets.Count} telhados selecionados." : ""),
            template, sections, Compute, Choices(doc), ProfileSize);
        if (Theme.ShowModal(win, app.MainWindowHandle) != true || last == null) return Result.Cancelled;

        var report = new ApplyReport();
        using (var tg = new TransactionGroup(doc, "Roofix: " + (infos.Count == 1 ? main.Label : "Gerar tudo")))
        {
            tg.Start();
            using (var t = new Transaction(doc, "Roofix: parâmetros"))
            {
                t.Start();
                SharedParams.Ensure(doc);
                t.Commit();
            }
            using (var t = new Transaction(doc, "Roofix: gerar"))
            {
                WarningSwallower.Attach(t);
                t.Start();
                var f = new ShapeFactory(doc, Session.Catalog);
                foreach (var (tg2, results) in last)
                {
                    foreach (var r in results)
                    {
                        if (r.Elements.Count == 0 && r.Walls.Count == 0 && r.Openings.Count == 0 && r.Items.Count == 0) continue;
                        var info = Tools.Get(r.Tool);
                        var lot = (info?.SingleLot ?? true) ? LotService.FindSingle(pd, r.Tool, tg2.Roof.UniqueId) : null;
                        lot ??= new LotRecord { Tool = r.Tool, RoofId = tg2.Roof.UniqueId };
                        lot.RoofName = tg2.Roof.Name;
                        lot.TemplateJson = win.Cover.ToJson();
                        if (info != null && info.Input != InputKind.Nenhuma)
                        {
                            lot.Points = input.Points.Select(p => new[] { p.X, p.Y, p.Z }).ToList();
                            lot.BaseZ = input.BaseZ;
                        }
                        var rep = LotService.Apply(doc, pd, lot, r, tg2.Roof, f);
                        Merge(report, rep);
                    }
                }
                pd.TemplateJson = win.Cover.ToJson();
                Storage.Save(doc, pd);
                if (t.Commit() != TransactionStatus.Committed) { tg.RollBack(); TaskDialog.Show("Roofix", "O Revit não aceitou a geração. Nada foi alterado."); return Result.Failed; }
            }
            tg.Assimilate();
        }
        foreach (var kv in TemplateFlatten(win.Cover)) Session.Usage.Record(kv.Key, kv.Value);
        Session.Usage.Save(Session.UsageFile);
        ShowReport(infos.Count == 1 ? main.Label : "Gerar tudo", report, last.SelectMany(x => x.R).ToList());
        return Result.Succeeded;
    }

    static IEnumerable<KeyValuePair<string, string>> TemplateFlatten(CoverTemplate t)
    {
        foreach (var sp in typeof(CoverTemplate).GetProperties().Where(p => typeof(ToolSettings).IsAssignableFrom(p.PropertyType)))
        {
            var o = sp.GetValue(t);
            if (o == null) continue;
            foreach (var (prop, _) in TemplateEditor.Fields(sp.PropertyType))
                if (prop.PropertyType == typeof(string)) yield return new($"{sp.Name}.{prop.Name}", (string)prop.GetValue(o) ?? "");
        }
    }

    static void Merge(ApplyReport a, ApplyReport b)
    {
        a.Created += b.Created; a.Updated += b.Updated; a.Kept += b.Kept; a.Deleted += b.Deleted; a.Locked += b.Locked;
        a.Failed += b.Failed; a.Natives += b.Natives; a.Simplified = Math.Max(a.Simplified, b.Simplified);
        a.Messages.AddRange(b.Messages);
    }

    public static void ShowReport(string title, ApplyReport rep, List<GenResult> results)
    {
        var errors = results.SelectMany(r => r.Issues).Where(i => i.Level == IssueLevel.Erro).Select(i => "• " + i.Message).Distinct().Take(8).ToList();
        var td = new TaskDialog("Roofix")
        {
            MainInstruction = $"{title}: concluído",
            MainContent = rep.ToString() + (errors.Count > 0 ? "\n\nPendências:\n" + string.Join("\n", errors) : ""),
            ExpandedContent = rep.Messages.Count > 0 ? string.Join("\n", rep.Messages.Take(30)) : null,
            FooterText = "Desfazer (Ctrl+Z) reverte toda a operação."
        };
        td.Show();
    }

    /// <summary>Regenera lotes com as configurações e pontos guardados (após mudar o telhado, por exemplo).</summary>
    public static ApplyReport Regenerate(Document doc, IEnumerable<LotRecord> lots, ProjectData pd)
    {
        var rep = new ApplyReport();
        var f = new ShapeFactory(doc, Session.Catalog);
        foreach (var lot in lots.ToList())
        {
            var roof = doc.GetElement(lot.RoofId);
            if (roof == null) { rep.Messages.Add($"{lot.Label}: telhado não encontrado."); continue; }
            var m = RoofReader.Analyze(doc, roof, out _);
            if (m.Planes.Count == 0) { rep.Messages.Add($"{lot.Label}: telhado sem faces."); continue; }
            var t = CoverTemplate.FromJson(lot.TemplateJson);
            var existing = pd.Lots.Where(l => l != lot && l.RoofId == lot.RoofId).Select(l => ResultStore.Deserialize(l.ResultJson)).Where(x => x != null).ToList();
            var info = Tools.Get(lot.Tool);
            GenResult r;
            if (info != null && info.Input != InputKind.Nenhuma)
            {
                var input = new ToolInput { Points = lot.Points.Select(p => new Vec3(p[0], p[1], p[2])).ToList(), BaseZ = lot.BaseZ };
                if (lot.Tool == Tools.Estrutura) RoofixEngine.ApplyOpenings(m, existing.SelectMany(x => x.PlaneOpenings));
                r = RoofixEngine.Run(lot.Tool, m, t, Session.Catalog, input, existing.LastOrDefault(x => x.Tool == Tools.Estrutura));
            }
            else r = RoofixEngine.RunSet(m, t, Session.Catalog, new[] { lot.Tool }, existing).FirstOrDefault();
            if (r == null) continue;
            lot.RoofName = roof.Name;
            Merge(rep, LotService.Apply(doc, pd, lot, r, roof, f));
        }
        return rep;
    }
}
