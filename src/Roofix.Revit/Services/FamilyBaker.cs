using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Revit.Infrastructure;
using CoreCatalog = Roofix.Core.Catalog.Catalog;

namespace Roofix.Revit.Services;

/// <summary>
/// Peças do madeiramento/ferragem como famílias do Revit: cada peça diferente (perfil, comprimento, inclinação e cortes de ponta)
/// vira uma família "Roofix …" de Modelo genérico com o sólido real e parâmetro de material; peças iguais reaproveitam a mesma família.
/// A geometria da família fica no sistema local da peça (origem no início, X na direção horizontal da peça, Z vertical),
/// então a instância só precisa de posição e rotação em torno do eixo vertical.
/// </summary>
public sealed class FamilyBaker
{
    public const string Prefix = "Roofix ";
    public const string MaterialParam = "Material Roofix";
    const string SubcategoryName = "Roofix Madeiramento e ferragem";

    readonly Document _doc;
    readonly ShapeFactory _shapes;
    readonly string _templateHint;
    string _template;
    bool _templateSearched;
    readonly Dictionary<string, FamilySymbol> _symbols = new();
    readonly HashSet<string> _failed = new();

    public int Families { get; private set; }
    public int Instances { get; private set; }
    public string Problem { get; private set; }

    public FamilyBaker(Document doc, CoreCatalog cat, string templateHint)
    {
        _doc = doc;
        _shapes = new ShapeFactory(doc, cat) { ForFamily = true, UseMesh = false };
        _templateHint = templateHint;
    }

    /// <summary>Funções que viram família (as demais seguem como forma direta: ripas, chapas, placas).</summary>
    static readonly HashSet<string> Roles = new()
    {
        Role.BanzoSuperior, Role.BanzoInferior, Role.Montante, Role.Diagonal, Role.Terca, Role.Cumeeira, Role.Caibro, Role.Frechal,
        Role.Espigao, Role.Rincao, Role.Contraventamento, Role.Travamento, Role.TiranteTerca, Role.Chevron
    };

    public static bool Wants(GenElement g) => g.Kind == ShapeKind.Member && g.Category == Cat.Estrutura && Roles.Contains(g.Role);

    // ------------------------------------------------------------------ sistema local
    /// <summary>X horizontal da peça (ou do lado, se a peça é vertical), Z vertical.</summary>
    static (Vec3 X, Vec3 Y, Vec3 Z) Frame(GenElement g)
    {
        var axis = g.End - g.Start;
        var x = axis.Horizontal;
        if (x.Length < 1e-6)
        {
            var up = Gen.UpFor(axis.Normalize(), g.Up.IsZero() ? Vec3.UnitX : g.Up);
            x = Gen.SideFor(axis.Normalize(), up).Horizontal;
        }
        if (x.Length < 1e-6) x = Vec3.UnitX;
        x = x.Normalize();
        var z = Vec3.UnitZ;
        var y = z.Cross(x).Normalize();
        return (x, y, z);
    }

    static Vec3 ToLocal(Vec3 p, Vec3 o, (Vec3 X, Vec3 Y, Vec3 Z) f) { var d = p - o; return new Vec3(d.Dot(f.X), d.Dot(f.Y), d.Dot(f.Z)); }
    static Vec3 DirLocal(Vec3 v, (Vec3 X, Vec3 Y, Vec3 Z) f) => new(v.Dot(f.X), v.Dot(f.Y), v.Dot(f.Z));

    /// <summary>Cópia da peça no sistema local.</summary>
    static GenElement Localize(GenElement g, out (Vec3 X, Vec3 Y, Vec3 Z) f)
    {
        f = Frame(g);
        var l = ResultStore.Clone(g);
        var o = g.Start;
        var fr = f;
        l.Start = Vec3.Zero;
        l.End = ToLocal(g.End, o, fr);
        l.Up = DirLocal(g.Up, fr);
        l.Cuts = g.Cuts.Select(c => new CutPlane { Point = ToLocal(c.Point, o, fr), Normal = DirLocal(c.Normal, fr) }).ToList();
        return l;
    }

    /// <summary>Assinatura estável (independente do processo) da geometria local + material.</summary>
    static string Signature(GenElement local, string material)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(local.GeometryHash() + "|" + material));
        return Convert.ToHexString(bytes, 0, 4).ToLowerInvariant();
    }

    static string Clean(string s)
    {
        var bad = "\\:{}[]|;<>?`~\"/*";
        var sb = new StringBuilder();
        foreach (var ch in s ?? "") sb.Append(bad.Contains(ch) ? '-' : ch);
        return sb.ToString().Trim();
    }

    // ------------------------------------------------------------------ modelo de família
    string Template()
    {
        if (_templateSearched) return _template;
        _templateSearched = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(_templateHint) && File.Exists(_templateHint)) return _template = _templateHint;
            var roots = new List<string>();
            try { if (!string.IsNullOrEmpty(_doc.Application.FamilyTemplatePath)) roots.Add(_doc.Application.FamilyTemplatePath); } catch { }
            var ver = _doc.Application.VersionNumber;
            var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            roots.Add(Path.Combine(pd, "Autodesk", $"RVT {ver}", "Family Templates"));
            string[] skip = { "face", "wall", "line", "adaptive", "pattern", "two level", "ceiling", "floor", "roof", "hosted", "rail", "baluster",
                "face", "baseado", "adaptativ", "padrão", "parede", "piso", "forro", "telhado", "linha", "dois níveis", "hospedad", "guarda" };
            var cands = new List<string>();
            foreach (var r in roots.Distinct().Where(Directory.Exists))
                cands.AddRange(Directory.EnumerateFiles(r, "*.rft", SearchOption.AllDirectories));
            var generic = cands.Where(c =>
            {
                var n = Path.GetFileNameWithoutExtension(c).ToLowerInvariant();
                return (n.Contains("generic model") || n.Contains("genérico") || n.Contains("generico") || n.Contains("modelo genérico"))
                    && !skip.Any(k => n.Contains(k));
            }).ToList();
            _template = generic.OrderByDescending(c => c.ToLowerInvariant().Contains("metric") || c.ToLowerInvariant().Contains("métric"))
                .ThenBy(c => c.ToLowerInvariant().Contains("english") || c.ToLowerInvariant().Contains("imperial") ? 1 : 0)
                .ThenBy(c => c.Length).FirstOrDefault();
        }
        catch (Exception ex) { Session.Log("Modelo de família: " + ex.Message); }
        if (_template == null) Problem = "Modelo de família 'Modelo genérico métrico.rft' não encontrado (Configurações › Geral › Modelo de família). As peças foram criadas como forma direta.";
        return _template;
    }

    sealed class LoadOptions : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) { overwriteParameterValues = false; return true; }
        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        { source = FamilySource.Family; overwriteParameterValues = false; return true; }
    }

    static string NameFor(GenElement g, GenElement local)
    {
        var sig = Signature(local, g.MaterialName);
        var len = g.Start.DistanceTo(g.End);
        return Clean($"{Prefix}{g.Role} {g.Profile} {len * 1000:0} mm {sig}");
    }

    /// <summary>
    /// Pasta das famílias pré-criadas, separada por versão do Revit (um .rfa salvo no 2027 não abre no 2025)
    /// e por versão do plugin (a geometria pode mudar entre versões).
    /// </summary>
    string CacheDir => Path.Combine(Path.GetTempPath(), "Roofix", "Familias",
        $"R{_doc.Application.VersionNumber}-v{typeof(FamilyBaker).Assembly.GetName().Version?.ToString(3) ?? "0"}");
    string FileFor(string name) => Path.Combine(CacheDir, name + ".rfa");

    /// <summary>Limite de famílias novas por operação: telhados com muitas peças diferentes (espigões, rincões) ficam lentos.</summary>
    public const int MaxNewFamilies = 150;
    int _baked;

    bool CanBake()
    {
        if (_baked < MaxNewFamilies) return true;
        Problem = $"Limite de {MaxNewFamilies} famílias novas por operação atingido; as demais peças diferentes ficaram como forma direta (gere de novo para completar).";
        return false;
    }

    HashSet<string> _loaded;
    bool Loaded(string name)
    {
        _loaded ??= new HashSet<string>(new FilteredElementCollector(_doc).OfClass(typeof(Family)).Select(f => f.Name).Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)));
        return _loaded.Contains(name);
    }

    /// <summary>
    /// Cria antes (sem transação aberta no projeto) os arquivos .rfa das peças que ainda não estão no projeto;
    /// dentro da transação elas só são carregadas.
    /// </summary>
    public int Prebake(IEnumerable<GenElement> elements)
    {
        int n = 0;
        foreach (var g in elements.Where(Wants))
        {
            try
            {
                var local = Localize(g, out _);
                var name = NameFor(g, local);
                if (Loaded(name) || File.Exists(FileFor(name)) || _failed.Contains(name)) continue;
                if (!CanBake()) return n;
                var tpl = Template();
                if (tpl == null) return n;
                if (Bake(tpl, name, local) != null) n++; else _failed.Add(name);
            }
            catch (Exception ex) { Session.Log("Pré-criação de família: " + ex.Message); }
        }
        return n;
    }

    /// <summary>Tipo da família desta peça (cria e carrega se ainda não existe). Deve rodar dentro de uma transação do projeto.</summary>
    FamilySymbol Symbol(GenElement g, GenElement local)
    {
        var name = NameFor(g, local);
        if (_symbols.TryGetValue(name, out var cached)) return cached;
        if (_failed.Contains(name)) return null;

        var fam = new FilteredElementCollector(_doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(x => x.Name == name);
        if (fam == null)
        {
            var file = FileFor(name);
            if (!File.Exists(file))
            {
                if (!CanBake()) return null; // não marca como falha: outra operação pode criar
                var tpl = Template();
                if (tpl == null) { _failed.Add(name); return null; }
                file = Bake(tpl, name, local);
                if (file == null) { _failed.Add(name); return null; }
            }
            try
            {
                if (!_doc.LoadFamily(file, new LoadOptions(), out fam) || fam == null)
                    fam = new FilteredElementCollector(_doc).OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(x => x.Name == name);
            }
            catch (Exception ex) { Problem = "Carregar família: " + ex.Message; }
            if (fam == null) { _failed.Add(name); return null; }
            _loaded?.Add(name);
            Families++;
        }
        var sym = fam.GetFamilySymbolIds().Select(id => _doc.GetElement(id) as FamilySymbol).FirstOrDefault(s => s != null);
        if (sym == null) { _failed.Add(name); return null; }
        if (!sym.IsActive) sym.Activate();
        var mp = sym.LookupParameter(MaterialParam);
        var mat = _shapes.Material(g.MaterialName, g.Color);
        if (mp != null && !mp.IsReadOnly && mp.AsElementId() != mat) mp.Set(mat);
        sym.get_Parameter(BuiltInParameter.ALL_MODEL_DESCRIPTION)?.Set($"{g.Role} {g.Profile}");
        sym.get_Parameter(BuiltInParameter.ALL_MODEL_MODEL)?.Set(g.Profile ?? "");
        _symbols[name] = sym;
        return sym;
    }

    /// <summary>Cria o arquivo .rfa da peça no sistema local. Retorna o caminho ou null.</summary>
    string Bake(string template, string name, GenElement local)
    {
        Document fd = null;
        _baked++;
        try
        {
            var solids = _shapes.Build(local)?.OfType<Solid>().ToList();
            if (solids == null || solids.Count == 0) return null;
            fd = _doc.Application.NewFamilyDocument(template);
            using (var t = new Transaction(fd, "Roofix: peça"))
            {
                t.Start();
                var fm = fd.FamilyManager;
                if (fm.CurrentType == null) fm.NewType("Padrão");
                FamilyParameter mp = null;
                try { mp = fm.AddParameter(MaterialParam, GroupTypeId.Materials, SpecTypeId.Reference.Material, false); } catch { }
                Category sub = null;
                try
                {
                    var cat = fd.OwnerFamily.FamilyCategory;
                    sub = cat.SubCategories.Cast<Category>().FirstOrDefault(c => c.Name == SubcategoryName) ?? fd.Settings.Categories.NewSubcategory(cat, SubcategoryName);
                }
                catch { }
                foreach (var s in solids)
                {
                    var ffe = FreeFormElement.Create(fd, s);
                    if (sub != null) try { ffe.Subcategory = sub; } catch { }
                    var p = ffe.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM);
                    if (p != null && mp != null) try { fm.AssociateElementParameterToFamilyParameter(p, mp); } catch { }
                }
                try { fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_ALWAYS_VERTICAL)?.Set(1); } catch { }
                try { fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_SHARED)?.Set(0); } catch { }
                t.Commit();
            }
            Directory.CreateDirectory(CacheDir);
            var file = FileFor(name);
            fd.SaveAs(file, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 });
            return file;
        }
        catch (Exception ex)
        {
            Problem = "Criar família: " + ex.Message;
            Session.Log($"Família {name}: {ex}");
            return null;
        }
        finally { try { fd?.Close(false); } catch { } }
    }

    // ------------------------------------------------------------------ instância
    /// <summary>Cria a instância da peça (ou null para cair na forma direta). Deve rodar dentro de uma transação.</summary>
    public FamilyInstance Place(GenElement g, Level level)
    {
        try
        {
            if (level == null) return null;
            var local = Localize(g, out var f);
            var sym = Symbol(g, local);
            if (sym == null) return null;
            var at = Conv.P(g.Start);
            FamilyInstance fi = null;
            try
            {
                fi = _doc.Create.NewFamilyInstance(at, sym, level, StructuralType.NonStructural);
                var ang = Math.Atan2(f.X.Y, f.X.X);
                if (Math.Abs(ang) > 1e-9) ElementTransformUtils.RotateElement(_doc, fi.Id, Line.CreateUnbound(at, XYZ.BasisZ), ang);
                if (fi.Location is LocationPoint lp)
                {
                    var d = at - lp.Point;
                    if (d.GetLength() > 1e-6) ElementTransformUtils.MoveElement(_doc, fi.Id, d);
                }
                // confere a posição final: instância fora do lugar não fica no modelo
                if (fi.Location is LocationPoint chk && chk.Point.DistanceTo(at) > 0.01) throw new InvalidOperationException("instância fora da posição");
            }
            catch
            {
                // sem peça órfã solta no modelo: a peça vira forma direta no lugar certo
                if (fi != null) try { _doc.Delete(fi.Id); } catch { }
                throw;
            }
            fi.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.Set(g.Mark ?? "");
            Instances++;
            return fi;
        }
        catch (Exception ex) { Problem = "Inserir família: " + ex.Message; Session.Log($"Inserir {g.Key}: {ex}"); return null; }
    }

    /// <summary>Exclui famílias "Roofix …" sem nenhuma instância (peças que mudaram). Deve rodar dentro de uma transação.</summary>
    public static int PurgeUnused(Document doc)
    {
        int n = 0;
        var used = new HashSet<ElementId>(new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Select(i => i.Symbol.Family.Id));
        foreach (var fam in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Where(x => x.Name.StartsWith(Prefix, StringComparison.Ordinal)).ToList())
        {
            if (used.Contains(fam.Id)) continue;
            bool ours = fam.GetFamilySymbolIds().Select(id => doc.GetElement(id)).Any(s => s?.LookupParameter(MaterialParam) != null);
            if (!ours) continue;
            try { doc.Delete(fam.Id); n++; } catch { }
        }
        return n;
    }
}
