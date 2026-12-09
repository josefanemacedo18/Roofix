using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Roofix.Core.Catalog;
using Roofix.Core.Engine;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;
using Roofix.Core.Settings;
using Roofix.Core.Covering;
using Roofix.Core.Tests;

// Uso: Roofix.Viz <pasta de saída> [exemplo ...]   (exemplos: gable hip L shed)
// Gera <exemplo>.glb e <exemplo>.json (estatísticas) com a mesma malha que vai para o Revit.
var outDir = args.Length > 0 ? args[0] : "viz-out";
Directory.CreateDirectory(outDir);
var names = args.Length > 1 ? args.Skip(1).ToArray() : new[] { "gable", "hip", "L" };
var cat = CatalogDefaults.Create();
if (names.Contains("detalhe"))
{
    // cortes de detalhe 2D em SVG (beiral, platibanda, cumeeira; com e sem notas)
    var cases = new (string Name, Roofix.Core.Detail.DetailInput In)[]
    {
        ("beiral", new() { Kind = Roofix.Core.Detail.DetailKind.Beiral }),
        ("beiral-laje", new() { Kind = Roofix.Core.Detail.DetailKind.Beiral, Trusses = false, Slab = true }),
        ("beiral-notas", new() { Kind = Roofix.Core.Detail.DetailKind.Beiral, Annotate = true }),
        ("platibanda", new() { Kind = Roofix.Core.Detail.DetailKind.Platibanda, Trusses = false }),
        ("platibanda-notas", new() { Kind = Roofix.Core.Detail.DetailKind.Platibanda, Trusses = false, Annotate = true }),
        ("cumeeira", new() { Kind = Roofix.Core.Detail.DetailKind.Cumeeira }),
        ("cumeeira-pontalete", new() { Kind = Roofix.Core.Detail.DetailKind.Cumeeira, Trusses = false, Annotate = true }),
    };
    foreach (var (n, inp) in cases)
    {
        var dd = Roofix.Core.Detail.DetailBuilder.Build(inp, cat);
        File.WriteAllText(Path.Combine(outDir, n + ".svg"), Roofix.Core.Detail.DetailSvg.Render(dd, 10));
        Console.WriteLine($"{n}: {dd.Regions.Count} regiões, {dd.Lines.Count} linhas, {dd.Notes.Count} notas");
    }
    return;
}
foreach (var name in names)
{
    var baseName = name.Split('-')[0];
    var input = baseName switch { "hip" => RoofSamples.Hip(), "L" => RoofSamples.LShape(), "shed" => RoofSamples.Shed(), "hip24" => RoofSamples.Hip(24, 14), _ => RoofSamples.Gable() };
    var m = RoofSamples.Analyze(input);
    var t = new CoverTemplate();
    if (name.Contains("-laje")) t.Framing.Support = SupportMode.PontaletesSobreLaje;
    if (name.Contains("-paredes")) t.Framing.Support = SupportMode.Paredes;
    if (name.Contains("-leve")) { t.Covering.Detail = DetailLevel.Leve; }
    if (name.Contains("-alto")) { t.Covering.Detail = DetailLevel.Alto; }
    var ids = RoofixEngine.DefaultSet(m);
    var sw = Stopwatch.StartNew();
    if (name.Contains("-ret")) { t.Drainage.Downpipe = "Condutor PVC retangular 10×6,5"; t.Drainage.Gutter = "Moldura (americana) alumínio branca 13 cm"; t.Drainage.Foot = DownpipeFoot.JoelhoParaCaixa; }
    if (name.Contains("-45")) { t.Drainage.Bend = DownpipeBend.Curva45; t.Drainage.Foot = DownpipeFoot.CaixaDeAreia; }
    if (name.Contains("-plat")) t.Drainage.Gutter = "Platibanda (caixa) galvanizada 30×20";
    var results = RoofixEngine.RunSet(m, t, cat, ids);
    if (name.Contains("-cond"))
    {
        // condutores indicados: um clique na parede a 0,8 m de cada ponta dos beirais
        var pts = new List<Vec3>();
        foreach (var e in m.EdgesOf(EdgeType.Beiral))
        {
            var o = RoofGeometryHelpers.OutwardOf(m, e).Horizontal.Normalize();
            var dir = (e.B - e.A).Horizontal.Normalize();
            if (e.Length < 2) continue;
            pts.Add(e.A + dir * 0.8 - o * t.Framing.Overhang - Vec3.UnitZ * 1.0);
        }
        var i0 = results.FindIndex(r => r.Tool == Tools.Drenagem);
        var dr = RoofixEngine.Run(Tools.Drenagem, m, t, cat, new ToolInput { Downpipes = pts });
        if (i0 >= 0) results[i0] = dr; else results.Add(dr);
    }
    var genMs = sw.ElapsedMilliseconds;
    Console.WriteLine($"{name}: geração {genMs} ms");
    sw.Restart();
    var mb = new MeshBuilder(cat) { Detail = t.Covering.Detail };
    var glb = new Glb();
    var stats = new Dictionary<string, object>();
    foreach (var r in results)
    {
        int tris = 0, empty = 0;
        foreach (var e in r.Elements)
        {
            var esw = Stopwatch.StartNew();
            var parts = mb.Build(e);
            if (esw.ElapsedMilliseconds > 300) Console.WriteLine($"  lento: {r.Tool} {e.Key} {e.Kind} partes={e.Parts?.Count} {esw.ElapsedMilliseconds} ms");
            if (parts.Count == 0) { empty++; continue; }
            foreach (var p in parts)
            {
                var c = MaterialPalette.Resolve(p.Material, p.Color);
                glb.Add($"{r.Tool}/{e.Role}|{c.R},{c.G},{c.B},{c.T}", c, p.Mesh);
                tris += p.Mesh.TriangleCount;
            }
        }
        stats[r.Tool] = new { elements = r.Elements.Count, triangles = tris, empty, issues = r.Issues.Select(i => i.ToString()).ToList(), summary = r.Summary };
    }
    // contexto: laje (modo pontaletes) e paredes sob o beiral
    var est = results.FirstOrDefault(r => r.Tool == "Estrutura");
    if (est != null && est.Summary.TryGetValue("Cota da laje", out var cl) && double.TryParse(cl.Replace(" m", "").Replace(",", "."), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var zl))
        foreach (var fp in m.Footprint)
        {
            var inner = Poly2.Offset(Poly2.EnsureCcw(fp), t.Framing.Overhang - 0.1);
            glb.Add("Contexto|laje", (200, 200, 195, 0), Mesh.Slab(inner.Select(v => new Vec3(v.X, v.Y, zl)).ToList(), null, -Vec3.UnitZ, 0.12));
        }
    var plates = est?.Elements.Where(e => e.Role == "Frechal" && e.Data.ContainsKey("Apoio")).ToList();
    double? wallTop = plates != null && plates.Count > 0 ? plates.Min(e => e.Start.Z) - cat.Profile(plates[0].Profile).Depth / 2 : null;
    foreach (var w in Viz.Walls(m, t.Framing.Overhang, wallTop)) glb.Add("Contexto|parede", (225, 220, 210, 0), w);
    var meshMs = sw.ElapsedMilliseconds;
    glb.Write(Path.Combine(outDir, name + ".glb"));
    stats["_tempo_ms"] = new { geracao = genMs, malha = meshMs };
    File.WriteAllText(Path.Combine(outDir, name + ".json"), JsonSerializer.Serialize(stats, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"{name}: geração {genMs} ms, malha {meshMs} ms, {glb.Triangles} triângulos");
}

static class Viz
{
    public static Action<string, CoverTemplate> Configure;

    /// <summary>Paredes de contexto: contorno da cobertura recuado pelo beiral, do piso ao frechal.</summary>
    public static IEnumerable<Mesh> Walls(RoofModel m, double overhang, double? top)
    {
        foreach (var fp in m.Footprint)
        {
        if (fp == null || fp.Count < 3) continue;
        var inner = Poly2.Offset(Poly2.EnsureCcw(fp), Math.Max(overhang, 0.3));
        if (inner == null || inner.Count < 3) continue;
        var z1 = top ?? m.MinZ - 0.05; var z0 = z1 - 2.8;
        for (int i = 0; i < inner.Count; i++)
        {
            var a = inner[i]; var b = inner[(i + 1) % inner.Count];
            var d = (b - a); var L = d.Length; if (L < 0.1) continue;
            var c = (a + b) * 0.5;
            yield return Mesh.Box(new Vec3(c.X, c.Y, (z0 + z1) / 2), new Vec3(d.X, d.Y, 0), new Vec3(-d.Y, d.X, 0), L + 0.15, 0.15, z1 - z0);
        }
        }
    }
}

/// <summary>Escritor mínimo de glTF binário (triângulos soltos, normais por face).</summary>
sealed class Glb
{
    readonly Dictionary<string, (List<float> Pos, List<float> Nor, (byte R, byte G, byte B, int T) Col)> _groups = new();
    public int Triangles;

    public void Add(string key, (byte R, byte G, byte B, int T) col, Mesh m)
    {
        if (!_groups.TryGetValue(key, out var g)) _groups[key] = g = (new List<float>(), new List<float>(), col);
        for (int i = 0; i + 2 < m.T.Count; i += 3)
        {
            var a = m.V[m.T[i]]; var b = m.V[m.T[i + 1]]; var c = m.V[m.T[i + 2]];
            var n = (b - a).Cross(c - a).Normalize();
            foreach (var p in new[] { a, b, c })
            {
                g.Pos.Add((float)p.X); g.Pos.Add((float)p.Z); g.Pos.Add((float)-p.Y);
                g.Nor.Add((float)n.X); g.Nor.Add((float)n.Z); g.Nor.Add((float)-n.Y);
            }
            Triangles++;
        }
    }

    public void Write(string path)
    {
        var bin = new MemoryStream();
        var bw = new BinaryWriter(bin);
        var meshes = new List<object>(); var materials = new List<object>(); var accessors = new List<object>(); var views = new List<object>(); var nodes = new List<object>();
        foreach (var (key, g) in _groups)
        {
            if (g.Pos.Count == 0) continue;
            int vcount = g.Pos.Count / 3;
            float[] mn = { float.MaxValue, float.MaxValue, float.MaxValue }, mx = { float.MinValue, float.MinValue, float.MinValue };
            for (int i = 0; i < g.Pos.Count; i++) { mn[i % 3] = Math.Min(mn[i % 3], g.Pos[i]); mx[i % 3] = Math.Max(mx[i % 3], g.Pos[i]); }
            int posView = views.Count; long off = bin.Length;
            foreach (var f in g.Pos) bw.Write(f);
            views.Add(new { buffer = 0, byteOffset = off, byteLength = g.Pos.Count * 4 });
            int norView = views.Count; off = bin.Length;
            foreach (var f in g.Nor) bw.Write(f);
            views.Add(new { buffer = 0, byteOffset = off, byteLength = g.Nor.Count * 4 });
            int pa = accessors.Count;
            accessors.Add(new { bufferView = posView, componentType = 5126, count = vcount, type = "VEC3", min = mn, max = mx });
            accessors.Add(new { bufferView = norView, componentType = 5126, count = vcount, type = "VEC3" });
            int mat = materials.Count;
            var alpha = g.Col.T > 0 ? 1 - g.Col.T / 100.0 : 1.0;
            materials.Add(new
            {
                name = key,
                pbrMetallicRoughness = new { baseColorFactor = new[] { Lin(g.Col.R), Lin(g.Col.G), Lin(g.Col.B), alpha }, metallicFactor = 0.0, roughnessFactor = 0.85 },
                doubleSided = true,
                alphaMode = g.Col.T > 0 ? "BLEND" : "OPAQUE"
            });
            meshes.Add(new { name = key, primitives = new[] { new { attributes = new Dictionary<string, int> { ["POSITION"] = pa, ["NORMAL"] = pa + 1 }, material = mat } } });
            nodes.Add(new { mesh = meshes.Count - 1, name = key });
        }
        var json = new
        {
            asset = new { version = "2.0", generator = "Roofix.Viz" },
            scene = 0,
            scenes = new[] { new { nodes = Enumerable.Range(0, nodes.Count).ToArray() } },
            nodes, meshes, materials, accessors, bufferViews = views,
            buffers = new[] { new { byteLength = bin.Length } }
        };
        var js = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(json));
        int jsPad = (4 - js.Length % 4) % 4; int binPad = (int)((4 - bin.Length % 4) % 4);
        using var fs = File.Create(path);
        var w = new BinaryWriter(fs);
        w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + js.Length + jsPad + 8 + bin.Length + binPad));
        w.Write((uint)(js.Length + jsPad)); w.Write(0x4E4F534Au); w.Write(js); for (int i = 0; i < jsPad; i++) w.Write((byte)' ');
        w.Write((uint)(bin.Length + binPad)); w.Write(0x004E4942u); w.Write(bin.ToArray()); for (int i = 0; i < binPad; i++) w.Write((byte)0);
    }

    static double Lin(byte c) { var s = c / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
}
