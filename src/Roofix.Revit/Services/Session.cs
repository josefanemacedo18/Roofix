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
