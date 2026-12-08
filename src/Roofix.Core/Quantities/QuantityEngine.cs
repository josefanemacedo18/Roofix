using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Settings;

namespace Roofix.Core.Quantities;

public sealed class TakeoffLine
{
    public string Category { get; set; }
    public string Item { get; set; }
    public string Unit { get; set; }
    public double Qty { get; set; }
    public double MassKg { get; set; }
    public double UnitPrice { get; set; }
    public double MaterialCost { get; set; }
    public double LaborHours { get; set; }
    public double LaborCost { get; set; }
    public double Total => MaterialCost + LaborCost;
    public int Stage { get; set; }
    public bool HasPrice { get; set; }
}

public sealed class CutBar
{
    public double StockLength { get; set; }
    public List<double> Pieces { get; } = new();
    public double Used(double kerf) => Pieces.Sum() + kerf * Math.Max(0, Pieces.Count - 1);
    public double Waste(double kerf) => StockLength - Used(kerf);
}

public sealed class CutPlan
{
    public string Profile { get; set; }
    public MaterialKind Material { get; set; }
    public List<CutBar> Bars { get; } = new();
    public int Splices { get; set; }
    public double NetLength { get; set; }
    public double StockTotal => Bars.Sum(b => b.StockLength);
    public double WastePct => StockTotal <= 0 ? 0 : (StockTotal - NetLength) / StockTotal * 100;
}

public sealed class PieceRow
{
    public string Mark { get; set; }
    public string Role { get; set; }
    public string Profile { get; set; }
    public string Name { get; set; }
    public double LengthM { get; set; }
    public int Count { get; set; }
    public double UnitMassKg { get; set; }
    public double TotalMassKg => UnitMassKg * Count;
    public string Lifting { get; set; }
    public int Stage { get; set; }
    public string Category { get; set; }
}

public sealed class StageRow
{
    public int Stage { get; set; }
    public string Name { get; set; }
    public double Hours { get; set; }
    public double Days { get; set; }
    public double StartDay { get; set; }
}

public sealed class Takeoff
{
    public List<TakeoffLine> Lines { get; } = new();
    public List<CutPlan> Cuts { get; } = new();
    public List<PieceRow> Pieces { get; } = new();
    public List<StageRow> Stages { get; } = new();
    public double MaterialCost => Lines.Sum(l => l.MaterialCost);
    public double LaborCost => Lines.Sum(l => l.LaborCost);
    public double DirectCost => MaterialCost + LaborCost;
    public double BdiPct { get; set; }
    public double TotalCost => DirectCost * (1 + BdiPct / 100);
    public double LaborHours => Lines.Sum(l => l.LaborHours);
    public double Days => Stages.Count == 0 ? 0 : Stages.Max(s => s.StartDay + s.Days);
    public double RoofArea { get; set; }
    public double SteelKg { get; set; }
    public double WoodM3 { get; set; }
    public List<string> MissingPrices { get; } = new();
    public Dictionary<string, string> Summary { get; } = new();
}

public static class QuantityEngine
{
    public static string StageName(int s) => s switch
    {
        1 => "1 · Apoios e frechais",
        2 => "2 · Tesouras",
        3 => "3 · Terças, cumeeiras e espigões",
        4 => "4 · Contraventamento",
        5 => "5 · Caibros, ripas e deck",
        6 => "6 · Telhamento, camadas e aberturas",
        7 => "7 · Calhas, condutores e rufos",
        8 => "8 · Forros e acabamentos",
        9 => "9 · Segurança, equipamentos e SPDA",
        _ => $"{s} · Outros"
    };

    public static Takeoff Build(IEnumerable<GenElement> elements, IEnumerable<QuantityItem> items, Catalog.Catalog cat, GeneralSettings g, double roofArea)
    {
        g ??= new GeneralSettings();
        var t = new Takeoff { RoofArea = roofArea, BdiPct = g.BdiPct };
        var els = (elements ?? Enumerable.Empty<GenElement>()).Where(e => e != null).ToList();

        // ---------- estrutura (peças com perfil de catálogo) ----------
        var members = els.Where(e => e.Kind == ShapeKind.Member && e.Category == Cat.Estrutura && !string.IsNullOrEmpty(e.Profile)).ToList();
        foreach (var grp in members.GroupBy(e => e.Profile))
        {
            var prof = cat.Profile(grp.Key);
            var len = grp.Sum(e => e.LengthM);
            var mass = grp.Sum(e => e.MassKg);
            var vol = grp.Sum(e => e.VolumeM3);
            var line = new TakeoffLine { Category = "Estrutura", Item = grp.Key, Unit = "m", Qty = len, MassKg = mass, Stage = grp.Min(e => e.Stage) };
            if (prof != null)
            {
                var key = prof.IsWood ? "m3:Madeira" : $"kg:{prof.Material}";
                var unitP = cat.PriceOf(grp.Key);
                if (unitP > 0) { line.MaterialCost = unitP * len; line.HasPrice = true; }
                else
                {
                    var p = cat.PriceOf(key);
                    line.MaterialCost = prof.IsWood ? p * vol : p * mass;
                    line.HasPrice = p > 0;
                }
                if (prof.IsWood) t.WoodM3 += vol; else if (prof.IsSteel) t.SteelKg += mass;
            }
            line.UnitPrice = len > 0 ? line.MaterialCost / len : 0;
            // mão de obra por função
            foreach (var rg in grp.GroupBy(e => e.Role))
            {
                var lk = Role.LaborKey(rg.Key);
                var lr = lk == null ? null : cat.LaborOf(lk);
                if (lr != null) line.LaborHours += lr.HoursPerUnit * rg.Sum(e => e.LengthM);
            }
            line.LaborCost = line.LaborHours * g.LaborCostPerHour;
            if (!line.HasPrice) t.MissingPrices.Add(grp.Key);
            t.Lines.Add(line);
        }
        // ---------- itens (agregados) ----------
        var allItems = (items ?? Enumerable.Empty<QuantityItem>()).Concat(els.SelectMany(e => e.Items ?? new())).Where(i => i != null && i.Qty > 0).ToList();
        foreach (var grp in allItems.GroupBy(i => (i.Category, i.Item, i.Unit)))
        {
            var qty = grp.Sum(i => i.Qty);
            var first = grp.First();
            var pk = first.PriceKey ?? first.Item;
            var price = cat.PriceOf(pk);
            if (price <= 0 && pk != first.Item) price = cat.PriceOf(first.Item);
            var lk = grp.Select(i => i.LaborKey).FirstOrDefault(k => !string.IsNullOrEmpty(k));
            var lr = lk == null ? cat.LaborOf(first.Item) : cat.LaborOf(lk);
            var line = new TakeoffLine
            {
                Category = grp.Key.Category, Item = grp.Key.Item, Unit = grp.Key.Unit, Qty = qty,
                UnitPrice = price, MaterialCost = price * qty, HasPrice = price > 0,
                LaborHours = lr != null && string.Equals(lr.Unit, grp.Key.Unit, StringComparison.OrdinalIgnoreCase) ? lr.HoursPerUnit * qty : 0,
                Stage = lr?.Stage ?? StageOfCategory(grp.Key.Category)
            };
            line.LaborCost = line.LaborHours * g.LaborCostPerHour;
            // PriceKey vazio = item só de mão de obra (montagem)
            if (pk == "") line.HasPrice = true;
            if (!line.HasPrice) t.MissingPrices.Add(grp.Key.Item);
            t.Lines.Add(line);
        }
        t.Lines.Sort((a, b) => a.Stage != b.Stage ? a.Stage.CompareTo(b.Stage) : string.CompareOrdinal(a.Category + a.Item, b.Category + b.Item));

        // ---------- plano de corte ----------
        foreach (var grp in members.GroupBy(e => e.Profile))
        {
            var prof = cat.Profile(grp.Key);
            if (prof == null) continue;
            var stock = cat.StockFor(prof.Material);
            var plan = Optimize(grp.Key, prof.Material, grp.Select(e => e.LengthM).ToList(), stock, g.Kerf);
            t.Cuts.Add(plan);
        }

        // ---------- romaneio por marca ----------
        foreach (var grp in els.Where(e => !string.IsNullOrEmpty(e.Mark)).GroupBy(e => (e.Mark, e.Role)))
        {
            var e0 = grp.First();
            var um = grp.Average(e => e.MassKg);
            t.Pieces.Add(new PieceRow
            {
                Mark = grp.Key.Mark, Role = grp.Key.Role, Profile = e0.Profile ?? "", Name = e0.Name, LengthM = e0.LengthM, Count = grp.Count(),
                UnitMassKg = um, Stage = e0.Stage, Category = e0.Category,
                Lifting = um <= g.ManualLiftKg ? "Manual" : um <= g.HoistLiftKg ? "Talha/guincho" : "Guindaste/munck"
            });
        }
        // tesouras como conjunto (içamento da peça montada)
        foreach (var tg in members.Where(e => e.Group >= 0 && e.Data.ContainsKey("Tesoura")).GroupBy(e => e.Data["Tesoura"].Split(' ')[0]))
        {
            var perTruss = tg.GroupBy(e => e.Group).Select(x => x.Sum(e => e.MassKg)).ToList();
            var um = perTruss.Average();
            t.Pieces.Add(new PieceRow
            {
                Mark = tg.Key, Role = "Tesoura montada", Name = "Tesoura (conjunto)", Count = perTruss.Count, UnitMassKg = um, Stage = 2, Category = Cat.Estrutura,
                LengthM = tg.GroupBy(e => e.Group).First().Where(e => e.Role == Role.BanzoInferior).Sum(e => e.LengthM),
                Lifting = um <= g.ManualLiftKg ? "Manual" : um <= g.HoistLiftKg ? "Talha/guincho" : "Guindaste/munck"
            });
        }
        t.Pieces.Sort((a, b) => a.Stage != b.Stage ? a.Stage.CompareTo(b.Stage) : string.CompareOrdinal(a.Mark, b.Mark));

        // ---------- etapas e prazo ----------
        double day = 0;
        var crew = Math.Max(1, g.TeamSize) * Math.Max(1, g.HoursPerDay);
        foreach (var sg in t.Lines.Where(l => l.LaborHours > 0).GroupBy(l => l.Stage).OrderBy(x => x.Key))
        {
            var h = sg.Sum(l => l.LaborHours);
            var d = Math.Ceiling(h / crew * 2) / 2; // meio dia
            t.Stages.Add(new StageRow { Stage = sg.Key, Name = StageName(sg.Key), Hours = h, Days = d, StartDay = day });
            day += d;
        }

        t.Summary["Área de cobertura"] = $"{roofArea:0.00} m²";
        if (t.WoodM3 > 0) t.Summary["Madeira"] = $"{t.WoodM3:0.000} m³ ({t.WoodM3 / Math.Max(roofArea, 1e-6) * 1000:0.0} dm³/m²)";
        if (t.SteelKg > 0) t.Summary["Aço"] = $"{t.SteelKg:0} kg ({t.SteelKg / Math.Max(roofArea, 1e-6):0.0} kg/m²)";
        t.Summary["Material"] = Money(t.MaterialCost);
        t.Summary["Mão de obra"] = $"{Money(t.LaborCost)} ({t.LaborHours:0} h)";
        if (t.BdiPct > 0) t.Summary["BDI"] = $"{t.BdiPct:0.#}%";
        t.Summary["Total"] = Money(t.TotalCost);
        if (roofArea > 0) t.Summary["Custo por m²"] = Money(t.TotalCost / roofArea);
        t.Summary["Prazo estimado"] = $"{t.Days:0.#} dias ({g.TeamSize} pessoas)";
        if (t.MissingPrices.Count > 0) t.Summary["Itens sem preço"] = t.MissingPrices.Distinct().Count().ToString();
        return t;
    }

    static int StageOfCategory(string c) => c switch
    {
        "Estrutura" or "Ligações" or "Proteção" => 2,
        "Telhamento" or "Cobertura" or "Camadas" or "Aberturas" or "Ventilação" or "Passagens" or "Cobertura especial" or "Impermeabilização" => 6,
        "Calhas" or "Condutores" or "Rufos" or "Drenagem" or "Platibanda" => 7,
        "Forro" or "Acabamentos" => 8,
        _ => 9
    };

    public static string Money(double v) => "R$ " + v.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));

    /// <summary>
    /// Otimização de corte (First-Fit Decreasing com escolha da menor barra comercial que comporta a sobra).
    /// Peças maiores que a maior barra são divididas (emendas).
    /// </summary>
    public static CutPlan Optimize(string profile, MaterialKind mat, List<double> pieces, List<double> stock, double kerf)
    {
        var plan = new CutPlan { Profile = profile, Material = mat };
        var st = (stock ?? new()).Where(x => x > 0).OrderBy(x => x).ToList();
        if (st.Count == 0) st.Add(6);
        var max = st[^1];
        var list = new List<double>();
        foreach (var p in pieces.Where(p => p > 1e-6))
        {
            plan.NetLength += p;
            if (p <= max) { list.Add(p); continue; }
            int parts = (int)Math.Ceiling(p / max - 1e-9);
            plan.Splices += parts - 1;
            for (int i = 0; i < parts; i++) list.Add(p / parts);
        }
        list.Sort((a, b) => b.CompareTo(a));
        foreach (var p in list)
        {
            CutBar best = null; double bestLeft = double.MaxValue;
            foreach (var b in plan.Bars)
            {
                var left = b.StockLength - b.Used(kerf) - (b.Pieces.Count > 0 ? kerf : 0) - p;
                if (left >= -1e-9 && left < bestLeft) { bestLeft = left; best = b; }
            }
            if (best == null)
            {
                best = new CutBar { StockLength = max };
                plan.Bars.Add(best);
            }
            best.Pieces.Add(p);
        }
        // reduz cada barra para a menor barra comercial que comporta suas peças
        foreach (var b in plan.Bars)
        {
            var used = b.Used(kerf);
            b.StockLength = st.First(x => x >= used - 1e-9);
        }
        return plan;
    }
}
