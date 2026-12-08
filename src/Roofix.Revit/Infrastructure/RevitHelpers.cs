using Autodesk.Revit.DB;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;

namespace Roofix.Revit.Infrastructure;

/// <summary>Conversões entre o núcleo (metros) e o Revit (pés).</summary>
public static class Conv
{
    public const double Ft = 0.3048;
    public static double ToFt(double m) => m / Ft;
    public static double ToM(double ft) => ft * Ft;
    public static XYZ P(Vec3 v) => new(v.X / Ft, v.Y / Ft, v.Z / Ft);
    public static XYZ D(Vec3 v) => new XYZ(v.X, v.Y, v.Z).Normalize();
    public static Vec3 V(XYZ p) => new(p.X * Ft, p.Y * Ft, p.Z * Ft);
    public static Vec2 V2(XYZ p) => new(p.X * Ft, p.Y * Ft);
}

/// <summary>Suprime avisos durante a geração (erros continuam sendo tratados pelo Revit).</summary>
public sealed class WarningSwallower : IFailuresPreprocessor
{
    public int Count { get; private set; }
    /// <summary>Erros resolvidos excluindo o elemento problemático (ex.: abertura fora do telhado), em vez de desfazer toda a geração.</summary>
    public static int Resolved { get; set; }
    public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
    {
        bool resolved = false;
        foreach (var f in a.GetFailureMessages())
        {
            var sev = f.GetSeverity();
            if (sev == FailureSeverity.Warning) { a.DeleteWarning(f); Count++; }
            else if (sev == FailureSeverity.Error && f.HasResolutionOfType(FailureResolutionType.DeleteElements))
            {
                try { f.SetCurrentResolutionType(FailureResolutionType.DeleteElements); a.ResolveFailure(f); resolved = true; Resolved++; }
                catch { }
            }
        }
        return resolved ? FailureProcessingResult.ProceedWithCommit : FailureProcessingResult.Continue;
    }

    public static void Attach(Transaction t)
    {
        var o = t.GetFailureHandlingOptions();
        o.SetFailuresPreprocessor(new WarningSwallower());
        o.SetClearAfterRollback(true);
        t.SetFailureHandlingOptions(o);
    }
}

/// <summary>Categoria Revit de cada categoria do núcleo (com retorno a Modelo genérico).</summary>
public static class RfxCategories
{
    public static BuiltInCategory For(string cat) => cat switch
    {
        Cat.Estrutura => BuiltInCategory.OST_StructuralFraming,
        Cat.Ligacao => BuiltInCategory.OST_StructConnections,
        Cat.Cobertura => BuiltInCategory.OST_Roofs,
        Cat.Impermeabilizacao => BuiltInCategory.OST_Roofs,
        Cat.Forro => BuiltInCategory.OST_Ceilings,
        Cat.Vidro => BuiltInCategory.OST_Windows,
        Cat.Seguranca => BuiltInCategory.OST_SpecialityEquipment,
        Cat.Equipamento => BuiltInCategory.OST_MechanicalEquipment,
        Cat.Spda => BuiltInCategory.OST_ElectricalEquipment,
        _ => BuiltInCategory.OST_GenericModel
    };

    public static ElementId IdFor(Document doc, string cat)
    {
        var id = new ElementId(For(cat));
        try { if (DirectShape.IsValidCategoryId(id, doc)) return id; } catch { }
        return new ElementId(BuiltInCategory.OST_GenericModel);
    }

    public static readonly BuiltInCategory[] All =
    {
        BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructConnections, BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Ceilings,
        BuiltInCategory.OST_Windows, BuiltInCategory.OST_SpecialityEquipment, BuiltInCategory.OST_MechanicalEquipment,
        BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_GenericModel
    };
}

/// <summary>Materiais "Roofix ..." criados sob demanda.</summary>
public static class Materials
{
    static readonly Dictionary<string, (byte R, byte G, byte B, int T)> Colors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Roofix Madeira"] = (176, 122, 70, 0),
        ["Roofix Aço laminado"] = (95, 105, 120, 0),
        ["Roofix Aço galvanizado"] = (170, 178, 186, 0),
        ["Roofix Alumínio"] = (200, 204, 210, 0),
        ["Roofix PVC"] = (235, 235, 230, 0),
        ["Roofix Concreto"] = (165, 165, 160, 0),
        ["Roofix Telha"] = (178, 74, 46, 0),
        ["Roofix Vidro"] = (150, 200, 230, 60),
        ["Roofix Forro"] = (240, 238, 232, 0),
        ["Roofix Cobre"] = (184, 115, 51, 0),
        ["Roofix Impermeabilização"] = (40, 40, 45, 0),
        ["Roofix Alvenaria"] = (190, 120, 90, 0),
        ["Roofix Isolante"] = (240, 210, 80, 0),
        ["Roofix Drenagem"] = (60, 60, 70, 0),
        ["Roofix Geotêxtil"] = (220, 220, 220, 0),
        ["Roofix Substrato"] = (95, 70, 45, 0),
        ["Roofix Vegetação"] = (80, 150, 60, 0),
        ["Roofix Brita"] = (150, 150, 145, 0),
        ["Roofix Argamassa"] = (185, 180, 170, 0),
    };

    public static ElementId Get(Document doc, string name, Dictionary<string, ElementId> cache)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "Roofix Genérico";
        if (cache.TryGetValue(name, out var id) && id != ElementId.InvalidElementId) return id;
        var existing = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(m => m.Name == name);
        if (existing != null) { cache[name] = existing.Id; return existing.Id; }
        try
        {
            var nid = Material.Create(doc, name);
            var mat = (Material)doc.GetElement(nid);
            var c = Colors.TryGetValue(name, out var cc) ? cc : (R: (byte)160, G: (byte)160, B: (byte)160, T: 0);
            mat.Color = new Color(c.R, c.G, c.B);
            mat.Transparency = c.T;
            mat.MaterialClass = "Roofix";
            cache[name] = nid;
            return nid;
        }
        catch
        {
            cache[name] = ElementId.InvalidElementId;
            return ElementId.InvalidElementId;
        }
    }
}
