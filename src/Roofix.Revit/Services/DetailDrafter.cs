using Autodesk.Revit.DB;
using Roofix.Core.Detail;
using Roofix.Core.Geometry;
using Roofix.Revit.Infrastructure;

namespace Roofix.Revit.Services;

/// <summary>
/// Desenha um <see cref="DetailDrawing"/> numa vista de desenho (ViewDrafting): regiões preenchidas com as hachuras de cada material,
/// linhas de detalhe com as penas da NBR 6492 (corte grosso, vista média, fina) e, se pedido, notas com chamada e cotas.
/// Padrões de hachura, tipos de região e estilos de linha "Roofix …" são criados uma vez e reaproveitados.
/// </summary>
public sealed class DetailDrafter
{
    readonly Document _doc;
    readonly Dictionary<Hatch, ElementId> _types = new();
    readonly Dictionary<Pen, GraphicsStyle> _pens = new();
    public int Failed { get; private set; }

    public DetailDrafter(Document doc) { _doc = doc; }

    const double MmFt = 1.0 / 304.8; // 1 mm de papel em pés

    /// <summary>Cria a vista e desenha. Chamar dentro de uma transação.</summary>
    public ViewDrafting Draw(DetailDrawing d, string name, int scale)
    {
        var vft = new FilteredElementCollector(_doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(v => v.ViewFamily == ViewFamily.Drafting)
            ?? throw new InvalidOperationException("O projeto não tem tipo de vista de desenho.");
        var view = ViewDrafting.Create(_doc, vft.Id);
        try { view.Scale = Math.Max(1, scale); } catch { }
        try { view.DetailLevel = ViewDetailLevel.Fine; } catch { }
        var taken = new HashSet<string>(new FilteredElementCollector(_doc).OfClass(typeof(View)).Cast<View>().Select(v => v.Name));
        var n = name;
        for (int k = 2; taken.Contains(n); k++) n = $"{name} ({k})";
        try { view.Name = n; } catch { }

        foreach (var r in d.Regions) Region(view, r);
        foreach (var l in d.Lines) Polyline(view, l.Points, l.Pen, false);
        if (d.Notes.Count > 0 || d.Labels.Count > 0 || d.Dims.Count > 0) Annotations(view, d);
        return view;
    }

    static XYZ P(Vec2 v) => new(Conv.ToFt(v.X), Conv.ToFt(v.Y), 0);

    void Region(View view, DRegion r)
    {
        var pts = Clean(r.Loop);
        if (pts.Count < 3) return;
        if (r.Hatch == Hatch.Nenhuma) { Polyline(view, pts, r.Edge, true); return; }
        try
        {
            var loop = new CurveLoop();
            for (int i = 0; i < pts.Count; i++) loop.Append(Line.CreateBound(P(pts[i]), P(pts[(i + 1) % pts.Count])));
            var fr = FilledRegion.Create(_doc, TypeFor(r.Hatch, r.Angle), view.Id, new List<CurveLoop> { loop });
            try { fr.SetLineStyleId(PenStyle(r.Edge).Id); } catch { }
        }
        catch
        {
            // contorno que o Revit recusa (laço que se cruza): fica só o traço
            Failed++;
            Polyline(view, pts, r.Edge, true);
        }
    }

    void Polyline(View view, IReadOnlyList<Vec2> pts, Pen pen, bool closed)
    {
        var gs = PenStyle(pen);
        int n = closed ? pts.Count : pts.Count - 1;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % pts.Count];
            if (a.DistanceTo(b) < 0.0009) continue;
            try
            {
                var dc = _doc.Create.NewDetailCurve(view, Line.CreateBound(P(a), P(b)));
                dc.LineStyle = gs;
            }
            catch { Failed++; }
        }
    }

    /// <summary>Remove pontos a menos de 0,9 mm (o Revit recusa curvas muito curtas).</summary>
    static List<Vec2> Clean(IReadOnlyList<Vec2> l)
    {
        var o = new List<Vec2>();
        foreach (var p in l)
            if (o.Count == 0 || o[^1].DistanceTo(p) >= 0.0009) o.Add(p);
        while (o.Count > 2 && o[0].DistanceTo(o[^1]) < 0.0009) o.RemoveAt(o.Count - 1);
        return o;
    }

    // ------------------------------------------------------------------ estilos

    GraphicsStyle PenStyle(Pen pen)
    {
        if (_pens.TryGetValue(pen, out var g)) return g;
        var (name, weight) = pen switch
        {
            Pen.Corte => ("Roofix - Corte", 6),
            Pen.Vista => ("Roofix - Vista", 3),
            Pen.Oculta => ("Roofix - Oculta", 2),
            _ => ("Roofix - Fina", 1)
        };
        var lines = _doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        Category sub = null;
        foreach (Category c in lines.SubCategories) if (c.Name == name) { sub = c; break; }
        if (sub == null)
        {
            sub = _doc.Settings.Categories.NewSubcategory(lines, name);
            sub.SetLineWeight(weight, GraphicsStyleType.Projection);
            sub.LineColor = new Color(0, 0, 0);
            if (pen == Pen.Oculta)
                try { sub.SetLinePatternId(DashPattern(), GraphicsStyleType.Projection); } catch { }
        }
        g = sub.GetGraphicsStyle(GraphicsStyleType.Projection);
        _pens[pen] = g;
        return g;
    }

    ElementId DashPattern()
    {
        var e = new FilteredElementCollector(_doc).OfClass(typeof(LinePatternElement)).Cast<LinePatternElement>().FirstOrDefault(x => x.Name == "Roofix - Tracejado");
        if (e != null) return e.Id;
        var lp = new LinePattern("Roofix - Tracejado");
        lp.SetSegments(new List<LinePatternSegment>
        {
            new(LinePatternSegmentType.Dash, 2.0 * MmFt), new(LinePatternSegmentType.Space, 1.2 * MmFt)
        });
        return LinePatternElement.Create(_doc, lp).Id;
    }

    /// <summary>Tipo de região "Roofix - &lt;material&gt;" com o padrão de hachura de desenho correspondente.</summary>
    ElementId TypeFor(Hatch h, double angleDeg)
    {
        // veio da madeira inclinado: um tipo por ângulo (arredondado a 1°)
        var key = h;
        var ang = Math.Round(angleDeg);
        var name = h switch
        {
            Hatch.Alvenaria => "Roofix - Alvenaria", Hatch.Concreto => "Roofix - Concreto", Hatch.MadeiraCorte => "Roofix - Madeira (corte)",
            Hatch.MadeiraVeio => $"Roofix - Madeira (veio {ang:0}°)", Hatch.Forro => "Roofix - Forro (veio)", Hatch.Argamassa => "Roofix - Argamassa",
            Hatch.Reboco => "Roofix - Reboco", Hatch.Telha => "Roofix - Telha", Hatch.Metal => "Roofix - Metal", Hatch.Manta => "Roofix - Manta", _ => "Roofix - Vazio"
        };
        if (h != Hatch.MadeiraVeio && _types.TryGetValue(key, out var id)) return id;
        var existing = new FilteredElementCollector(_doc).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().ToList();
        var t = existing.FirstOrDefault(x => x.Name == name);
        if (t == null)
        {
            t = (FilledRegionType)existing.First().Duplicate(name);
            var (pattern, color) = PatternFor(h, ang);
            t.ForegroundPatternId = pattern;
            t.ForegroundPatternColor = color;
            try { t.BackgroundPatternId = ElementId.InvalidElementId; } catch { }
            try { t.IsMasking = h is not (Hatch.Nenhuma); } catch { }
            try { t.LineWeight = 1; } catch { }
        }
        if (h != Hatch.MadeiraVeio) _types[key] = t.Id;
        return t.Id;
    }

    (ElementId, Color) PatternFor(Hatch h, double ang)
    {
        var black = new Color(0, 0, 0);
        switch (h)
        {
            case Hatch.Telha: return (Solid(), new Color(122, 46, 23));
            case Hatch.Metal: return (Solid(), new Color(34, 34, 34));
            case Hatch.Manta: return (Solid(), new Color(110, 110, 110));
            case Hatch.Alvenaria: return (Pattern("Roofix - Alvenaria 45°", () => new FillPattern("Roofix - Alvenaria 45°", FillPatternTarget.Drafting, FillPatternHostOrientation.ToView, Math.PI / 4, 1.5 * MmFt)), black);
            case Hatch.MadeiraCorte: return (Pattern("Roofix - Madeira corte", () => new FillPattern("Roofix - Madeira corte", FillPatternTarget.Drafting, FillPatternHostOrientation.ToView, Math.PI / 4, 2.0 * MmFt, 2.0 * MmFt)), black);
            case Hatch.MadeiraVeio:
            case Hatch.Forro:
            {
                var a = h == Hatch.Forro ? 0 : ang;
                var nm = $"Roofix - Veio {a:0}°";
                return (Pattern(nm, () => new FillPattern(nm, FillPatternTarget.Drafting, FillPatternHostOrientation.ToView, a * Math.PI / 180, 1.6 * MmFt)), black);
            }
            case Hatch.Argamassa: return (Pattern("Roofix - Argamassa", () => Dots("Roofix - Argamassa", 1.2, 0.15)), black);
            case Hatch.Reboco: return (Pattern("Roofix - Reboco", () => Dots("Roofix - Reboco", 0.8, 0.1)), black);
            case Hatch.Concreto: return (Pattern("Roofix - Concreto", Concrete), black);
            default: return (Solid(), new Color(255, 255, 255));
        }
    }

    ElementId Solid()
    {
        var e = new FilteredElementCollector(_doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
            .FirstOrDefault(x => x.GetFillPattern().IsSolidFill);
        return e?.Id ?? ElementId.InvalidElementId;
    }

    ElementId Pattern(string name, Func<FillPattern> make)
    {
        var e = FillPatternElement.GetFillPatternElementByName(_doc, FillPatternTarget.Drafting, name);
        if (e != null) return e.Id;
        return FillPatternElement.Create(_doc, make()).Id;
    }

    /// <summary>Pontilhado: traços curtíssimos em duas grades defasadas.</summary>
    static FillPattern Dots(string name, double spacingMm, double dotMm)
    {
        var fp = new FillPattern(name, FillPatternTarget.Drafting, FillPatternHostOrientation.ToView);
        var grids = new List<FillGrid>();
        foreach (var (ang, shift) in new[] { (0.0, 0.5), (Math.PI / 3, 0.25) })
        {
            var g = new FillGrid { Angle = ang, Origin = new UV(0, 0), Offset = spacingMm * MmFt * 1.4, Shift = spacingMm * MmFt * shift };
            g.SetSegments(new List<double> { dotMm * MmFt, (spacingMm * 1.4 - dotMm) * MmFt });
            grids.Add(g);
        }
        fp.SetFillGrids(grids);
        return fp;
    }

    /// <summary>Concreto: pontos e pequenos traços em três direções (agregado).</summary>
    static FillPattern Concrete()
    {
        var fp = new FillPattern("Roofix - Concreto", FillPatternTarget.Drafting, FillPatternHostOrientation.ToView);
        var grids = new List<FillGrid>();
        foreach (var (ang, off, dash) in new[] { (0.0, 3.0, 0.2), (Math.PI / 3, 3.4, 0.6), (2 * Math.PI / 3, 3.8, 0.5) })
        {
            var g = new FillGrid { Angle = ang, Origin = new UV(0.7 * MmFt * ang, 0), Offset = off * MmFt, Shift = off * 0.37 * MmFt };
            g.SetSegments(new List<double> { dash * MmFt, (off * 1.3 - dash) * MmFt });
            grids.Add(g);
        }
        fp.SetFillGrids(grids);
        return fp;
    }

    // ------------------------------------------------------------------ notas, textos e cotas

    void Annotations(View view, DetailDrawing d)
    {
        var tt = _doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
        foreach (var (at, text) in d.Labels)
            try { TextNote.Create(_doc, view.Id, P(at), text, tt); } catch { Failed++; }
        foreach (var n in d.Notes)
        {
            try
            {
                bool left = n.Text.X < n.Anchor.X;
                var opts = new TextNoteOptions(tt) { HorizontalAlignment = left ? HorizontalTextAlignment.Right : HorizontalTextAlignment.Left, VerticalAlignment = VerticalTextAlignment.Middle };
                var tn = TextNote.Create(_doc, view.Id, P(n.Text), n.Content, opts);
                var ld = tn.AddLeader(left ? TextNoteLeaderTypes.TNLT_STRAIGHT_R : TextNoteLeaderTypes.TNLT_STRAIGHT_L);
                ld.End = P(n.Anchor);
            }
            catch { Failed++; }
        }
        foreach (var dm in d.Dims)
        {
            try
            {
                var nrm = new Vec2(-dm.Dir.Y, dm.Dir.X);
                var b = dm.A + dm.Dir * (dm.B - dm.A).Dot(dm.Dir);
                var refs = new ReferenceArray();
                foreach (var q in new[] { dm.A, dm.B })
                {
                    // referência: traço fino perpendicular à cota (linha de chamada)
                    var a0 = q; var a1 = q + nrm * dm.Offset;
                    if (a0.DistanceTo(a1) < 0.002) a1 = q + nrm * 0.01;
                    var dc = _doc.Create.NewDetailCurve(view, Line.CreateBound(P(a0), P(a1)));
                    dc.LineStyle = PenStyle(Pen.Fina);
                    refs.Append(dc.GeometryCurve.Reference);
                }
                var line = Line.CreateBound(P(dm.A + nrm * dm.Offset), P(b + nrm * dm.Offset));
                _doc.Create.NewDimension(view, line, refs);
            }
            catch { Failed++; }
        }
    }
}
