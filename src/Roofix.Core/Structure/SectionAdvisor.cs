using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Model;
using Roofix.Core.Settings;

namespace Roofix.Core.Structure;

/// <summary>
/// Indica a seção ideal de cada peça: para cada tipo de peça verificada (ripa, caibro, terça, cumeeira, banzos, barras internas),
/// procura no catálogo a menor seção comercial do mesmo sistema que atende às verificações com a utilização alvo.
/// As peças são dimensionadas de cima para baixo (ripa → caibro → terça → tesoura), pois o peso de uma entra na carga da outra.
/// </summary>
public static class SectionAdvisor
{
    public sealed class Choice
    {
        public string Piece { get; set; }
        public string Field { get; set; }
        public string Current { get; set; }
        public double CurrentUtil { get; set; } = double.NaN;
        public string Ideal { get; set; }
        public double IdealUtil { get; set; } = double.NaN;
    }

    /// <param name="TrussPlane">Barras de tesoura de madeira: mesma espessura do banzo superior (ligação por chapas nas duas faces).</param>
    sealed record Slot(string Piece, string Field, string[] Roles, Func<FramingSettings, string> Get, Action<FramingSettings, string> Set, Func<FramingSettings, bool> Active, string[] WoodPrefixes, bool TrussPlane = false);

    static readonly Slot[] Slots =
    {
        new("Ripa", "BattenProfile", new[] { Role.Ripa }, f => f.BattenProfile, (f, v) => f.BattenProfile = v, f => f.BattensEnabled, new[] { "Ripa", "Ripão" }),
        new("Caibro", "RafterProfile", new[] { Role.Caibro }, f => f.RafterProfile, (f, v) => f.RafterProfile = v, f => f.RaftersEnabled, new[] { "Caibro" }),
        new("Terça", "PurlinProfile", new[] { Role.Terca }, f => f.PurlinProfile, (f, v) => f.PurlinProfile = v, f => f.PurlinsEnabled, new[] { "Viga" }),
        new("Cumeeira (terça)", "RidgeProfile", new[] { Role.Cumeeira }, f => f.RidgeProfile, (f, v) => f.RidgeProfile = v, f => f.PurlinsEnabled, new[] { "Viga" }),
        new("Banzo superior", "TopChordProfile", new[] { Role.BanzoSuperior }, f => f.TopChordProfile, (f, v) => f.TopChordProfile = v, f => f.UseTrusses, new[] { "Viga" }, true),
        new("Banzo inferior", "BottomChordProfile", new[] { Role.BanzoInferior }, f => f.BottomChordProfile, (f, v) => f.BottomChordProfile = v, f => f.UseTrusses, new[] { "Viga" }, true),
        new("Montantes e diagonais", "WebProfile", new[] { Role.Montante, Role.Diagonal }, f => f.WebProfile, (f, v) => f.WebProfile = v, f => f.UseTrusses, new[] { "Viga", "Pontalete", "Caibro" }, true),
    };

    static double MaxUtil(GenResult r, string[] roles)
    {
        var u = r.Elements.Where(e => roles.Contains(e.Role) && !double.IsNaN(e.Utilization)).Select(e => e.Utilization).ToList();
        return u.Count == 0 ? double.NaN : u.Max();
    }

    /// <summary>Candidatos: mesmo material (e mesma forma, no aço) ordenados da menor para a maior seção.</summary>
    static List<Profile> Candidates(Catalog.Catalog cat, Profile cur, string[] woodPrefixes, double planeWidth)
    {
        IEnumerable<Profile> l = cat.Profiles.Where(p => p.Material == cur.Material);
        if (cur.IsWood)
        {
            l = l.Where(p => woodPrefixes.Any(w => p.Name.StartsWith(w, StringComparison.OrdinalIgnoreCase)) || p.Name == cur.Name);
            if (planeWidth > 0) l = l.Where(p => Math.Abs(p.B - planeWidth) < 1e-4 || p.Name == cur.Name && Math.Abs(cur.B - planeWidth) < 1e-4);
        }
        else l = l.Where(p => p.Shape == cur.Shape);
        // mesma área: a de maior módulo resistente primeiro
        return l.OrderBy(p => Math.Round(p.Section.Area, 6)).ThenByDescending(p => p.Section.Wx).ToList();
    }

    /// <summary>Calcula as seções ideais (sem alterar <paramref name="s"/>).</summary>
    public static List<Choice> Ideal(RoofModel m, FramingSettings s, Catalog.Catalog cat, Func<RoofModel, FramingSettings, Catalog.Catalog, GenResult> gen, out GenResult baseResult)
    {
        var choices = new List<Choice>();
        var work = (FramingSettings)s.Clone();
        work.Sections = SectionMode.Manual;
        baseResult = gen(m, work, cat);
        var target = Math.Clamp(s.TargetUtilization, 0.5, 1.0);
        GenResult last = baseResult;
        foreach (var slot in Slots)
        {
            if (!slot.Active(s)) continue;
            var curName = slot.Get(work);
            var cur = cat.Profile(curName);
            var curUtil = MaxUtil(last, slot.Roles);
            if (cur == null || double.IsNaN(curUtil)) continue;
            var width = slot.TrussPlane && cur.IsWood ? (cat.Profile(work.TopChordProfile)?.B ?? 0) : 0;
            var cands = Candidates(cat, cur, slot.WoodPrefixes, width);
            if (cands.Count == 0) continue;

            // busca: menor seção que atende (as utilizações crescem quando a seção diminui)
            string best = null; double bestU = double.NaN; GenResult bestR = null;
            var cache = new Dictionary<string, (double U, GenResult R)>();
            (double U, GenResult R) Eval(Profile p)
            {
                if (cache.TryGetValue(p.Name, out var v)) return v;
                if (p.Name == curName) return cache[p.Name] = (curUtil, last);
                var t = (FramingSettings)work.Clone();
                slot.Set(t, p.Name);
                var r = gen(m, t, cat);
                var u = r.HasErrors && !r.Issues.Any(i => i.Code == "VERIFICACAO") ? double.PositiveInfinity : MaxUtil(r, slot.Roles);
                return cache[p.Name] = (double.IsNaN(u) ? double.PositiveInfinity : u, r);
            }
            // busca binária na lista ordenada e confirmação linear do vizinho menor
            int lo = 0, hi = cands.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (Eval(cands[mid]).U <= target) { found = mid; hi = mid - 1; }
                else lo = mid + 1;
            }
            if (found > 0)
                for (int k = found - 1; k >= Math.Max(0, found - 2); k--)
                    if (Eval(cands[k]).U <= target) found = k;
            if (found < 0)
            {
                // nenhum atende à utilização alvo: o que atende a 100% ou o maior
                found = Enumerable.Range(0, cands.Count).FirstOrDefault(k => Eval(cands[k]).U <= 1.0, cands.Count - 1);
            }
            var ev = Eval(cands[found]);
            best = cands[found].Name; bestU = ev.U; bestR = ev.R;
            choices.Add(new Choice { Piece = slot.Piece, Field = slot.Field, Current = curName, CurrentUtil = curUtil, Ideal = best, IdealUtil = bestU });
            // a próxima peça é dimensionada já com esta seção
            slot.Set(work, best);
            last = bestR;
        }
        return choices;
    }

    /// <summary>Gera a estrutura indicando (ou aplicando) as seções ideais.</summary>
    public static GenResult Run(RoofModel m, FramingSettings s, Catalog.Catalog cat, Func<RoofModel, FramingSettings, Catalog.Catalog, GenResult> gen)
    {
        List<Choice> choices;
        GenResult baseR;
        try { choices = Ideal(m, s, cat, gen, out baseR); }
        catch { var w = (FramingSettings)s.Clone(); w.Sections = SectionMode.Manual; return gen(m, w, cat); }

        GenResult r;
        if (s.Sections == SectionMode.Aplicar)
        {
            var t = (FramingSettings)s.Clone();
            t.Sections = SectionMode.Manual;
            foreach (var c in choices) Slots.First(x => x.Field == c.Field).Set(t, c.Ideal);
            r = gen(m, t, cat);
            foreach (var c in choices.Where(c => c.Ideal != c.Current))
                r.Issues.Add(Issue.Info("SECAO_APLICADA", $"{c.Piece}: aplicada a seção ideal {c.Ideal} (utilização {Pct(c.IdealUtil)}) no lugar de {c.Current}."));
        }
        else
        {
            r = baseR;
            foreach (var c in choices.Where(c => c.Ideal != c.Current))
            {
                var heavier = c.CurrentUtil > Math.Clamp(s.TargetUtilization, 0.5, 1.0);
                var msg = heavier
                    ? $"{c.Piece}: {c.Current} {(c.CurrentUtil > 1 ? "não atende" : "está acima da utilização alvo")} ({Pct(c.CurrentUtil)}). Seção ideal: {c.Ideal} ({Pct(c.IdealUtil)})."
                    : $"{c.Piece}: {c.Current} está folgada (utilização {Pct(c.CurrentUtil)}). Seção ideal: {c.Ideal} ({Pct(c.IdealUtil)}).";
                r.Issues.Add(heavier ? Issue.Warn("SECAO_IDEAL", msg, $"Aplicar {c.Ideal}.", $"set:Framing.{c.Field}={c.Ideal}")
                                     : Issue.Info("SECAO_IDEAL", msg, $"Aplicar {c.Ideal}.", $"set:Framing.{c.Field}={c.Ideal}"));
            }
        }
        foreach (var c in choices)
            r.Summary[$"Seção ideal · {c.Piece}"] = c.Ideal == c.Current ? $"{c.Ideal} ({Pct(c.IdealUtil)}) ✓" : $"{c.Ideal} ({Pct(c.IdealUtil)}) — atual {c.Current} ({Pct(c.CurrentUtil)})";
        return r;
    }

    static string Pct(double u) => double.IsNaN(u) || double.IsInfinity(u) ? "—" : $"{u * 100:0}%";
}
