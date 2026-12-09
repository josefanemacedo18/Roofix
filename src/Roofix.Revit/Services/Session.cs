using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Roofix.Core.Engine;
using Roofix.Core.Geometry;
using Roofix.Core.Intelligence;
using Roofix.Core.Settings;
using Roofix.Revit.Infrastructure;
using CoreCatalog = Roofix.Core.Catalog.Catalog;

namespace Roofix.Revit.Services;

/// <summary>Estado do complemento (catálogo, modelos do usuário, memória de uso, log).</summary>
public static class Session
{
    public static string DataDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Roofix");
    public static string CatalogFile => Path.Combine(DataDir, "catalogo.json");
    public static string PresetsDir => Path.Combine(DataDir, "modelos");
    public static string UsageFile => Path.Combine(DataDir, "uso.json");
    public static string LogFile => Path.Combine(DataDir, "roofix.log");

    static CoreCatalog _catalog;
    static UsageMemory _usage;

    public static CoreCatalog Catalog => _catalog ??= LoadCatalog();
    public static UsageMemory Usage => _usage ??= UsageMemory.Load(UsageFile);

    static CoreCatalog LoadCatalog()
    {
        var c = CoreCatalog.Load(CatalogFile);
        if (!string.IsNullOrEmpty(c.LoadError)) Log("Catálogo do usuário ignorado: " + c.LoadError);
        return c;
    }

    public static void ReloadCatalog() => _catalog = LoadCatalog();

    /// <summary>Cria o arquivo do catálogo do usuário (cópia do padrão) para edição.</summary>
    public static string EnsureCatalogFile()
    {
        Directory.CreateDirectory(DataDir);
        if (!File.Exists(CatalogFile)) File.WriteAllText(CatalogFile, Core.Catalog.CatalogDefaults.Create().ToJson());
        return CatalogFile;
    }

    public static List<CoverTemplate> AllPresets()
    {
        var l = Presets.BuiltIn();
        try
        {
            if (Directory.Exists(PresetsDir))
                foreach (var f in Directory.GetFiles(PresetsDir, "*.json").OrderBy(x => x))
                {
                    var t = CoverTemplate.FromJson(File.ReadAllText(f));
                    if (!string.IsNullOrWhiteSpace(t.Name)) { t.Description = (t.Description ?? "") + " (do escritório)"; l.Add(t); }
                }
        }
        catch (Exception ex) { Log("Modelos: " + ex.Message); }
        return l;
    }

    public static string SavePreset(CoverTemplate t)
    {
        Directory.CreateDirectory(PresetsDir);
        var name = string.Concat((t.Name ?? "Modelo").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var f = Path.Combine(PresetsDir, name + ".json");
        File.WriteAllText(f, t.ToJson());
        return f;
    }

    public static void Log(string msg)
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}{Environment.NewLine}");
        }
        catch { }
    }
}

/// <summary>Seleção de telhados e pontos.</summary>
public static class Picker
{
    sealed class RoofFilter : ISelectionFilter
    {
        public bool AllowElement(Element e) => RoofReader.IsRoofLike(e);
        public bool AllowReference(Reference r, XYZ p) => true;
    }

    /// <summary>Telhados da seleção atual ou escolhidos pelo usuário.</summary>
    public static List<Element> Roofs(UIDocument uidoc, bool allowMultiple = true)
    {
        var doc = uidoc.Document;
        var sel = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(RoofReader.IsRoofLike).ToList();
        // um elemento Roofix selecionado aponta para o seu telhado
        if (sel.Count == 0)
        {
            var pd = Storage.Load(doc);
            foreach (var id in uidoc.Selection.GetElementIds())
            {
                var tag = Storage.Read(doc.GetElement(id));
                var lot = tag == null ? null : pd.Lots.FirstOrDefault(l => l.Id == tag.Lot);
                if (lot != null && doc.GetElement(lot.RoofId) is Element r && !sel.Contains(r)) sel.Add(r);
            }
        }
        if (sel.Count > 0) return allowMultiple ? sel : sel.Take(1).ToList();
        if (allowMultiple)
        {
            var refs = uidoc.Selection.PickObjects(ObjectType.Element, new RoofFilter(), "Roofix: selecione o(s) telhado(s) ou laje(s) e clique em Concluir");
            return refs.Select(r => doc.GetElement(r)).Where(e => e != null).ToList();
        }
        var one = uidoc.Selection.PickObject(ObjectType.Element, new RoofFilter(), "Roofix: selecione o telhado ou laje");
        return new List<Element> { doc.GetElement(one) };
    }

    sealed class OnlyElement : ISelectionFilter
    {
        readonly ElementId _id;
        public OnlyElement(ElementId id) => _id = id;
        public bool AllowElement(Element e) => e != null && e.Id == _id;
        public bool AllowReference(Reference r, XYZ p) => r != null && r.ElementId == _id;
    }

    /// <summary>
    /// Clique nas faces (águas) ou bordas do telhado; cada clique vira um ponto sobre ela. ESC termina.
    /// Lista vazia (ESC sem clicar) significa "todas".
    /// </summary>
    public static List<Vec3> OnRoof(UIDocument uidoc, Element roof, bool edges, string prompt)
    {
        var l = new List<Vec3>();
        var doc = uidoc.Document;
        var filter = new OnlyElement(roof.Id);
        var picked = new List<Reference>();
        while (true)
        {
            try
            {
                var r = uidoc.Selection.PickObject(edges ? ObjectType.Edge : ObjectType.Face, filter,
                    $"Roofix: {prompt} ({l.Count} {(edges ? "borda(s)" : "água(s)")}; ESC termina)");
                if (r == null) continue;
                var p = r.GlobalPoint;
                bool fromGeometry = false; // ponto tirado da geometria (coordenadas da instância, não do projeto)
                var geo = roof.GetGeometryObjectFromReference(r);
                if (edges && geo is Edge ed)
                {
                    try
                    {
                        // ponto médio da borda (regenera igual mesmo se o clique foi perto da ponta)
                        p = ed.Evaluate(0.5);
                        fromGeometry = true;
                    }
                    catch { }
                }
                else if (p == null && geo is Face f)
                {
                    var bb = f.GetBoundingBox();
                    p = f.Evaluate((bb.Min + bb.Max) / 2);
                    fromGeometry = true;
                }
                if (p == null) continue;
                if (fromGeometry && roof is FamilyInstance fi) p = fi.GetTransform().OfPoint(p);
                var v = Conv.V(p);
                if (!l.Any(x => x.DistanceTo(v) < 0.01)) l.Add(v);
                picked.Add(r);
                try { uidoc.Selection.SetReferences(picked); } catch { }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
        }
        try { uidoc.Selection.SetElementIds(new List<ElementId> { roof.Id }); } catch { }
        return l;
    }

    /// <summary>Pontos sobre elementos (funciona em vistas 3D e plantas). ESC termina.</summary>
    public static List<Vec3> Points(UIDocument uidoc, string prompt, bool single)
    {
        var l = new List<Vec3>();
        while (true)
        {
            try
            {
                var r = uidoc.Selection.PickObject(ObjectType.PointOnElement, $"Roofix: {prompt}" + (single ? "" : $" ({l.Count} indicado(s); ESC termina)"));
                if (r?.GlobalPoint != null) l.Add(Conv.V(r.GlobalPoint));
                if (single) break;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
        }
        return l;
    }
}
