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
        var viewTemplates = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate && v.ViewType == ViewType.Section).Select(v => v.Name).OrderBy(x => x).ToList();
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
                case "levels": return levels;
                case "roofTypes": return roofTypes;
                case "wallTypes": return wallTypes;
                case "viewTemplates": return new[] { "" }.Concat(viewTemplates);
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
        Tools.Cumeeira => new[] { "Ridge", "Covering" },
        Tools.Drenagem => new[] { "Drainage" },
        _ => new[] { Tools.Get(toolId)?.SettingsName ?? "General" }
    };

    sealed class Target
    {
        public Element Roof;
        public RoofModel Model;
        public List<GenResult> Existing;
        public List<PlaneOpening> BaseOpenings;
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
        var main = infos[0];
        // águas/bordas: só quando a ferramenta é usada sozinha (no "Gerar tudo" vale todas)
        bool picksOnRoof = infos.Count == 1 && main.Input is InputKind.Aguas or InputKind.Bordas;
        bool needsPoints = infos.Count == 1 && main.Input is InputKind.Ponto or InputKind.Pontos or InputKind.Caminho;
        var roofs = Picker.Roofs(uidoc, allowMultiple: !needsPoints && !picksOnRoof);
        if (roofs.Count == 0) return Result.Cancelled;

        var pd = Storage.Load(doc);
        LotService.Purge(doc, pd);
        var template = presetTemplate?.Clone() ?? StartTemplate(pd, toolIds, roofs[0].UniqueId);
        Session.Usage.RecordTool(string.Join("+", toolIds));

        var input = new ToolInput();
        if (picksOnRoof)
        {
            input.Points = Picker.OnRoof(uidoc, roofs[0], main.Input == InputKind.Bordas, main.Prompt ?? "clique no telhado");
            // calhas: em seguida, onde desce cada condutor (na calha, no beiral ou na parede logo abaixo)
            if (main.Id == Tools.Drenagem)
                input.Downpipes = Picker.Points(uidoc, "clique onde desce cada condutor — na parede abaixo do beiral, no beiral ou na calha (ESC sem clicar = posições automáticas)", single: false);
        }
        else if (needsPoints)
        {
            input.Points = Picker.Points(uidoc, main.Prompt ?? "indique os pontos", single: main.Input == InputKind.Ponto);
            if (input.Points.Count == 0) return Result.Cancelled;
        }

        var targets = new List<Target>();
        foreach (var r in roofs)
        {
            var m = RoofReader.Analyze(doc, r, out _);
            if (m.Planes.Count == 0) { TaskDialog.Show("Roofix", $"'{r.Name}': nenhuma face superior plana foi encontrada."); continue; }
            var others = pd.Lots.Where(l => l.RoofId == r.UniqueId && !(toolIds.Contains(l.Tool) && (Tools.Get(l.Tool)?.SingleLot ?? true)))
                .Select(l => ResultStore.Deserialize(l.ResultJson)).Where(x => x != null).ToList();
            targets.Add(new Target { Roof = r, Model = m, Existing = others, BaseOpenings = m.Openings.ToList() });
        }
        if (targets.Count == 0) return Result.Cancelled;

        foreach (var t in targets) input.SupportLines.AddRange(SupportLines(t.Existing));

        List<(Target T, List<GenResult> R)> last = null;
        PreviewData Compute(CoverTemplate tpl)
        {
            var data = new PreviewData { Model = targets[0].Model };
            last = new();
            foreach (var t in targets)
            {
                t.Model.Openings = t.BaseOpenings.ToList(); // sem resíduo de prévias anteriores
                if (needsPoints) RoofixEngine.ApplyOpenings(t.Model, t.Existing.SelectMany(x => x.PlaneOpenings));
                var res = needsPoints || picksOnRoof
                    ? toolIds.Select(id => RoofixEngine.Run(id, t.Model, tpl, Session.Catalog, input, t.Existing.LastOrDefault(x => x.Tool == Tools.Estrutura))).ToList()
                    : RoofixEngine.RunSet(t.Model, tpl, Session.Catalog, toolIds, t.Existing);
                last.Add((t, res));
                data.Results.AddRange(res);
            }
            return data;
        }

        var sections = toolIds.SelectMany(SectionsFor).Distinct().ToArray();
        var desc = infos.Count == 1 ? main.Description : "Gera o conjunto selecionado respeitando as dependências: aberturas existentes (claraboias e aberturas nativas) são contornadas pela estrutura e pelas telhas; cargas de telhado verde entram na estrutura.";
        if (picksOnRoof) desc += input.Points.Count == 0 ? (main.Input == InputKind.Bordas ? "\nNenhuma borda clicada: todos os beirais (filtro de lados)." : "\nNenhuma água clicada: todas as águas.")
            : $"\n{input.Points.Count} {(main.Input == InputKind.Bordas ? "borda(s)" : "água(s)")} selecionada(s).";
        if (main.Id == Tools.Drenagem && picksOnRoof)
            desc += input.Downpipes.Count == 0 ? "\nCondutores: posições automáticas (NBR 10844)." : $"\n{input.Downpipes.Count} condutor(es) nas posições indicadas.";
        var win = new ToolWindow(title ?? (infos.Count == 1 ? main.Label : "Gerar cobertura completa"), desc + (targets.Count > 1 ? $"\n{targets.Count} telhados selecionados." : ""),
            template, sections, Compute, Choices(doc), ProfileSize);
        if (Theme.ShowModal(win, app.MainWindowHandle) != true || last == null) return Result.Cancelled;

        var report = new ApplyReport();
        var baker = toolIds.Contains(Tools.Estrutura) && win.Cover.Framing.AsFamilies ? new FamilyBaker(doc, Session.Catalog, win.Cover.General.FamilyTemplate) : null;
        if (baker != null)
            try { baker.Prebake(last.SelectMany(x => x.R).Where(r => r.Tool == Tools.Estrutura).SelectMany(r => r.Elements)); }
            catch (Exception ex) { Session.Log("Pré-criação de famílias: " + ex); }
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
                var f = new ShapeFactory(doc, Session.Catalog) { Detail = win.Cover.General.ModelDetail };
                var layered = new HashSet<string>();
                foreach (var (tg2, results) in last)
                {
                    foreach (var r in results)
                    {
                        if (r.Elements.Count == 0 && r.Walls.Count == 0 && r.Openings.Count == 0 && r.Items.Count == 0 && r.Layers.Count == 0 && r.Textures.Count == 0) continue;
                        var info = Tools.Get(r.Tool);
                        var single = info?.SingleLot ?? true;
                        var lot = single ? LotService.FindSingle(pd, r.Tool, tg2.Roof.UniqueId) : null;
                        var pts = info != null && info.Input != InputKind.Nenhuma && (picksOnRoof || needsPoints) ? input.Points.ToList() : new List<Vec3>();
                        // águas/bordas: o lote novo assume o que selecionou; lotes antigos da mesma ferramenta ficam com o resto
                        if (!single) Merge(report, Reassign(doc, pd, r.Tool, tg2.Roof, tg2.Model, pts, win.Cover, f));
                        lot ??= new LotRecord { Tool = r.Tool, RoofId = tg2.Roof.UniqueId };
                        lot.RoofName = tg2.Roof.Name;
                        lot.TemplateJson = win.Cover.ToJson();
                        if (info != null && info.Input != InputKind.Nenhuma)
                        {
                            lot.Points = pts.Select(p => new[] { p.X, p.Y, p.Z }).ToList();
                            if (r.Tool == Tools.Drenagem && picksOnRoof) lot.Points.AddRange(input.Downpipes.Select(p => new[] { p.X, p.Y, p.Z, DownpipeFlag }));
                            lot.BaseZ = input.BaseZ;
                        }
                        var rep = LotService.Apply(doc, pd, lot, r, tg2.Roof, f, r.Tool == Tools.Estrutura ? baker : null);
                        if (rep.TypeChanged) layered.Add(tg2.Roof.UniqueId);
                        Merge(report, rep);
                    }
                }
                // camadas acrescentadas ao tipo mudam a face superior: refaz tudo o que está sobre este telhado/laje
                foreach (var roofId in layered)
                {
                    doc.Regenerate();
                    var all = pd.Lots.Where(l => l.RoofId == roofId).ToList();
                    if (all.Count == 0) continue;
                    Merge(report, Regenerate(doc, Ordered(all), pd));
                }
                // dependências: aberturas e cargas novas exigem refazer estrutura/telhamento já gerados
                if (!toolIds.Contains(Tools.Estrutura))
                    foreach (var (tg2, results) in last)
                    {
                        if (!results.Any(r => r.PlaneOpenings.Count > 0 || r.ExtraLoads.Count > 0) || layered.Contains(tg2.Roof.UniqueId)) continue;
                        var deps = pd.Lots.Where(l => l.RoofId == tg2.Roof.UniqueId && (l.Tool == Tools.Estrutura || l.Tool == Tools.Cobertura || l.Tool == Tools.Drenagem)).ToList();
                        if (deps.Count == 0) continue;
                        var rr = Regenerate(doc, Ordered(deps), pd);
                        Merge(report, rr);
                        report.Messages.Add($"{tg2.Roof.Name}: estrutura/telhamento existentes refeitos para contornar as aberturas e considerar as novas cargas.");
                    }
                if (baker != null) { var purged = FamilyBaker.PurgeUnused(doc); if (purged > 0) report.Messages.Add($"{purged} família(s) de peças sem uso removida(s)."); }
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

    static IEnumerable<Vec2> SupportLines(IEnumerable<GenResult> existing)
    {
        foreach (var fr in existing.Where(x => x.Tool == Tools.Estrutura))
            foreach (var e in fr.Elements.Where(e => e.Role == Role.BanzoInferior)) { yield return e.Start.XY; yield return e.End.XY; }
    }

    /// <summary>Ordem de dependência: aberturas/cargas antes da estrutura, estrutura antes das telhas e calhas. Ignora lotes não regeneráveis.</summary>
    public static IEnumerable<LotRecord> Ordered(IEnumerable<LotRecord> lots)
    {
        var order = RoofixEngine.Order;
        return lots.Where(l => Tools.Get(l.Tool) != null).OrderBy(l => { var k = Array.IndexOf(order, l.Tool); return k < 0 ? 99 : k; }).ThenBy(l => l.Created).ToList();
    }

    /// <summary>
    /// Ao gerar telhas/calhas em águas/bordas escolhidas, os lotes anteriores da mesma ferramenta no mesmo telhado perdem o que
    /// o lote novo passou a cobrir (são regenerados só com o resto, ou excluídos se não sobrar nada).
    /// </summary>
    static ApplyReport Reassign(Document doc, ProjectData pd, string tool, Element roof, RoofModel m, List<Vec3> newPts, CoverTemplate newT, ShapeFactory f)
    {
        var rep = new ApplyReport();
        foreach (var old in pd.Lots.Where(l => l.Tool == tool && l.RoofId == roof.UniqueId).ToList())
        {
            var oldPts = EdgePoints(old.Points);
            var oldT = CoverTemplate.FromJson(old.TemplateJson);
            var (changed, empty, rest) = RoofixEngine.Remaining(tool, m, oldT, oldPts, newPts, newT);
            if (!changed) continue;
            if (empty)
            {
                rep.Deleted += LotService.Delete(doc, pd, old, keepLocked: true);
                continue;
            }
            // os condutores indicados ficam: os que não caem nas bordas restantes são ignorados na geração
            old.Points = rest.Select(p => new[] { p.X, p.Y, p.Z }).Concat(old.Points.Where(IsDownpipe)).ToList();
            Merge(rep, Regenerate(doc, new[] { old }, pd));
            rep.Messages.Add($"{old.Label}: ficou só com as {(tool == Tools.Drenagem ? "bordas" : "águas")} que o novo lote não cobre.");
        }
        return rep;
    }

    /// <summary>Marca, na 4ª coordenada, os pontos de condutor gravados no lote de calhas.</summary>
    const double DownpipeFlag = 1;
    static bool IsDownpipe(double[] p) => p != null && p.Length >= 4 && p[3] == DownpipeFlag;
    static List<Vec3> EdgePoints(List<double[]> pts) =>
        (pts ?? new()).Where(p => p != null && p.Length >= 3 && !IsDownpipe(p)).Select(p => new Vec3(p[0], p[1], p[2])).ToList();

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
        a.Failed += b.Failed; a.Natives += b.Natives; a.TypeChanged |= b.TypeChanged; a.Simplified = Math.Max(a.Simplified, b.Simplified); a.Omitted = Math.Max(a.Omitted, b.Omitted);
        a.Messages.AddRange(b.Messages);
    }

    public static void ShowReport(string title, ApplyReport rep, List<GenResult> results)
    {
        var errors = results.SelectMany(r => r.Issues).Where(i => i.Level == IssueLevel.Erro).Select(i => "• " + i.Message).Distinct().Take(8).ToList();
        // avisos de seleção explicam por que algo não foi gerado (água plana, borda que não é beiral…)
        string[] selCodes = { "COB_AGUA_PLANA", "SELECAO_PERDIDA", "CALHA_BORDA", "SEM_CALHA", "COB_PLANA", "SEM_CUMEEIRA", "SECAO_INSUFICIENTE" };
        var warns = results.SelectMany(r => r.Issues).Where(i => i.Level == IssueLevel.Atencao && selCodes.Contains(i.Code)).Select(i => "• " + i.Message).Distinct().Take(6).ToList();
        var td = new TaskDialog("Roofix")
        {
            MainInstruction = $"{title}: concluído",
            MainContent = rep.ToString() + (errors.Count > 0 ? "\n\nPendências:\n" + string.Join("\n", errors) : "")
                + (warns.Count > 0 ? "\n\nAvisos:\n" + string.Join("\n", warns) : ""),
            ExpandedContent = rep.Messages.Count > 0 ? string.Join("\n", rep.Messages.Take(30)) : null,
            FooterText = "Desfazer (Ctrl+Z) reverte toda a operação."
        };
        td.Show();
    }

    /// <summary>Recalcula um lote com as configurações e pontos guardados (sem alterar o modelo).</summary>
    static (Element Roof, CoverTemplate T, GenResult R, string Problem) Compute(Document doc, LotRecord lot, ProjectData pd)
    {
        var roof = doc.GetElement(lot.RoofId);
        if (roof == null) return (null, null, null, $"{lot.Label}: telhado não encontrado.");
        var m = RoofReader.Analyze(doc, roof, out _);
        if (m.Planes.Count == 0) return (roof, null, null, $"{lot.Label}: telhado sem faces.");
        var t = CoverTemplate.FromJson(lot.TemplateJson);
        var existing = pd.Lots.Where(l => l != lot && l.RoofId == lot.RoofId).Select(l => ResultStore.Deserialize(l.ResultJson)).Where(x => x != null).ToList();
        var info = Tools.Get(lot.Tool);
        GenResult r;
        if (info != null && info.Input != InputKind.Nenhuma)
        {
            var input = new ToolInput
            {
                Points = EdgePoints(lot.Points), BaseZ = lot.BaseZ,
                Downpipes = lot.Points.Where(IsDownpipe).Select(p => new Vec3(p[0], p[1], p[2])).ToList()
            };
            if (input.Points.Count == 0 && info.Input is not (InputKind.Aguas or InputKind.Bordas)) return (roof, t, null, $"{lot.Label}: pontos não registrados; lote mantido.");
            input.SupportLines.AddRange(SupportLines(existing));
            r = RoofixEngine.Run(lot.Tool, m, t, Session.Catalog, input, existing.LastOrDefault(x => x.Tool == Tools.Estrutura));
            // águas/bordas escolhidas que sumiram (o telhado mudou): não apaga o que já existe
            if (r != null && r.Elements.Count == 0 && r.Textures.Count == 0 && r.Issues.Any(i => i.Code == "SELECAO_PERDIDA" && i.Level == IssueLevel.Erro))
                return (roof, t, null, $"{lot.Label}: as {(info.Input == InputKind.Bordas ? "bordas" : "águas")} escolhidas não existem mais no telhado; lote mantido. Use a ferramenta de novo para escolher.");
        }
        else r = RoofixEngine.RunSet(m, t, Session.Catalog, new[] { lot.Tool }, existing).FirstOrDefault();
        return (roof, t, r, null);
    }

    /// <summary>
    /// Antes de regenerar (fora de transação): cria os arquivos das famílias de peças novas do madeiramento,
    /// para que dentro da transação elas só sejam carregadas.
    /// </summary>
    public static void PrebakeFamilies(Document doc, IEnumerable<LotRecord> lots, ProjectData pd)
    {
        try
        {
            foreach (var lot in lots.Where(l => l.Tool == Tools.Estrutura))
            {
                var (_, t, r, _) = Compute(doc, lot, pd);
                if (r == null || t == null || !t.Framing.AsFamilies) continue;
                new FamilyBaker(doc, Session.Catalog, t.General.FamilyTemplate).Prebake(r.Elements);
            }
        }
        catch (Exception ex) { Session.Log("Pré-criação de famílias: " + ex.Message); }
    }

    /// <summary>Regenera lotes com as configurações e pontos guardados (após mudar o telhado, por exemplo). Deve rodar dentro de uma transação.</summary>
    public static ApplyReport Regenerate(Document doc, IEnumerable<LotRecord> lots, ProjectData pd)
    {
        var rep = new ApplyReport();
        var f = new ShapeFactory(doc, Session.Catalog);
        FamilyBaker baker = null;
        foreach (var lot in lots.ToList())
        {
            var (roof, t, r, problem) = Compute(doc, lot, pd);
            if (problem != null) { rep.Messages.Add(problem); continue; }
            if (r == null) continue;
            lot.RoofName = roof.Name;
            f.Detail = t.General.ModelDetail;
            FamilyBaker b = null;
            if (lot.Tool == Tools.Estrutura && t.Framing.AsFamilies) b = baker ??= new FamilyBaker(doc, Session.Catalog, t.General.FamilyTemplate);
            Merge(rep, LotService.Apply(doc, pd, lot, r, roof, f, b));
        }
        if (baker != null) FamilyBaker.PurgeUnused(doc);
        return rep;
    }
}
