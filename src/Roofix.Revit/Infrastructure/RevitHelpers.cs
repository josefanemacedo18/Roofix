using Autodesk.Revit.DB;
using Roofix.Core.Generation;
using Autodesk.Revit.DB.Visual;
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

    /// <summary>Cor "#RRGGBB" → componentes (null se inválida).</summary>
    public static (byte R, byte G, byte B)? Hex(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var h = hex.Trim().TrimStart('#');
        if (h.Length != 6) return null;
        try { return (Convert.ToByte(h[..2], 16), Convert.ToByte(h.Substring(2, 2), 16), Convert.ToByte(h.Substring(4, 2), 16)); }
        catch { return null; }
    }

    /// <summary>Material "Roofix …" existente ou novo. A cor vem da tabela, da cor do catálogo (hex) ou cinza.</summary>
    public static ElementId Get(Document doc, string name, Dictionary<string, ElementId> cache, string colorHex = null)
    {
        if (string.IsNullOrWhiteSpace(name)) name = "Roofix Genérico";
        if (cache.TryGetValue(name, out var id) && id != ElementId.InvalidElementId) return id;
        var existing = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(m => m.Name == name);
        if (existing != null) { cache[name] = existing.Id; return existing.Id; }
        try
        {
            var nid = Material.Create(doc, name);
            var mat = (Material)doc.GetElement(nid);
            var c = Colors.TryGetValue(name, out var cc) ? cc
                : Hex(colorHex) is { } hx ? (hx.R, hx.G, hx.B, T: name.Contains("Policarbonato") || name.Contains("Vidro") || name.Contains("PRFV") ? 45 : 0)
                : (R: (byte)160, G: (byte)160, B: (byte)160, T: 0);
            mat.Color = new Color(c.R, c.G, c.B);
            mat.Transparency = c.T;
            mat.MaterialClass = "Roofix";
            mat.Shininess = name.Contains("esmaltada") || name.Contains("Aço") || name.Contains("Alumínio") || name.Contains("Cobre") ? 90 : 20;
            // corte cheio, um pouco mais escuro: as peças ficam legíveis no corte de detalhamento
            try
            {
                var solid = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                    .FirstOrDefault(f => f.GetFillPattern().IsSolidFill && f.GetFillPattern().Target == FillPatternTarget.Drafting);
                if (solid != null)
                {
                    mat.CutForegroundPatternId = solid.Id;
                    mat.CutForegroundPatternColor = new Color((byte)(c.R * 0.8), (byte)(c.G * 0.8), (byte)(c.B * 0.8));
                }
            }
            catch { }
            Appearance.Assign(doc, mat, new Color(c.R, c.G, c.B), null, 0, 0);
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

/// <summary>
/// Aparência (vista Realista / renderização) dos materiais do Roofix: copia o ativo "Genérico" da biblioteca,
/// aplica a cor e, opcionalmente, uma imagem com escala real (modo textura das telhas).
/// </summary>
public static class Appearance
{
    static Asset _generic;
    static bool _searched;

    static Asset Generic(Document doc)
    {
        if (_searched) return _generic;
        _searched = true;
        try
        {
            var lib = doc.Application.GetAssets(AssetType.Appearance);
            _generic = lib.FirstOrDefault(a => a.Name == "Generic") ?? lib.FirstOrDefault(a => a.Name.IndexOf("Generic", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? lib.FirstOrDefault(a => a.Name.IndexOf("Genéric", StringComparison.OrdinalIgnoreCase) >= 0);
        }
        catch { _generic = null; }
        return _generic;
    }

    /// <param name="bitmap">Imagem (PNG) aplicada como cor difusa; null = só a cor.</param>
    /// <param name="sizeX">Tamanho real da imagem (m) na direção X.</param>
    /// <summary>Alternativa quando a biblioteca não tem o ativo "Generic": duplica uma aparência genérica que já está no projeto.</summary>
    static AppearanceAssetElement DuplicateGenericFromProject(Document doc, string name)
    {
        foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(AppearanceAssetElement)).Cast<AppearanceAssetElement>())
        {
            try
            {
                var a = e.GetRenderingAsset();
                if (a != null && a.FindByName(Autodesk.Revit.DB.Visual.Generic.GenericDiffuse) != null) return e.Duplicate(name);
            }
            catch { }
        }
        return null;
    }

    /// <summary>Converte metros para a unidade do próprio ativo (polegada, cm, m… conforme o ativo).</summary>
    static double InAssetUnits(Autodesk.Revit.DB.Visual.AssetPropertyDistance p, double meters)
    {
        try { return UnitUtils.ConvertFromInternalUnits(Conv.ToFt(meters), p.GetUnitTypeId()); }
        catch { return Conv.ToFt(meters) * 12; } // padrão dos ativos: polegada
    }

    public static void Assign(Document doc, Material mat, Color color, string bitmap, double sizeX, double sizeY)
    {
        try
        {
            var taken = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(AppearanceAssetElement)).Select(e => e.Name));
            var name = mat.Name;
            for (int k = 2; taken.Contains(name); k++) name = $"{mat.Name} {k}";
            var g = Generic(doc);
            var aae = g != null ? AppearanceAssetElement.Create(doc, name, g) : DuplicateGenericFromProject(doc, name);
            if (aae == null) return;
            mat.AppearanceAssetId = aae.Id;
            using var scope = new Autodesk.Revit.DB.Visual.AppearanceAssetEditScope(doc);
            var a = scope.Start(aae.Id);
            if (a.FindByName(Autodesk.Revit.DB.Visual.Generic.GenericDiffuse) is Autodesk.Revit.DB.Visual.AssetPropertyDoubleArray4d diffuse)
            {
                diffuse.SetValueAsColor(color);
                if (!string.IsNullOrEmpty(bitmap) && File.Exists(bitmap))
                {
                    try
                    {
                        if (diffuse.NumberOfConnectedProperties == 0) diffuse.AddConnectedAsset("UnifiedBitmapSchema");
                        if (diffuse.GetSingleConnectedAsset() is Asset bmp)
                        {
                            if (bmp.FindByName(Autodesk.Revit.DB.Visual.UnifiedBitmap.UnifiedbitmapBitmap) is Autodesk.Revit.DB.Visual.AssetPropertyString path && path.IsValidValue(bitmap))
                                path.Value = bitmap;
                            if (bmp.FindByName(Autodesk.Revit.DB.Visual.UnifiedBitmap.TextureRealWorldScaleX) is Autodesk.Revit.DB.Visual.AssetPropertyDistance sx && sizeX > 0)
                                sx.Value = InAssetUnits(sx, sizeX);
                            if (bmp.FindByName(Autodesk.Revit.DB.Visual.UnifiedBitmap.TextureRealWorldScaleY) is Autodesk.Revit.DB.Visual.AssetPropertyDistance sy && sizeY > 0)
                                sy.Value = InAssetUnits(sy, sizeY);
                        }
                    }
                    catch { /* fica só a cor */ }
                }
            }
            scope.Commit(true);
        }
        catch (Exception ex) { Roofix.Revit.Services.Session.Log("Aparência: " + ex.Message); }
    }
}
