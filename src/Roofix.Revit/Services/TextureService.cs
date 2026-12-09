using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.DB;
using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Revit.Infrastructure;
using WColor = System.Windows.Media.Color;
using Color = Autodesk.Revit.DB.Color;

namespace Roofix.Revit.Services;

/// <summary>
/// Modo textura das telhas: em vez de modelar as fiadas, pinta a face superior de cada água com um material próprio
/// (hachura de modelo no módulo da telha + imagem com o relevo para a vista Realista). Leve e reversível.
/// </summary>
public static class TextureService
{
    const double Tol = 0.03; // m

    /// <summary>Pinta as águas do lote. Deve rodar dentro de uma transação.</summary>
    public static int Paint(Document doc, Element roof, LotRecord lot, IReadOnlyList<TextureSpec> specs, ApplyReport rep)
    {
        Unpaint(doc, roof, lot);
        if (specs == null || specs.Count == 0) return 0;
        var faces = TopFaces(roof);
        var cache = new Dictionary<string, ElementId>();
        int n = 0;
        foreach (var t in specs)
        {
            var face = Match(faces, t.Point, t.Normal);
            if (face == null) { rep.Messages.Add($"Textura: a face da água {t.PlaneId} não foi encontrada no telhado."); continue; }
            try
            {
                var mat = MaterialFor(doc, t, cache);
                if (mat == ElementId.InvalidElementId) continue;
                doc.Paint(roof.Id, face, mat);
                lot.Painted.Add(new[] { t.Point.X, t.Point.Y, t.Point.Z, t.Normal.X, t.Normal.Y, t.Normal.Z });
                n++;
            }
            catch (Exception ex) { rep.Messages.Add($"Textura (água {t.PlaneId}): {ex.Message}"); }
        }
        if (n > 0) rep.Messages.Add($"Textura: {n} água(s) pintada(s). Para alinhar a hachura ao beiral use Alinhar (AL) com Tab sobre a linha da hachura.");
        return n;
    }

    /// <summary>Retira a pintura aplicada pelo lote.</summary>
    public static void Unpaint(Document doc, Element roof, LotRecord lot)
    {
        if (lot.Painted == null || lot.Painted.Count == 0 || roof == null) { lot.Painted ??= new(); return; }
        var faces = TopFaces(roof);
        foreach (var p in lot.Painted.Where(p => p != null && p.Length >= 6))
        {
            var face = Match(faces, new Vec3(p[0], p[1], p[2]), new Vec3(p[3], p[4], p[5]));
            if (face == null) continue;
            try { if (doc.IsPainted(roof.Id, face)) doc.RemovePaint(roof.Id, face); } catch { }
        }
        lot.Painted.Clear();
    }

    static List<Face> TopFaces(Element roof)
    {
        var l = new List<Face>();
        try
        {
            if (roof is HostObject ho)
                foreach (var r in HostObjectUtils.GetTopFaces(ho))
                    if (ho.GetGeometryObjectFromReference(r) is Face f) l.Add(f);
        }
        catch { }
        if (l.Count > 0) return l;
        var ge = roof.get_Geometry(new Options { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine });
        if (ge == null) return l;
        foreach (var o in ge)
            if (o is Solid s)
                foreach (Face f in s.Faces)
                    if (f is PlanarFace pf && pf.FaceNormal.Z > 0.05) l.Add(f);
        return l;
    }

    static Face Match(List<Face> faces, Vec3 point, Vec3 normal)
    {
        var pt = Conv.P(point);
        var n = normal.Normalize();
        Face best = null; double bd = double.MaxValue;
        foreach (var f in faces)
        {
            if (f is PlanarFace pf)
            {
                var fn = Conv.V(pf.FaceNormal).Normalize();
                if (fn.Dot(n) < 0.98) continue;
            }
            var pr = f.Project(pt);
            if (pr == null) continue;
            var d = Conv.ToM(pr.Distance);
            if (d < bd) { bd = d; best = f; }
        }
        return bd < Math.Max(Tol, 0.6) ? best : null;
    }

    /// <summary>Material "Roofix … (textura)": cor da telha, hachura de modelo no módulo e imagem de relevo.</summary>
    static ElementId MaterialFor(Document doc, TextureSpec t, Dictionary<string, ElementId> cache)
    {
        var name = string.IsNullOrWhiteSpace(t.Material) ? $"Roofix {t.Tile} (textura)" : t.Material;
        if (!name.StartsWith("Roofix", StringComparison.Ordinal)) name = "Roofix " + name;
        // o módulo (galga) entra no nome: a mesma telha com outra galga precisa de outra hachura
        name = $"{name} {t.ModuleWidth * 100:0.#}x{t.ModuleLength * 100:0.#}";
        var key = name;
        if (cache.TryGetValue(key, out var id)) return id;
        var mat = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(m => m.Name == name);
        if (mat == null)
        {
            var mid = Material.Create(doc, name);
            mat = (Material)doc.GetElement(mid);
            var c = Materials.Hex(t.Color) ?? ((byte)178, (byte)74, (byte)46);
            var color = new Color(c.R, c.G, c.B);
            mat.Color = color;
            mat.MaterialClass = "Roofix";
            mat.Shininess = 25;
            try
            {
                var fp = PatternFor(doc, t);
                if (fp != ElementId.InvalidElementId)
                {
                    mat.SurfaceForegroundPatternId = fp;
                    mat.SurfaceForegroundPatternColor = new Color((byte)(c.R * 0.55), (byte)(c.G * 0.55), (byte)(c.B * 0.55));
                }
            }
            catch { }
            var tile = Session.Catalog.Tile(t.Tile);
            const int repeat = 4;
            var png = tile == null ? null : RenderBitmap(tile, color, repeat);
            Appearance.Assign(doc, mat, color, png, t.ModuleWidth * repeat, t.ModuleLength * repeat);
        }
        cache[key] = mat.Id;
        return mat.Id;
    }

    /// <summary>Hachura de modelo retangular: linhas a cada módulo nas duas direções (fiadas e ondas).</summary>
    static ElementId PatternFor(Document doc, TextureSpec t)
    {
        var name = $"Roofix telha {t.ModuleWidth * 100:0.#}x{t.ModuleLength * 100:0.#} cm";
        var existing = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
            .FirstOrDefault(f => f.Name == name && f.GetFillPattern().Target == FillPatternTarget.Model);
        if (existing != null) return existing.Id;
        var fp = new FillPattern(name, FillPatternTarget.Model, FillPatternHostOrientation.ToHost, 0,
            Conv.ToFt(Math.Max(t.ModuleLength, 0.02)), Conv.ToFt(Math.Max(t.ModuleWidth, 0.02)));
        return FillPatternElement.Create(doc, fp).Id;
    }

    /// <summary>
    /// Imagem do relevo da telha (repeat × repeat módulos): sombreamento pela inclinação do perfil e sombra na sobreposição das fiadas.
    /// </summary>
    static string RenderBitmap(TileSpec tile, Color baseColor, int repeat)
    {
        try
        {
            var dir = Path.Combine(Session.DataDir, "Texturas");
            Directory.CreateDirectory(dir);
            var safe = string.Concat(tile.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) || ch == ' ' ? '_' : ch));
            var file = Path.Combine(dir, $"{safe}_{baseColor.Red:X2}{baseColor.Green:X2}{baseColor.Blue:X2}.png");
            if (File.Exists(file)) return file;
            const int size = 512;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var colW = (double)size / repeat;
                var rowH = (double)size / repeat;
                // colunas: tom pela derivada do perfil (luz vinda da esquerda)
                int samples = 32;
                for (int i = 0; i < samples * repeat; i++)
                {
                    var ph = (i % samples) / (double)samples;
                    var y0 = Roofix.Core.Generation.Sections.TileShape(tile.Profile, ph);
                    var y1 = Roofix.Core.Generation.Sections.TileShape(tile.Profile, ph + 1.0 / samples);
                    var slope = (y1 - y0) * samples * 0.35;
                    var k = Math.Clamp(1.0 - slope, 0.55, 1.25) * (0.88 + 0.12 * y0);
                    var c = WColor.FromRgb(Sh(baseColor.Red, k), Sh(baseColor.Green, k), Sh(baseColor.Blue, k));
                    dc.DrawRectangle(new SolidColorBrush(c), null, new Rect(i * colW / samples, 0, colW / samples + 0.6, size));
                }
                // fiadas: faixa escura no pé (sombra da sobreposição) e leve gradiente
                var lapFrac = tile.LengthM > 0 ? Math.Clamp((tile.LengthM - tile.UsefulLengthM) / Math.Max(tile.UsefulLengthM, 0.01), 0.04, 0.3) : 0.08;
                if (tile.Unit == "un")
                    for (int r = 0; r < repeat; r++)
                    {
                        var top = r * rowH;
                        var grad = new LinearGradientBrush(WColor.FromArgb(90, 0, 0, 0), WColor.FromArgb(0, 0, 0, 0), 90);
                        dc.DrawRectangle(grad, null, new Rect(0, top, size, rowH * lapFrac));
                        dc.DrawRectangle(new SolidColorBrush(WColor.FromArgb(110, 0, 0, 0)), null, new Rect(0, top, size, 1.5));
                    }
            }
            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(file)) enc.Save(fs);
            return file;
        }
        catch (Exception ex) { Session.Log("Textura (imagem): " + ex.Message); return null; }
    }

    static byte Sh(byte v, double k) => (byte)Math.Clamp(v * k, 0, 255);
}
