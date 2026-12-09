using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Roofix.Core.Generation;
using Roofix.Core.Geometry;
using Roofix.Core.Model;

namespace Roofix.Revit.UI;

/// <summary>Prévia 3D leve (WPF): peças com o perfil real (telhas, calhas, cumeeiras) ou simplificadas, águas translúcidas, órbita/zoom/pan com o mouse.</summary>
public sealed class Preview3D : Border
{
    readonly Viewport3D _vp = new();
    readonly PerspectiveCamera _cam = new() { FieldOfView = 45, UpDirection = new Vector3D(0, 0, 1), NearPlaneDistance = 0.05, FarPlaneDistance = 5000 };
    readonly ModelVisual3D _content = new();
    readonly TextBlock _hint = new() { Text = "Arrastar: girar · Roda: zoom · Botão direito: mover · Duplo clique: enquadrar", Foreground = Theme.Muted, FontSize = 11, Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
    readonly TextBlock _empty = new() { Text = "Sem prévia", Foreground = Theme.Muted, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    Point3D _target = new(0, 0, 0);
    double _dist = 30, _yaw = -55, _pitch = 30;
    Point _last; bool _rot, _pan;
    Rect3D _bounds = Rect3D.Empty;
    public bool ColorByUtilization { get; set; }

    public Preview3D()
    {
        Background = new LinearGradientBrush(Color.FromRgb(0xF4, 0xF6, 0xF8), Color.FromRgb(0xDD, 0xE3, 0xEA), 90);
        BorderBrush = Theme.Border; BorderThickness = new Thickness(1);
        _vp.Camera = _cam;
        _vp.Children.Add(new ModelVisual3D { Content = new Model3DGroup { Children = { new AmbientLight(Color.FromRgb(90, 90, 90)), new DirectionalLight(Color.FromRgb(200, 200, 200), new Vector3D(-0.4, -0.6, -1)), new DirectionalLight(Color.FromRgb(90, 90, 100), new Vector3D(0.5, 0.7, -0.3)) } } });
        _vp.Children.Add(_content);
        var g = new Grid();
        g.Children.Add(_vp); g.Children.Add(_hint); g.Children.Add(_empty);
        Child = g;
        ClipToBounds = true;
        MouseDown += (_, e) =>
        {
            if (e.ClickCount == 2) { Fit(); return; }
            _last = e.GetPosition(this); _rot = e.LeftButton == MouseButtonState.Pressed; _pan = e.RightButton == MouseButtonState.Pressed || e.MiddleButton == MouseButtonState.Pressed;
            CaptureMouse();
        };
        MouseUp += (_, _) => { _rot = _pan = false; ReleaseMouseCapture(); };
        MouseMove += (_, e) =>
        {
            if (!_rot && !_pan) return;
            var p = e.GetPosition(this); var d = p - _last; _last = p;
            if (_rot) { _yaw -= d.X * 0.4; _pitch = Math.Clamp(_pitch + d.Y * 0.4, -85, 89); }
            else
            {
                var (right, up) = Basis();
                var k = _dist * 0.0018;
                _target += right * (-d.X * k) + up * (d.Y * k);
            }
            UpdateCamera();
        };
        MouseWheel += (_, e) => { _dist = Math.Clamp(_dist * (e.Delta > 0 ? 0.88 : 1.14), 0.5, 3000); UpdateCamera(); };
    }

    (Vector3D Right, Vector3D Up) Basis()
    {
        var dir = Dir();
        var right = Vector3D.CrossProduct(dir, new Vector3D(0, 0, 1)); right.Normalize();
        var up = Vector3D.CrossProduct(right, dir); up.Normalize();
        return (right, up);
    }

    Vector3D Dir()
    {
        double y = _yaw * Math.PI / 180, p = _pitch * Math.PI / 180;
        var v = new Vector3D(-Math.Cos(p) * Math.Cos(y), -Math.Cos(p) * Math.Sin(y), -Math.Sin(p));
        v.Normalize();
        return v;
    }

    void UpdateCamera()
    {
        var d = Dir();
        _cam.Position = _target - d * _dist;
        _cam.LookDirection = d * _dist;
    }

    public void Fit()
    {
        if (_bounds.IsEmpty) return;
        _target = new Point3D(_bounds.X + _bounds.SizeX / 2, _bounds.Y + _bounds.SizeY / 2, _bounds.Z + _bounds.SizeZ / 2);
        var r = Math.Max(1, Math.Sqrt(_bounds.SizeX * _bounds.SizeX + _bounds.SizeY * _bounds.SizeY + _bounds.SizeZ * _bounds.SizeZ) / 2);
        _dist = r / Math.Tan(_cam.FieldOfView * Math.PI / 360) * 1.1;
        UpdateCamera();
    }

    sealed class MeshBuilder
    {
        public readonly Point3DCollection P = new();
        public readonly Int32Collection I = new();
        public void Tri(Vec3 a, Vec3 b, Vec3 c) { int i = P.Count; P.Add(Pt(a)); P.Add(Pt(b)); P.Add(Pt(c)); I.Add(i); I.Add(i + 1); I.Add(i + 2); }
        public void Quad(Vec3 a, Vec3 b, Vec3 c, Vec3 d) { Tri(a, b, c); Tri(a, c, d); }
        static Point3D Pt(Vec3 v) => new(v.X, v.Y, v.Z);
        public void Box(Vec3 o, Vec3 x, Vec3 y, Vec3 z)
        {
            Vec3 p(int i, int j, int k) => o + x * i + y * j + z * k;
            Quad(p(0, 0, 0), p(0, 1, 0), p(1, 1, 0), p(1, 0, 0)); Quad(p(0, 0, 1), p(1, 0, 1), p(1, 1, 1), p(0, 1, 1));
            Quad(p(0, 0, 0), p(1, 0, 0), p(1, 0, 1), p(0, 0, 1)); Quad(p(0, 1, 0), p(0, 1, 1), p(1, 1, 1), p(1, 1, 0));
            Quad(p(0, 0, 0), p(0, 0, 1), p(0, 1, 1), p(0, 1, 0)); Quad(p(1, 0, 0), p(1, 1, 0), p(1, 1, 1), p(1, 0, 1));
        }
        public void Polygon(IReadOnlyList<Vec3> poly)
        {
            if (poly.Count < 3) return;
            var n = Core.Analysis.RoofAnalyzer.NewellNormal(poly).Normalize();
            if (n.IsZero()) return;
            var f = PlaneFrame.FromNormal(poly[0], n);
            var loc = poly.Select(v => f.ToLocal(v)).ToList();
            foreach (var (a, b, c) in EarClip(loc)) { Tri(poly[a], poly[b], poly[c]); Tri(poly[a], poly[c], poly[b]); }
        }
        public GeometryModel3D Model(Color c, bool translucent)
        {
            var mesh = new MeshGeometry3D { Positions = P, TriangleIndices = I };
            mesh.Freeze();
            var br = new SolidColorBrush(translucent ? Color.FromArgb(70, c.R, c.G, c.B) : c); br.Freeze();
            var mat = new DiffuseMaterial(br); mat.Freeze();
            return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        }
    }

    /// <summary>Triangulação por remoção de orelhas (polígonos simples, côncavos inclusive).</summary>
    public static List<(int, int, int)> EarClip(List<Vec2> pts)
    {
        var res = new List<(int, int, int)>();
        var idx = Enumerable.Range(0, pts.Count).ToList();
        if (Poly2.SignedArea(pts) < 0) idx.Reverse();
        int guard = 0;
        while (idx.Count > 3 && guard++ < 10000)
        {
            bool cut = false;
            for (int i = 0; i < idx.Count; i++)
            {
                int ia = idx[(i - 1 + idx.Count) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                var a = pts[ia]; var b = pts[ib]; var c = pts[ic];
                if ((b - a).Cross(c - b) <= 1e-12) continue;
                bool inside = false;
                foreach (var j in idx)
                {
                    if (j == ia || j == ib || j == ic) continue;
                    var p = pts[j];
                    if ((b - a).Cross(p - a) > 0 && (c - b).Cross(p - b) > 0 && (a - c).Cross(p - c) > 0) { inside = true; break; }
                }
                if (inside) continue;
                res.Add((ia, ib, ic)); idx.RemoveAt(i); cut = true; break;
            }
            if (!cut) break;
        }
        if (idx.Count == 3) res.Add((idx[0], idx[1], idx[2]));
        return res;
    }

    static Color ColorOf(GenElement e, bool util)
    {
        if (util && !double.IsNaN(e.Utilization))
            return e.Utilization > 1 ? Color.FromRgb(210, 40, 40) : e.Utilization > 0.85 ? Color.FromRgb(240, 160, 20) : Color.FromRgb(60, 160, 70);
        if (Infrastructure.Materials.Hex(e.Color) is { } hx) return Color.FromRgb(hx.R, hx.G, hx.B);
        var m = e.MaterialName ?? "";
        if (m.Contains("Madeira")) return Color.FromRgb(176, 122, 70);
        if (m.Contains("laminado")) return Color.FromRgb(95, 105, 120);
        if (m.Contains("galvanizado") || m.Contains("Alumínio")) return Color.FromRgb(160, 168, 178);
        if (m.Contains("Vidro")) return Color.FromRgb(120, 180, 220);
        if (m.Contains("Telha") || m.Contains("Alvenaria")) return Color.FromRgb(178, 74, 46);
        if (m.Contains("Cobre")) return Color.FromRgb(184, 115, 51);
        if (m.Contains("PVC") || m.Contains("Forro")) return Color.FromRgb(225, 225, 220);
        if (m.Contains("Vegeta")) return Color.FromRgb(80, 150, 60);
        if (m.Contains("Impermeab")) return Color.FromRgb(50, 50, 55);
        return Color.FromRgb(150, 150, 150);
    }

    /// <summary>Mostra o telhado (translúcido) e os elementos gerados.</summary>
    public void Show(RoofModel roof, IEnumerable<GenElement> elements, IEnumerable<(Vec3 A, Vec3 B)> lines = null, Func<string, (double W, double H)> profileSize = null)
    {
        var group = new Model3DGroup();
        var bounds = Rect3D.Empty;
        void Grow(Vec3 v) => bounds.Union(new Point3D(v.X, v.Y, v.Z));
        if (roof != null)
        {
            var mb = new MeshBuilder();
            foreach (var p in roof.Planes) { mb.Polygon(p.Outer); foreach (var v in p.Outer) Grow(v); }
            if (mb.P.Count > 0) group.Children.Add(mb.Model(Color.FromRgb(120, 140, 170), true));
        }
        var byColor = new Dictionary<Color, MeshBuilder>();
        int count = 0;
        MeshBuilder Mesh(Color c) { if (!byColor.TryGetValue(c, out var mb)) byColor[c] = mb = new MeshBuilder(); return mb; }
        void Draw(GenElement e, Color c)
        {
            var mb = Mesh(c);
            switch (e.Kind)
            {
                case ShapeKind.Composite:
                    foreach (var part in e.Parts ?? new List<GenElement>())
                        Draw(part, part.Color != null || part.MaterialName != e.MaterialName ? ColorOf(part, false) : c);
                    break;
                case ShapeKind.Member:
                {
                    var ax = e.End - e.Start; if (ax.Length < 1e-6) break;
                    var up = Gen.UpFor(ax, e.Up.IsZero() ? Vec3.UnitZ : e.Up);
                    var side = Gen.SideFor(ax, up);
                    if (e.CustomProfile != null && e.CustomProfile.Count > 0 && e.CustomProfile[0].Count >= 3)
                    {
                        // perfil real extrudado (telhas, calhas, cumeeiras): só as faces laterais, leve
                        var loop = e.CustomProfile[0];
                        for (int i = 0; i < loop.Count; i++)
                        {
                            var a = e.Start + side * loop[i].X + up * loop[i].Y;
                            var b = e.Start + side * loop[(i + 1) % loop.Count].X + up * loop[(i + 1) % loop.Count].Y;
                            mb.Quad(a, b, b + ax, a + ax);
                        }
                    }
                    else
                    {
                        var (w, h) = profileSize?.Invoke(e.Profile) ?? (0.05, 0.05);
                        mb.Box(e.Start - side * (w / 2) - up * (h / 2), ax, side * w, up * h);
                    }
                    Grow(e.Start); Grow(e.End);
                    break;
                }
                case ShapeKind.Box:
                {
                    var x = e.AxisX.Normalize(); var y = e.AxisY.Normalize(); var z = x.Cross(y).Normalize();
                    var o = e.Center - x * (e.SizeX / 2) - y * (e.SizeY / 2) - z * (e.SizeZ / 2);
                    mb.Box(o, x * e.SizeX, y * e.SizeY, z * e.SizeZ);
                    Grow(e.Center);
                    break;
                }
                case ShapeKind.Cylinder:
                {
                    var ax = e.End - e.Start; if (ax.Length < 1e-6) break;
                    var u = ax.Normalize().AnyPerpendicular(); var v = ax.Normalize().Cross(u);
                    var r = Math.Max(e.Radius, 0.004);
                    const int n = 10;
                    for (int i = 0; i < n; i++)
                    {
                        double a0 = 2 * Math.PI * i / n, a1 = 2 * Math.PI * (i + 1) / n;
                        var p0 = e.Start + (u * Math.Cos(a0) + v * Math.Sin(a0)) * r; var p1 = e.Start + (u * Math.Cos(a1) + v * Math.Sin(a1)) * r;
                        mb.Quad(p0, p1, p1 + ax, p0 + ax);
                    }
                    Grow(e.Start); Grow(e.End);
                    break;
                }
                case ShapeKind.Slab:
                {
                    if (e.Polygon == null || e.Polygon.Count < 3) break;
                    var top = e.Polygon.Select(p => p + e.Normal * e.Thickness).ToList();
                    mb.Polygon(e.Polygon); mb.Polygon(top);
                    for (int i = 0; i < e.Polygon.Count; i++)
                    {
                        var a = e.Polygon[i]; var b = e.Polygon[(i + 1) % e.Polygon.Count];
                        mb.Quad(a, b, top[(i + 1) % top.Count], top[i]);
                    }
                    foreach (var p in e.Polygon) Grow(p);
                    break;
                }
            }
        }
        foreach (var e in elements ?? Enumerable.Empty<GenElement>())
        {
            if (++count > 12000) break;
            try { Draw(e, ColorOf(e, ColorByUtilization)); }
            catch { /* prévia é tolerante */ }
        }
        foreach (var kv in byColor) if (kv.Value.P.Count > 0) group.Children.Add(kv.Value.Model(kv.Key, kv.Key.R == 120 && kv.Key.G == 180));
        if (lines != null)
        {
            var mb = new MeshBuilder();
            foreach (var (a, b) in lines)
            {
                var ax = b - a; if (ax.Length < 1e-6) continue;
                var side = Gen.SideFor(ax, Vec3.UnitZ); var up = Gen.UpFor(ax, Vec3.UnitZ);
                mb.Box(a - side * 0.04 - up * 0.04, ax, side * 0.08, up * 0.08);
                Grow(a); Grow(b);
            }
            if (mb.P.Count > 0) group.Children.Add(mb.Model(Color.FromRgb(200, 60, 30), false));
        }
        group.Freeze();
        _content.Content = group;
        bool first = _bounds.IsEmpty;
        _bounds = bounds;
        _empty.Visibility = bounds.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (first) Fit(); else UpdateCamera();
    }
}
