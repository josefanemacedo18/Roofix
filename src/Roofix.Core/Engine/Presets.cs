using Roofix.Core.Settings;

namespace Roofix.Core.Engine;

/// <summary>Modelos de cobertura prontos (o escritório pode salvar os seus).</summary>
public static class Presets
{
    public static List<CoverTemplate> BuiltIn()
    {
        var l = new List<CoverTemplate>();

        var a = new CoverTemplate { Name = "Residencial · cerâmica sobre madeira", Description = "Tesouras Howe de madeira D30, terças, caibros e ripas; telha romana; calhas galvanizadas.", WorkType = "Residencial" };
        a.Framing.ApplySystemDefaults(StructuralSystem.Madeira);
        a.Covering.Tile = "Cerâmica Romana";
        l.Add(a);

        var b = new CoverTemplate { Name = "Residencial · aço leve (LSF) e cerâmica", Description = "Treliças em perfis Ue a cada 1,20 m, ripas em cartola, telha cerâmica.", WorkType = "Residencial" };
        b.Framing.ApplySystemDefaults(StructuralSystem.AcoLeve);
        b.Covering.Tile = "Cerâmica Portuguesa";
        l.Add(b);

        var c = new CoverTemplate { Name = "Residencial · shingle sobre OSB", Description = "Estrutura em aço leve, deck OSB, subcobertura e shingle.", WorkType = "Residencial" };
        c.Framing.ApplySystemDefaults(StructuralSystem.AcoLeve);
        c.Covering.Tile = "Shingle"; c.Covering.Underlay = "Membrana respirável";
        l.Add(c);

        var d = new CoverTemplate { Name = "Galpão · aço laminado e telha metálica", Description = "Treliças Pratt em cantoneiras a cada 5 m, terças Ue, TP40, SPDA nível III.", WorkType = "Industrial" };
        d.Framing.ApplySystemDefaults(StructuralSystem.AcoLaminado);
        d.Covering.Tile = "Metálica trapezoidal TP40 0,50mm"; d.Covering.Underlay = "";
        d.Drainage.Gutter = "Calha caixa (platibanda) 30x20"; d.Drainage.Downpipe = "Condutor PVC Ø150";
        d.Framing.WindSuction = 0.6; d.Spda.Level = SpdaLevel.III;
        l.Add(d);

        var e = new CoverTemplate { Name = "Galpão · telha sanduíche termoacústica", Description = "Aço laminado, telha sanduíche PIR, lanternim.", WorkType = "Industrial" };
        e.Framing.ApplySystemDefaults(StructuralSystem.AcoLaminado);
        e.Covering.Tile = "Telha sanduíche PIR 30mm"; e.Covering.Underlay = "";
        e.Drainage.Gutter = "Calha caixa (platibanda) 40x25"; e.Drainage.Downpipe = "Condutor PVC Ø150";
        e.Framing.WindSuction = 0.6;
        l.Add(e);

        var f = new CoverTemplate { Name = "Econômico · fibrocimento sobre madeira", Description = "Terças de madeira apoiadas em tesouras, sem caibros/ripas; fibrocimento 6 mm.", WorkType = "Residencial" };
        f.Framing.ApplySystemDefaults(StructuralSystem.Madeira);
        f.Framing.RaftersEnabled = false; f.Framing.BattensEnabled = false;
        f.Covering.Tile = "Fibrocimento ondulada 6mm 2,44x1,10"; f.Covering.Underlay = "";
        l.Add(f);

        var g = new CoverTemplate { Name = "Laje impermeabilizada com platibanda", Description = "Caimento 1%, manta asfáltica 4 mm, proteção mecânica, platibanda de 1 m.", WorkType = "Residencial" };
        l.Add(g);

        var h = new CoverTemplate { Name = "Telhado verde extensivo", Description = "Laje com membrana anti-raiz, drenante, filtro e substrato 10 cm.", WorkType = "Comercial" };
        h.FlatRoof.Waterproofing = "Membrana anti-raiz"; h.GreenRoof.SubstrateThickness = 0.10;
        l.Add(h);

        foreach (var t in l) t.Sync();
        return l;
    }
}
