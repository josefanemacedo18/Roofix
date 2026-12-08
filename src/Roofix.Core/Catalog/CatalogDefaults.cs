namespace Roofix.Core.Catalog;

/// <summary>
/// Catálogo padrão de referência. Dimensões em metros. Preços em R$ e produtividades
/// são valores de referência: atualize no arquivo de catálogo do escritório.
/// </summary>
public static class CatalogDefaults
{
    static Profile Rect(string n, double bcm, double hcm) =>
        new() { Name = n, Material = MaterialKind.Madeira, Shape = ProfileShape.Retangular, B = bcm / 100, H = hcm / 100 };
    static Profile W(string n, double d, double bf, double tw, double tf) =>
        new() { Name = n, Material = MaterialKind.AcoLaminado, Shape = ProfileShape.I, H = d / 1000, B = bf / 1000, T = tw / 1000, Tf = tf / 1000 };
    static Profile ULam(string n, double d, double bf, double tw, double tf) =>
        new() { Name = n, Material = MaterialKind.AcoLaminado, Shape = ProfileShape.U, H = d / 1000, B = bf / 1000, T = tw / 1000, Tf = tf / 1000 };
    static Profile LLam(string n, double b, double t) =>
        new() { Name = n, Material = MaterialKind.AcoLaminado, Shape = ProfileShape.L, H = b / 1000, B = b / 1000, T = t / 1000 };
    static Profile Ue(string n, double h, double b, double lip, double t) =>
        new() { Name = n, Material = MaterialKind.AcoLeve, Shape = ProfileShape.Ue, H = h / 1000, B = b / 1000, Lip = lip / 1000, T = t / 1000 };
    static Profile Z(string n, double h, double b, double lip, double t) =>
        new() { Name = n, Material = MaterialKind.AcoLeve, Shape = ProfileShape.Z, H = h / 1000, B = b / 1000, Lip = lip / 1000, T = t / 1000 };
    static Profile ULeve(string n, double h, double b, double t) =>
        new() { Name = n, Material = MaterialKind.AcoLeve, Shape = ProfileShape.U, H = h / 1000, B = b / 1000, T = t / 1000, Tf = t / 1000 };

    public static Catalog Create()
    {
        var c = new Catalog();
        c.Profiles.AddRange(new[]
        {
            // Madeira (B x H em cm)
            Rect("Ripa 1,5x5", 5, 1.5), Rect("Ripa 2x5", 5, 2), Rect("Ripão 2,5x5", 5, 2.5),
            Rect("Caibro 5x6", 5, 6), Rect("Caibro 5x7", 5, 7), Rect("Caibro 6x8", 6, 8),
            Rect("Sarrafo 2,5x7", 2.5, 7), Rect("Sarrafo 2,5x10", 2.5, 10),
            Rect("Viga 6x12", 6, 12), Rect("Viga 6x16", 6, 16), Rect("Viga 6x20", 6, 20),
            Rect("Viga 8x16", 8, 16), Rect("Viga 8x20", 8, 20), Rect("Viga 10x20", 10, 20), Rect("Viga 10x25", 10, 25),
            Rect("Tábua 2,5x20", 2.5, 20), Rect("Tábua 2,5x30", 2.5, 30),
            // Aço laminado
            W("W150x13", 148, 100, 4.3, 4.9), W("W150x18", 153, 102, 5.8, 7.1), W("W200x15", 200, 100, 4.3, 5.2),
            W("W200x22,5", 206, 102, 6.2, 8.0), W("W250x25,3", 257, 102, 6.1, 8.4), W("W310x32,7", 313, 102, 6.6, 10.8),
            ULam("U 3\" (76x36)", 76.2, 35.8, 4.32, 6.9), ULam("U 4\" (102x40)", 101.6, 40.2, 4.57, 7.5),
            ULam("U 6\" (152x49)", 152.4, 48.8, 5.08, 8.7), ULam("U 8\" (203x57)", 203.2, 57.4, 5.59, 9.9),
            LLam("L 1.1/2\"x3/16\"", 38.1, 4.76), LLam("L 2\"x3/16\"", 50.8, 4.76), LLam("L 2.1/2\"x1/4\"", 63.5, 6.35), LLam("L 3\"x1/4\"", 76.2, 6.35),
            new Profile { Name = "Barra redonda Ø12,5", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.Barra, D = 0.0125 },
            new Profile { Name = "Barra redonda Ø16", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.Barra, D = 0.016 },
            new Profile { Name = "Barra redonda Ø20", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.Barra, D = 0.020 },
            new Profile { Name = "Tubo redondo Ø48,3x3,0", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.TuboRedondo, D = 0.0483, T = 0.003 },
            new Profile { Name = "Tubo redondo Ø73x3,6", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.TuboRedondo, D = 0.073, T = 0.0036 },
            new Profile { Name = "Tubo quadrado 50x50x3,0", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.TuboRetangular, H = 0.05, B = 0.05, T = 0.003 },
            new Profile { Name = "Tubo quadrado 80x80x3,75", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.TuboRetangular, H = 0.08, B = 0.08, T = 0.00375 },
            new Profile { Name = "Tubo retangular 100x50x3,0", Material = MaterialKind.AcoLaminado, Shape = ProfileShape.TuboRetangular, H = 0.10, B = 0.05, T = 0.003 },
            // Aço leve (dobrado a frio)
            Ue("Ue 75x40x15x2,00", 75, 40, 15, 2.0), Ue("Ue 100x40x17x2,00", 100, 40, 17, 2.0), Ue("Ue 100x50x17x2,25", 100, 50, 17, 2.25),
            Ue("Ue 127x50x17x2,65", 127, 50, 17, 2.65), Ue("Ue 150x60x20x2,65", 150, 60, 20, 2.65), Ue("Ue 200x75x25x2,65", 200, 75, 25, 2.65),
            Ue("Ue 250x85x25x3,00", 250, 85, 25, 3.0),
            Z("Z 100x50x17x2,00", 100, 50, 17, 2.0), Z("Z 150x60x20x2,25", 150, 60, 20, 2.25), Z("Z 200x75x25x2,65", 200, 75, 25, 2.65),
            Ue("Ue 90x40x12x0,95", 90, 40, 12, 0.95), Ue("Ue 140x40x12x1,25", 140, 40, 12, 1.25), Ue("Ue 200x40x12x1,55", 200, 40, 12, 1.55),
            ULeve("U 90x40x0,95", 90, 40, 0.95), ULeve("U 50x25x2,00", 50, 25, 2.0),
            new Profile { Name = "Cartola 20x70x0,80", Material = MaterialKind.AcoLeve, Shape = ProfileShape.Cartola, H = 0.02, B = 0.07, Lip = 0.02, T = 0.0008 },
            new Profile { Name = "Cartola 30x90x0,95", Material = MaterialKind.AcoLeve, Shape = ProfileShape.Cartola, H = 0.03, B = 0.09, Lip = 0.025, T = 0.00095 },
            new Profile { Name = "Fita metálica 50x0,95", Material = MaterialKind.AcoLeve, Shape = ProfileShape.Retangular, H = 0.0012, B = 0.05, T = 0.00095 },
        });

        c.WoodClasses.AddRange(new[]
        {
            new WoodClass { Name = "C20 (conífera)", Fc0k = 20, Fvk = 4, Ec0m = 3500, Density = 500 },
            new WoodClass { Name = "C25 (conífera)", Fc0k = 25, Fvk = 5, Ec0m = 8500, Density = 550 },
            new WoodClass { Name = "C30 (conífera)", Fc0k = 30, Fvk = 6, Ec0m = 14500, Density = 600 },
            new WoodClass { Name = "D20 (dicotiledônea)", Fc0k = 20, Fvk = 4, Ec0m = 9500, Density = 650 },
            new WoodClass { Name = "D30 (dicotiledônea)", Fc0k = 30, Fvk = 5, Ec0m = 14500, Density = 800 },
            new WoodClass { Name = "D40 (dicotiledônea)", Fc0k = 40, Fvk = 6, Ec0m = 19500, Density = 950 },
            new WoodClass { Name = "D50 (dicotiledônea)", Fc0k = 50, Fvk = 7, Ec0m = 22000, Density = 970 },
            new WoodClass { Name = "D60 (dicotiledônea)", Fc0k = 60, Fvk = 8, Ec0m = 24500, Density = 1000 },
        });

        c.SteelGrades.AddRange(new[]
        {
            new SteelGrade { Name = "ASTM A36", Fy = 250, Fu = 400 },
            new SteelGrade { Name = "ASTM A572 Gr.50", Fy = 345, Fu = 450 },
            new SteelGrade { Name = "ZAR 230", Fy = 230, Fu = 310 },
            new SteelGrade { Name = "ZAR 345", Fy = 345, Fu = 430 },
        });

        c.Tiles.AddRange(new[]
        {
            new TileSpec { Name = "Cerâmica Romana", Family = TileFamily.Ceramica, UnitsPerM2 = 16, MinSlopePct = 30, MaxSlopePct = 100, WeightKgM2 = 50, GaugeM = 0.37, Support = TileSupport.Ripas, RidgePiecesPerM = 3, HipPiecesPerM = 3, FixingsPerM2 = 3.2, FixingName = "Amarração de telha", ThicknessM = 0.02 },
            new TileSpec { Name = "Cerâmica Portuguesa", Family = TileFamily.Ceramica, UnitsPerM2 = 17, MinSlopePct = 30, MaxSlopePct = 100, WeightKgM2 = 50, GaugeM = 0.34, Support = TileSupport.Ripas, RidgePiecesPerM = 3, HipPiecesPerM = 3, FixingsPerM2 = 3.4, FixingName = "Amarração de telha", ThicknessM = 0.02 },
            new TileSpec { Name = "Cerâmica Francesa", Family = TileFamily.Ceramica, UnitsPerM2 = 16, MinSlopePct = 35, MaxSlopePct = 100, WeightKgM2 = 45, GaugeM = 0.33, Support = TileSupport.Ripas, RidgePiecesPerM = 3, HipPiecesPerM = 3, FixingsPerM2 = 3.2, FixingName = "Amarração de telha", ThicknessM = 0.02 },
            new TileSpec { Name = "Cerâmica Colonial", Family = TileFamily.Ceramica, UnitsPerM2 = 26, MinSlopePct = 25, MaxSlopePct = 100, WeightKgM2 = 60, GaugeM = 0.38, Support = TileSupport.Ripas, RidgePiecesPerM = 3, HipPiecesPerM = 3, FixingsPerM2 = 5.2, FixingName = "Amarração de telha", ThicknessM = 0.02 },
            new TileSpec { Name = "Concreto", Family = TileFamily.Concreto, UnitsPerM2 = 10.4, MinSlopePct = 30, MaxSlopePct = 100, WeightKgM2 = 50, GaugeM = 0.32, Support = TileSupport.Ripas, RidgePiecesPerM = 2.5, HipPiecesPerM = 2.5, FixingsPerM2 = 2.1, FixingName = "Prego/amarração de telha", ThicknessM = 0.025 },
            new TileSpec { Name = "Fibrocimento ondulada 6mm 2,44x1,10", Family = TileFamily.Fibrocimento, UnitsPerM2 = 1 / 2.415, MinSlopePct = 18, WeightKgM2 = 18, MaxPurlinSpacingM = 1.69, Support = TileSupport.Tercas, RidgePiecesPerM = 0.95, HipPiecesPerM = 0.95, FixingsPerM2 = 1.7, FixingName = "Parafuso/gancho com vedação", ThicknessM = 0.006 },
            new TileSpec { Name = "Fibrocimento ondulada 8mm 3,66x1,10", Family = TileFamily.Fibrocimento, UnitsPerM2 = 1 / 3.696, MinSlopePct = 18, WeightKgM2 = 22, MaxPurlinSpacingM = 1.69, Support = TileSupport.Tercas, RidgePiecesPerM = 0.95, HipPiecesPerM = 0.95, FixingsPerM2 = 1.1, FixingName = "Parafuso/gancho com vedação", ThicknessM = 0.008 },
            new TileSpec { Name = "Metálica trapezoidal TP40 0,50mm", Family = TileFamily.Metalica, UnitsPerM2 = 1, Unit = "m²", MinSlopePct = 5, WeightKgM2 = 5, MaxPurlinSpacingM = 2.0, Support = TileSupport.Tercas, RidgePiecesPerM = 1, HipPiecesPerM = 1, FixingsPerM2 = 5, FixingName = "Parafuso autobrocante com vedação", ThicknessM = 0.04 },
            new TileSpec { Name = "Telha sanduíche PIR 30mm", Family = TileFamily.Sanduiche, UnitsPerM2 = 1, Unit = "m²", MinSlopePct = 5, WeightKgM2 = 11, MaxPurlinSpacingM = 2.5, Support = TileSupport.Tercas, RidgePiecesPerM = 1, HipPiecesPerM = 1, FixingsPerM2 = 4, FixingName = "Parafuso autobrocante com vedação", ThicknessM = 0.07 },
            new TileSpec { Name = "Policarbonato alveolar 10mm", Family = TileFamily.Policarbonato, UnitsPerM2 = 1, Unit = "m²", MinSlopePct = 10, WeightKgM2 = 2, MaxPurlinSpacingM = 1.0, Support = TileSupport.Tercas, RidgePiecesPerM = 1, HipPiecesPerM = 1, FixingsPerM2 = 4, FixingName = "Parafuso com arruela de vedação", ThicknessM = 0.01 },
            new TileSpec { Name = "Shingle", Family = TileFamily.Shingle, UnitsPerM2 = 1, Unit = "m²", MinSlopePct = 26, WeightKgM2 = 12, Support = TileSupport.Deck, RidgePiecesPerM = 3, HipPiecesPerM = 3, FixingsPerM2 = 28, FixingName = "Prego para shingle", ThicknessM = 0.006 },
        });

        c.Gutters.AddRange(new[]
        {
            new GutterSpec { Name = "Calha semicircular galvanizada 15cm", Shape = GutterShape.Semicircular, Material = "Aço galvanizado", WidthM = 0.15, DepthM = 0.075, DevelopedWidthM = 0.33, ThicknessM = 0.00065 },
            new GutterSpec { Name = "Calha semicircular galvanizada 20cm", Shape = GutterShape.Semicircular, Material = "Aço galvanizado", WidthM = 0.20, DepthM = 0.10, DevelopedWidthM = 0.40, ThicknessM = 0.00065 },
            new GutterSpec { Name = "Calha retangular galvanizada 15x10", Shape = GutterShape.Retangular, Material = "Aço galvanizado", WidthM = 0.15, DepthM = 0.10, DevelopedWidthM = 0.40, ThicknessM = 0.00065 },
            new GutterSpec { Name = "Calha retangular galvanizada 20x12", Shape = GutterShape.Retangular, Material = "Aço galvanizado", WidthM = 0.20, DepthM = 0.12, DevelopedWidthM = 0.50, ThicknessM = 0.00065 },
            new GutterSpec { Name = "Calha PVC 125mm", Shape = GutterShape.Semicircular, Material = "PVC", WidthM = 0.125, DepthM = 0.08, DevelopedWidthM = 0.25, ThicknessM = 0.002 },
            new GutterSpec { Name = "Calha PVC 170mm", Shape = GutterShape.Semicircular, Material = "PVC", WidthM = 0.17, DepthM = 0.10, DevelopedWidthM = 0.32, ThicknessM = 0.0025 },
            new GutterSpec { Name = "Calha alumínio retangular 15x10", Shape = GutterShape.Retangular, Material = "Alumínio", WidthM = 0.15, DepthM = 0.10, DevelopedWidthM = 0.40, ThicknessM = 0.0007 },
            new GutterSpec { Name = "Calha caixa (platibanda) 30x20", Shape = GutterShape.Caixa, Material = "Aço galvanizado", WidthM = 0.30, DepthM = 0.20, DevelopedWidthM = 0.80, ThicknessM = 0.00065 },
            new GutterSpec { Name = "Calha caixa (platibanda) 40x25", Shape = GutterShape.Caixa, Material = "Aço galvanizado", WidthM = 0.40, DepthM = 0.25, DevelopedWidthM = 1.00, ThicknessM = 0.00065 },
        });

        c.Downpipes.AddRange(new[]
        {
            new DownpipeSpec { Name = "Condutor PVC Ø75", DiameterM = 0.075, Material = "PVC" },
            new DownpipeSpec { Name = "Condutor PVC Ø100", DiameterM = 0.100, Material = "PVC" },
            new DownpipeSpec { Name = "Condutor PVC Ø150", DiameterM = 0.150, Material = "PVC" },
            new DownpipeSpec { Name = "Condutor galvanizado Ø100", DiameterM = 0.100, Material = "Aço galvanizado" },
        });

        c.Layers.AddRange(new[]
        {
            new LayerSpec { Name = "Manta aluminizada", Kind = "Subcobertura", ThicknessM = 0.001, DensityKgM3 = 200, OverlapPct = 10 },
            new LayerSpec { Name = "Manta asfáltica aluminizada", Kind = "Subcobertura", ThicknessM = 0.002, DensityKgM3 = 900, OverlapPct = 10 },
            new LayerSpec { Name = "Membrana respirável", Kind = "Subcobertura", ThicknessM = 0.0005, DensityKgM3 = 300, OverlapPct = 10 },
            new LayerSpec { Name = "Lã de vidro 50mm", Kind = "Isolante", ThicknessM = 0.05, DensityKgM3 = 12, OverlapPct = 3 },
            new LayerSpec { Name = "Lã de rocha 50mm", Kind = "Isolante", ThicknessM = 0.05, DensityKgM3 = 32, OverlapPct = 3 },
            new LayerSpec { Name = "EPS 30mm", Kind = "Isolante", ThicknessM = 0.03, DensityKgM3 = 15, OverlapPct = 3 },
            new LayerSpec { Name = "PU projetado 30mm", Kind = "Isolante", ThicknessM = 0.03, DensityKgM3 = 35, OverlapPct = 5 },
            new LayerSpec { Name = "Lã de vidro acústica 50mm", Kind = "Acustico", ThicknessM = 0.05, DensityKgM3 = 20, OverlapPct = 3 },
            new LayerSpec { Name = "Forro de gesso 12,5mm", Kind = "Forro", ThicknessM = 0.0125, DensityKgM3 = 800, OverlapPct = 5 },
            new LayerSpec { Name = "Forro de PVC 8mm", Kind = "Forro", ThicknessM = 0.008, DensityKgM3 = 400, OverlapPct = 7 },
            new LayerSpec { Name = "Forro de madeira (lambri) 10mm", Kind = "Forro", ThicknessM = 0.01, DensityKgM3 = 600, OverlapPct = 10 },
            new LayerSpec { Name = "Forro de placa mineral 15mm", Kind = "Forro", ThicknessM = 0.015, DensityKgM3 = 300, OverlapPct = 5 },
            new LayerSpec { Name = "Chapa OSB 11mm", Kind = "Deck", ThicknessM = 0.011, DensityKgM3 = 620, OverlapPct = 8 },
            new LayerSpec { Name = "Manta asfáltica 4mm", Kind = "Impermeabilizacao", ThicknessM = 0.004, DensityKgM3 = 1100, OverlapPct = 10 },
            new LayerSpec { Name = "Membrana de PU", Kind = "Impermeabilizacao", ThicknessM = 0.002, DensityKgM3 = 1200, OverlapPct = 0 },
            new LayerSpec { Name = "Manta de PVC 1,5mm", Kind = "Impermeabilizacao", ThicknessM = 0.0015, DensityKgM3 = 1300, OverlapPct = 8 },
            new LayerSpec { Name = "Manta TPO 1,5mm", Kind = "Impermeabilizacao", ThicknessM = 0.0015, DensityKgM3 = 1000, OverlapPct = 8 },
            new LayerSpec { Name = "Impermeabilizante cimentício", Kind = "Impermeabilizacao", ThicknessM = 0.003, DensityKgM3 = 1800, OverlapPct = 0 },
            new LayerSpec { Name = "Membrana anti-raiz", Kind = "Impermeabilizacao", ThicknessM = 0.0015, DensityKgM3 = 1000, OverlapPct = 10 },
            new LayerSpec { Name = "Camada drenante 25mm", Kind = "Drenagem", ThicknessM = 0.025, DensityKgM3 = 400, OverlapPct = 3 },
            new LayerSpec { Name = "Geotêxtil filtrante", Kind = "Filtro", ThicknessM = 0.002, DensityKgM3 = 150, OverlapPct = 10 },
            new LayerSpec { Name = "Substrato extensivo", Kind = "Substrato", ThicknessM = 0.10, DensityKgM3 = 1400, OverlapPct = 0 },
            new LayerSpec { Name = "Vegetação extensiva", Kind = "Vegetacao", ThicknessM = 0.05, DensityKgM3 = 100, OverlapPct = 0 },
            new LayerSpec { Name = "XPS 50mm", Kind = "Isolante", ThicknessM = 0.05, DensityKgM3 = 35, OverlapPct = 2 },
            new LayerSpec { Name = "Brita (lastro)", Kind = "Lastro", ThicknessM = 0.05, DensityKgM3 = 1600, OverlapPct = 0 },
            new LayerSpec { Name = "Proteção mecânica (argamassa)", Kind = "Protecao", ThicknessM = 0.03, DensityKgM3 = 2100, OverlapPct = 0 },
            new LayerSpec { Name = "Regularização (argamassa)", Kind = "Regularizacao", ThicknessM = 0.02, DensityKgM3 = 2100, OverlapPct = 0 },
        });

        c.PvModules.AddRange(new[]
        {
            new PvModule { Name = "Módulo 450 W (2094x1038)", WidthM = 1.038, HeightM = 2.094, PowerW = 450, WeightKg = 23.5 },
            new PvModule { Name = "Módulo 550 W (2278x1134)", WidthM = 1.134, HeightM = 2.278, PowerW = 550, WeightKg = 27.5 },
            new PvModule { Name = "Módulo 610 W (2382x1134)", WidthM = 1.134, HeightM = 2.382, PowerW = 610, WeightKg = 32.0 },
        });

        c.WaterTanks.AddRange(new[]
        {
            new WaterTank { Name = "Caixa d'água 500 L", CapacityL = 500, DiameterM = 1.12, HeightM = 0.70, WeightKg = 12 },
            new WaterTank { Name = "Caixa d'água 1000 L", CapacityL = 1000, DiameterM = 1.45, HeightM = 0.85, WeightKg = 20 },
            new WaterTank { Name = "Caixa d'água 1500 L", CapacityL = 1500, DiameterM = 1.60, HeightM = 1.05, WeightKg = 30 },
            new WaterTank { Name = "Caixa d'água 2000 L", CapacityL = 2000, DiameterM = 1.75, HeightM = 1.12, WeightKg = 38 },
            new WaterTank { Name = "Caixa d'água 3000 L", CapacityL = 3000, DiameterM = 1.98, HeightM = 1.25, WeightKg = 55 },
            new WaterTank { Name = "Caixa d'água 5000 L", CapacityL = 5000, DiameterM = 2.30, HeightM = 1.45, WeightKg = 90 },
        });

        void P(string k, string u, double v) => c.Prices.Add(new PriceItem { Key = k, Unit = u, Price = v });
        P("kg:AcoLaminado", "kg", 9.50); P("kg:AcoLeve", "kg", 11.00); P("m3:Madeira", "m³", 3200); P("kg:Aluminio", "kg", 38); P("kg:PVC", "kg", 20);
        P("Cerâmica Romana", "un", 3.20); P("Cerâmica Portuguesa", "un", 3.00); P("Cerâmica Francesa", "un", 2.80); P("Cerâmica Colonial", "un", 2.40);
        P("Concreto", "un", 3.50); P("Fibrocimento ondulada 6mm 2,44x1,10", "un", 75); P("Fibrocimento ondulada 8mm 3,66x1,10", "un", 140);
        P("Metálica trapezoidal TP40 0,50mm", "m²", 65); P("Telha sanduíche PIR 30mm", "m²", 160); P("Policarbonato alveolar 10mm", "m²", 120); P("Shingle", "m²", 75);
        P("Cumeeira (peça)", "un", 9); P("Cumeeira metálica", "m", 45); P("Vidro laminado", "m²", 350); P("Policarbonato (domo)", "m²", 420); P("Espigão (peça)", "un", 9); P("Fixação de telha", "un", 0.8);
        foreach (var g in c.Gutters) P(g.Name, "m", g.Shape == GutterShape.Caixa ? (g.WidthM > 0.35 ? 230 : 180) : g.Material == "PVC" ? (g.WidthM > 0.15 ? 75 : 60) : g.Material == "Alumínio" ? 120 : (g.WidthM > 0.15 ? 110 : 90));
        P("Condutor PVC Ø75", "m", 35); P("Condutor PVC Ø100", "m", 55); P("Condutor PVC Ø150", "m", 95); P("Condutor galvanizado Ø100", "m", 90);
        P("Suporte de calha", "un", 6); P("Tela de proteção de calha", "m", 18); P("Tirante de calha", "un", 9); P("Bocal de saída", "un", 25);
        P("Curva de condutor", "un", 18); P("Braçadeira de condutor", "un", 7); P("Extravasor", "un", 40);
        P("Rufo", "m", 55); P("Pingadeira", "m", 38); P("Testeira", "m", 30); P("Forro de beiral", "m²", 70); P("Rufo de rincão", "m", 65);
        P("Manta aluminizada", "m²", 9); P("Manta asfáltica aluminizada", "m²", 14); P("Membrana respirável", "m²", 12);
        P("Lã de vidro 50mm", "m²", 22); P("Lã de rocha 50mm", "m²", 38); P("EPS 30mm", "m²", 15); P("PU projetado 30mm", "m²", 65); P("Lã de vidro acústica 50mm", "m²", 30);
        P("Forro de gesso 12,5mm", "m²", 55); P("Forro de PVC 8mm", "m²", 45); P("Forro de madeira (lambri) 10mm", "m²", 120); P("Forro de placa mineral 15mm", "m²", 80);
        P("Estrutura de forro", "m", 6); P("Chapa OSB 11mm", "m²", 48);
        P("Manta asfáltica 4mm", "m²", 60); P("Membrana de PU", "m²", 80); P("Manta de PVC 1,5mm", "m²", 110); P("Manta TPO 1,5mm", "m²", 120); P("Impermeabilizante cimentício", "m²", 35);
        P("Membrana anti-raiz", "m²", 45); P("Camada drenante 25mm", "m²", 40); P("Geotêxtil filtrante", "m²", 8); P("Substrato extensivo", "m³", 350); P("Vegetação extensiva", "m²", 40);
        P("XPS 50mm", "m²", 75); P("Brita (lastro)", "m³", 180); P("Proteção mecânica (argamassa)", "m²", 35); P("Regularização (argamassa)", "m³", 600);
        P("Primer", "L", 25); P("Ralo", "un", 85); P("Junta de dilatação", "m", 22);
        P("Chapa de dentes estampados", "un", 6); P("Parafuso de ligação", "un", 3.5); P("Prego", "un", 0.05); P("Parafuso autobrocante", "un", 0.45);
        P("Chapa gusset", "un", 35); P("Placa de base", "un", 120); P("Chumbador", "un", 18); P("Cantoneira de apoio", "un", 12); P("Ancoragem de tesoura", "un", 25);
        P("Tratamento de madeira", "m³", 450); P("Pintura", "m²", 28); P("Galvanização", "kg", 3.5);
        P("Claraboia", "m²", 900); P("Domo", "m²", 750); P("Lanternim", "m", 450); P("Telha de ventilação", "un", 35); P("Grelha de ventilação de beiral", "un", 22);
        P("Rufo de passagem", "m", 70); P("Selante", "un", 28);
        P("Cabo de linha de vida", "m", 35); P("Ancoragem de linha de vida", "un", 450); P("Absorvedor de energia", "un", 650); P("Tensionador", "un", 300);
        P("Poste de guarda-corpo", "un", 95); P("Travessa de guarda-corpo", "m", 45); P("Rodapé de guarda-corpo", "m", 30);
        P("Escada marinheiro", "m", 520); P("Gaiola de escada", "m", 380); P("Alçapão", "un", 650); P("Passarela", "m", 280); P("Ponto de ancoragem", "un", 380);
        foreach (var m in c.PvModules) P(m.Name, "un", m.PowerW * 1.15);
        P("Trilho fotovoltaico", "m", 45); P("Gancho fotovoltaico", "un", 22); P("Grampo fotovoltaico", "un", 9);
        foreach (var t in c.WaterTanks) P(t.Name, "un", 180 + t.CapacityL * 0.35);
        P("Base de equipamento", "m", 90); P("Condutor SPDA", "m", 28); P("Captor SPDA", "un", 60); P("Haste de aterramento", "un", 75);
        P("Caixa de inspeção SPDA", "un", 95); P("Fixador SPDA", "un", 4); P("Mastro", "m", 160); P("Estai", "m", 12); P("Unidade de ar-condicionado (base)", "un", 150);

        void L(string k, string u, double h, int st) => c.Labor.Add(new LaborRate { Key = k, Unit = u, HoursPerUnit = h, Stage = st });
        L("Apoios", "un", 0.5, 1); L("Frechal", "m", 0.15, 1);
        L("Tesoura", "m", 0.25, 2); L("Içamento de tesoura", "un", 0.8, 2);
        L("Terça", "m", 0.12, 3); L("Cumeeira estrutural", "m", 0.15, 3); L("Espigão/Rincão", "m", 0.25, 3); L("Tirante de terça", "m", 0.1, 3);
        L("Contraventamento", "m", 0.1, 4);
        L("Caibro", "m", 0.08, 5); L("Ripa", "m", 0.04, 5); L("Deck", "m²", 0.2, 5);
        L("Telhamento", "m²", 0.35, 6); L("Subcobertura", "m²", 0.05, 6); L("Isolante", "m²", 0.08, 6); L("Cumeeira de telha", "m", 0.3, 6);
        L("Calha", "m", 0.4, 7); L("Condutor", "m", 0.25, 7); L("Rufo", "m", 0.3, 7);
        L("Forro", "m²", 0.5, 8); L("Forro de beiral", "m²", 0.6, 8); L("Testeira", "m", 0.2, 8);
        L("Impermeabilização", "m²", 0.25, 6); L("Linha de vida", "m", 0.3, 9); L("Guarda-corpo", "m", 0.5, 9); L("Escada marinheiro", "m", 1.0, 9);
        L("Módulo fotovoltaico", "un", 0.6, 9); L("Condutor SPDA", "m", 0.15, 9); L("Claraboia", "un", 4, 6); L("Passagem", "un", 1.5, 6);

        c.StockLengths["Madeira"] = new() { 2.5, 3, 3.5, 4, 4.5, 5, 5.5, 6 };
        c.StockLengths["AcoLaminado"] = new() { 6, 12 };
        c.StockLengths["AcoLeve"] = new() { 6 };
        c.StockLengths["Aluminio"] = new() { 6 };
        c.StockLengths["PVC"] = new() { 3, 6 };
        return c;
    }
}
