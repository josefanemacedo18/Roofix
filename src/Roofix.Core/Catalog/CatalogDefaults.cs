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
            Rect("Caibro 5x5", 5, 5), Rect("Caibro 5x6", 5, 6), Rect("Caibro 5x7", 5, 7), Rect("Caibro 6x6", 6, 6), Rect("Caibro 6x8", 6, 8),
            Rect("Pontalete 7,5x7,5", 7.5, 7.5), Rect("Pontalete 10x10", 10, 10),
            Rect("Sarrafo 2,5x7", 2.5, 7), Rect("Sarrafo 2,5x10", 2.5, 10),
            Rect("Viga 6x12", 6, 12), Rect("Viga 8x12", 8, 12), Rect("Viga 6x16", 6, 16), Rect("Viga 6x20", 6, 20),
            Rect("Viga 8x16", 8, 16), Rect("Viga 8x20", 8, 20), Rect("Viga 10x20", 10, 20), Rect("Viga 10x25", 10, 25),
            Rect("Tábua 2,5x15", 2.5, 15), Rect("Tábua 2,5x20", 2.5, 20), Rect("Tábua 2,5x30", 2.5, 30),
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

        // ---------------- telhas (referências de fabricantes brasileiros; amianto excluído — Lei 9.055/1995 e STF 2017) ----------------
        TileSpec Cer(string n, TileProfile pr, double perM2, double minPct, double kg, double gauge, double uw, double len, double pitch, double h, string color,
            RidgeProfile rp = RidgeProfile.Capa, double rw = 0.24, double rh = 0.12, string mat = "Roofix Telha cerâmica") => new()
        {
            Name = n, Family = TileFamily.Ceramica, Profile = pr, UnitsPerM2 = perM2, MinSlopePct = minPct, MaxSlopePct = 100, WeightKgM2 = kg,
            GaugeM = gauge, Support = TileSupport.Ripas, RidgePiecesPerM = 3, HipPiecesPerM = 3, FixingsPerM2 = Math.Round(perM2 / 5, 1),
            FixingName = "Amarração de telha", ThicknessM = 0.013, UsefulWidthM = uw, LengthM = len, UsefulLengthM = gauge, WavePitchM = pitch,
            WaveHeightM = h, Color = color, Material = mat, Ridge = rp, RidgeUsefulLengthM = 0.33, RidgeWidthM = rw, RidgeHeightM = rh
        };
        TileSpec Sheet(string n, TileFamily f, TileProfile pr, double minPct, double kg, double purlin, double t, double uw, double len, double ulen,
            double pitch, double h, string color, string mat, string unit = "m²", RidgeProfile rp = RidgeProfile.Trapezoidal, double rw = 0.50, double rh = 0.07,
            double fix = 4, string fixName = "Parafuso autobrocante com vedação") => new()
        {
            Name = n, Family = f, Profile = pr, UnitsPerM2 = unit == "un" ? 1 / (uw * ulen) : 1, Unit = unit, MinSlopePct = minPct, WeightKgM2 = kg,
            MaxPurlinSpacingM = purlin, Support = TileSupport.Tercas, RidgePiecesPerM = unit == "un" ? 1 / Math.Max(uw, 0.5) : 1, HipPiecesPerM = unit == "un" ? 1 / Math.Max(uw, 0.5) : 1,
            FixingsPerM2 = fix, FixingName = fixName, ThicknessM = t, UsefulWidthM = uw, LengthM = len, UsefulLengthM = ulen, WavePitchM = pitch,
            WaveHeightM = h, Color = color, Material = mat, Ridge = rp, RidgeUsefulLengthM = Math.Max(uw, 0.5), RidgeWidthM = rw, RidgeHeightM = rh, EaveProjectionM = 0.10
        };
        c.Tiles.AddRange(new[]
        {
            Cer("Cerâmica Colonial (capa e canal)", TileProfile.CapaCanal, 26, 25, 58, 0.38, 0.10, 0.46, 0.20, 0.085, "#B5532C"),
            Cer("Cerâmica Plan", TileProfile.Plan, 26, 30, 55, 0.38, 0.10, 0.46, 0.20, 0.065, "#B65A33"),
            Cer("Cerâmica Romana", TileProfile.Romana, 16, 30, 46, 0.33, 0.19, 0.41, 0.19, 0.065, "#B4502A"),
            Cer("Cerâmica Portuguesa", TileProfile.Portuguesa, 17, 30, 48, 0.32, 0.184, 0.40, 0.184, 0.06, "#A9482A"),
            Cer("Cerâmica Francesa (Marselha)", TileProfile.Francesa, 16, 35, 44, 0.335, 0.187, 0.40, 0.187, 0.035, "#BF5B30", RidgeProfile.Angular, 0.28, 0.09),
            Cer("Cerâmica Americana", TileProfile.Americana, 12, 30, 45, 0.37, 0.225, 0.43, 0.225, 0.07, "#A8442A"),
            Cer("Cerâmica esmaltada Romana (grafite)", TileProfile.Romana, 16, 30, 47, 0.33, 0.19, 0.41, 0.19, 0.065, "#3B3D41", mat: "Roofix Telha esmaltada"),
            Cer("Cerâmica esmaltada Portuguesa (branca)", TileProfile.Portuguesa, 17, 30, 49, 0.32, 0.184, 0.40, 0.184, 0.06, "#E9E6DF", mat: "Roofix Telha esmaltada clara"),
            new TileSpec { Name = "Concreto duplo S", Family = TileFamily.Concreto, Profile = TileProfile.DuploS, UnitsPerM2 = 10.4, MinSlopePct = 30, MaxSlopePct = 100, WeightKgM2 = 48,
                GaugeM = 0.32, Support = TileSupport.Ripas, RidgePiecesPerM = 2.5, HipPiecesPerM = 2.5, FixingsPerM2 = 2.1, FixingName = "Prego/amarração de telha", ThicknessM = 0.016,
                UsefulWidthM = 0.30, LengthM = 0.42, UsefulLengthM = 0.32, WavePitchM = 0.30, WaveHeightM = 0.045, Color = "#6E6A66", Material = "Roofix Telha de concreto",
                Ridge = RidgeProfile.Capa, RidgeUsefulLengthM = 0.40, RidgeWidthM = 0.26, RidgeHeightM = 0.11 },
            new TileSpec { Name = "Concreto plana", Family = TileFamily.Concreto, Profile = TileProfile.Plana, UnitsPerM2 = 10.4, MinSlopePct = 35, MaxSlopePct = 100, WeightKgM2 = 47,
                GaugeM = 0.32, Support = TileSupport.Ripas, RidgePiecesPerM = 2.5, HipPiecesPerM = 2.5, FixingsPerM2 = 2.1, FixingName = "Prego/amarração de telha", ThicknessM = 0.016,
                UsefulWidthM = 0.30, LengthM = 0.42, UsefulLengthM = 0.32, WavePitchM = 0.30, WaveHeightM = 0.008, Color = "#5D5D5D", Material = "Roofix Telha de concreto escura",
                Ridge = RidgeProfile.Angular, RidgeUsefulLengthM = 0.40, RidgeWidthM = 0.30, RidgeHeightM = 0.09 },
            // fibrocimento sem amianto (CRFS): conferir inclinação mínima e recobrimento com o fabricante
            Sheet("Fibrocimento ondulada 6 mm 2,44×1,10", TileFamily.Fibrocimento, TileProfile.Ondulada, 27, 18, 1.69, 0.006, 1.05, 2.44, 2.30, 0.177, 0.051, "#9EA3A6",
                "Roofix Fibrocimento", "un", RidgeProfile.Angular, 0.60, 0.10, 1.7, "Parafuso/gancho com vedação"),
            Sheet("Fibrocimento ondulada 6 mm 3,05×1,10", TileFamily.Fibrocimento, TileProfile.Ondulada, 27, 18, 1.69, 0.006, 1.05, 3.05, 2.91, 0.177, 0.051, "#9EA3A6",
                "Roofix Fibrocimento", "un", RidgeProfile.Angular, 0.60, 0.10, 1.4, "Parafuso/gancho com vedação"),
            Sheet("Fibrocimento ondulada 8 mm 3,66×1,10", TileFamily.Fibrocimento, TileProfile.Ondulada, 27, 22, 1.99, 0.008, 1.05, 3.66, 3.52, 0.177, 0.051, "#9EA3A6",
                "Roofix Fibrocimento", "un", RidgeProfile.Angular, 0.60, 0.10, 1.1, "Parafuso/gancho com vedação"),
            // metálicas
            Sheet("Metálica trapezoidal TP40 0,50 mm", TileFamily.Metalica, TileProfile.Trapezoidal, 5, 5, 2.0, 0.0005, 1.00, 12, 12, 0.25, 0.04, "#C9CDD1", "Roofix Aço galvalume"),
            Sheet("Metálica trapezoidal TP25 0,43 mm", TileFamily.Metalica, TileProfile.Trapezoidal, 10, 4.2, 1.6, 0.00043, 1.03, 12, 12, 0.20, 0.025, "#C9CDD1", "Roofix Aço galvalume"),
            Sheet("Metálica ondulada 0,43 mm", TileFamily.Metalica, TileProfile.Ondulada, 10, 4.3, 1.4, 0.00043, 0.98, 6, 5.85, 0.076, 0.017, "#CFD3D6", "Roofix Aço galvalume"),
            Sheet("Metálica trapezoidal TP40 pintada (vermelho óxido)", TileFamily.Metalica, TileProfile.Trapezoidal, 5, 5, 2.0, 0.0005, 1.00, 12, 12, 0.25, 0.04, "#7E2F22", "Roofix Aço pintado"),
            Sheet("Sanduíche trapezoidal EPS 30 mm", TileFamily.Sanduiche, TileProfile.Trapezoidal, 5, 11, 2.5, 0.031, 1.00, 12, 12, 0.25, 0.04, "#D8DADB", "Roofix Telha sanduíche"),
            Sheet("Sanduíche trapezoidal PU 30 mm", TileFamily.Sanduiche, TileProfile.Trapezoidal, 5, 10, 2.5, 0.031, 1.00, 12, 12, 0.25, 0.04, "#D8DADB", "Roofix Telha sanduíche"),
            // plásticas e translúcidas
            Sheet("Termoacústica UPVC trapezoidal", TileFamily.Plastico, TileProfile.Trapezoidal, 10, 5.5, 1.0, 0.0025, 0.98, 6, 5.85, 0.22, 0.032, "#E8E8E4", "Roofix Telha UPVC",
                fix: 5, fixName: "Parafuso com arruela de vedação"),
            Sheet("Termoacústica UPVC colonial", TileFamily.Plastico, TileProfile.CapaCanal, 15, 6, 0.8, 0.0025, 0.88, 6, 5.85, 0.176, 0.05, "#B45A36", "Roofix Telha UPVC colonial",
                rp: RidgeProfile.Capa, rw: 0.30, rh: 0.10, fix: 6, fixName: "Parafuso com arruela de vedação"),
            Sheet("Plastitelha (PVC tipo romana)", TileFamily.Plastico, TileProfile.Romana, 27, 4.5, 0.65, 0.002, 0.86, 2.30, 2.15, 0.215, 0.045, "#B5532C", "Roofix Telha plástica",
                "un", RidgeProfile.Capa, 0.30, 0.10, 6, "Parafuso com arruela de vedação"),
            Sheet("Policarbonato alveolar 10 mm", TileFamily.Policarbonato, TileProfile.Plana, 10, 1.7, 1.0, 0.010, 1.05, 6, 6, 1.05, 0.0, "#DDE8EE", "Roofix Policarbonato",
                fix: 4, fixName: "Parafuso com arruela de vedação"),
            Sheet("Policarbonato compacto ondulado", TileFamily.Policarbonato, TileProfile.Ondulada, 15, 1.3, 1.0, 0.0012, 1.05, 2.44, 2.30, 0.177, 0.051, "#DDE8EE", "Roofix Policarbonato",
                "un", RidgeProfile.Angular, 0.60, 0.10, 4, "Parafuso com arruela de vedação"),
            Sheet("Fibra de vidro ondulada (PRFV)", TileFamily.FibraDeVidro, TileProfile.Ondulada, 15, 2.0, 1.2, 0.0012, 1.05, 3.66, 3.52, 0.177, 0.051, "#E6E1C8", "Roofix Fibra de vidro",
                "un", RidgeProfile.Angular, 0.60, 0.10, 4, "Parafuso com arruela de vedação"),
            Sheet("Polialumínio ondulada", TileFamily.Polialuminio, TileProfile.Ondulada, 15, 3.5, 0.9, 0.006, 0.88, 2.20, 2.06, 0.18, 0.05, "#8E9396", "Roofix Polialumínio",
                "un", RidgeProfile.Angular, 0.55, 0.10, 5, "Parafuso com arruela de vedação"),
            new TileSpec { Name = "Shingle", Family = TileFamily.Shingle, Profile = TileProfile.Shingle, UnitsPerM2 = 1, Unit = "m²", MinSlopePct = 27, WeightKgM2 = 11,
                Support = TileSupport.Deck, RidgePiecesPerM = 3, HipPiecesPerM = 3, FixingsPerM2 = 28, FixingName = "Prego para shingle", ThicknessM = 0.006,
                UsefulWidthM = 1.00, LengthM = 0.336, UsefulLengthM = 0.143, WavePitchM = 0.333, WaveHeightM = 0.0, EaveProjectionM = 0.02, Color = "#4A4744",
                Material = "Roofix Shingle", Ridge = RidgeProfile.Plana, RidgeUsefulLengthM = 0.143, RidgeWidthM = 0.30, RidgeHeightM = 0.03 },
        });

        // ---------------- calhas (modelos usuais no Brasil; espessura da chapa: #26 = 0,50 mm, #24 = 0,65 mm) ----------------
        GutterSpec G(string n, GutterShape sh, string mat, double w, double d, double t, string color, double bead = 0.012, double back = 0.06, double manning = 0.011) =>
            new() { Name = n, Shape = sh, Material = mat, WidthM = w, DepthM = d, ThicknessM = t, Color = color, BeadM = bead, BackFlangeM = back, Manning = manning };
        c.Gutters.AddRange(new[]
        {
            G("Meia-cana galvanizada 15 cm", GutterShape.Semicircular, "Aço galvanizado", 0.15, 0.075, 0.00065, "#B9BEC4"),
            G("Meia-cana galvanizada 20 cm", GutterShape.Semicircular, "Aço galvanizado", 0.20, 0.10, 0.00065, "#B9BEC4"),
            G("Meia-cana alumínio 15 cm", GutterShape.Semicircular, "Alumínio", 0.15, 0.075, 0.0007, "#D5D8DB"),
            G("Meia-cana cobre 15 cm", GutterShape.Semicircular, "Cobre", 0.15, 0.075, 0.0006, "#B87333"),
            G("Meia-cana PVC 125 mm", GutterShape.Semicircular, "PVC", 0.125, 0.07, 0.002, "#EDEDEA", 0.010, 0.03),
            G("Meia-cana PVC 170 mm", GutterShape.Semicircular, "PVC", 0.17, 0.09, 0.0025, "#EDEDEA", 0.012, 0.03),
            G("Retangular galvanizada 15×10", GutterShape.Retangular, "Aço galvanizado", 0.15, 0.10, 0.00065, "#B9BEC4"),
            G("Retangular galvanizada 20×12", GutterShape.Retangular, "Aço galvanizado", 0.20, 0.12, 0.00065, "#B9BEC4"),
            G("Quadrada galvanizada 12×12", GutterShape.Retangular, "Aço galvanizado", 0.12, 0.12, 0.00065, "#B9BEC4"),
            G("Retangular alumínio 15×10", GutterShape.Retangular, "Alumínio", 0.15, 0.10, 0.0007, "#D5D8DB"),
            G("Moldura (americana) alumínio branca 13 cm", GutterShape.Moldura, "Alumínio", 0.13, 0.10, 0.0007, "#ECECE8"),
            G("Moldura (americana) galvanizada 15 cm", GutterShape.Moldura, "Aço galvanizado", 0.15, 0.11, 0.00065, "#B9BEC4"),
            G("Trapezoidal PVC 120 mm", GutterShape.Trapezoidal, "PVC", 0.12, 0.085, 0.002, "#EDEDEA", 0.010, 0.03),
            G("Trapezoidal galvanizada 20×12", GutterShape.Trapezoidal, "Aço galvanizado", 0.20, 0.12, 0.00065, "#B9BEC4"),
            new GutterSpec { Name = "Platibanda (caixa) galvanizada 30×20", Shape = GutterShape.Platibanda, Material = "Aço galvanizado", WidthM = 0.30, DepthM = 0.20,
                ThicknessM = 0.00065, Color = "#B9BEC4", BeadM = 0, BackFlangeM = 0.20, WallFlangeM = 0.15, FrontDropM = 0 },
            new GutterSpec { Name = "Platibanda (caixa) galvanizada 40×25", Shape = GutterShape.Platibanda, Material = "Aço galvanizado", WidthM = 0.40, DepthM = 0.25,
                ThicknessM = 0.00065, Color = "#B9BEC4", BeadM = 0, BackFlangeM = 0.25, WallFlangeM = 0.15, FrontDropM = 0 },
            new GutterSpec { Name = "Platibanda (caixa) alumínio 30×20", Shape = GutterShape.Platibanda, Material = "Alumínio", WidthM = 0.30, DepthM = 0.20,
                ThicknessM = 0.0008, Color = "#D5D8DB", BeadM = 0, BackFlangeM = 0.20, WallFlangeM = 0.15, FrontDropM = 0 },
            new GutterSpec { Name = "Concreto/alvenaria impermeabilizada 30×20", Shape = GutterShape.Alvenaria, Material = "Concreto", WidthM = 0.30, DepthM = 0.20,
                ThicknessM = 0.07, Color = "#9C9A96", BeadM = 0, BackFlangeM = 0, FrontDropM = 0, Manning = 0.013 },
            new GutterSpec { Name = "Concreto/alvenaria impermeabilizada 40×25", Shape = GutterShape.Alvenaria, Material = "Concreto", WidthM = 0.40, DepthM = 0.25,
                ThicknessM = 0.08, Color = "#9C9A96", BeadM = 0, BackFlangeM = 0, FrontDropM = 0, Manning = 0.013 },
        });

        // condutores: PVC pluvial (branco/bege), chapa galvanizada, alumínio pintado e cobre; redondos e retangulares
        DownpipeSpec D(string n, string mat, double w, double d, string color, string line) => new()
        {
            Name = n, Material = mat, DiameterM = w, DepthM = d, Shape = d > 0 ? DownpipeShape.Retangular : DownpipeShape.Redondo, Color = color, Line = line
        };
        c.Downpipes.AddRange(new[]
        {
            D("Condutor PVC Ø75", "PVC", 0.075, 0, "#EDEDEA", "PVC pluvial DN75"),
            D("Condutor PVC Ø88 (pluvial)", "PVC", 0.088, 0, "#EDEDEA", "PVC pluvial Ø88 (linhas de calha de PVC)"),
            D("Condutor PVC Ø100", "PVC", 0.100, 0, "#EDEDEA", "PVC pluvial DN100"),
            D("Condutor PVC Ø150", "PVC", 0.150, 0, "#EDEDEA", "PVC pluvial DN150"),
            D("Condutor PVC retangular 10×6,5", "PVC", 0.100, 0.065, "#EDEDEA", "PVC pluvial retangular"),
            D("Condutor PVC quadrado 6,5×6,5", "PVC", 0.065, 0.065, "#EDEDEA", "PVC pluvial quadrado (calha moldura)"),
            D("Condutor galvanizado Ø75", "Aço galvanizado", 0.075, 0, "#B9BEC4", "Chapa galvanizada #26"),
            D("Condutor galvanizado Ø100", "Aço galvanizado", 0.100, 0, "#B9BEC4", "Chapa galvanizada #26"),
            D("Condutor galvanizado retangular 10×7", "Aço galvanizado", 0.100, 0.070, "#B9BEC4", "Chapa galvanizada #26"),
            D("Condutor alumínio retangular 10×7,5 (branco)", "Alumínio", 0.100, 0.075, "#ECECE8", "Alumínio pintado"),
            D("Condutor cobre Ø80", "Cobre", 0.080, 0, "#B87333", "Cobre"),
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

        void P(string k, string u, double v) => c.Prices.Add(new PriceItem { Key = k, Unit = u, Price = v });
        P("kg:AcoLaminado", "kg", 9.50); P("kg:AcoLeve", "kg", 11.00); P("m3:Madeira", "m³", 3200); P("kg:Aluminio", "kg", 38); P("kg:PVC", "kg", 20);
        foreach (var t in c.Tiles)
            P(t.Name, t.Unit, t.Family switch
            {
                TileFamily.Ceramica => t.UnitsPerM2 > 20 ? 2.40 : 3.10,
                TileFamily.Concreto => 3.50,
                TileFamily.Fibrocimento => 32 * t.LengthM,
                TileFamily.Metalica => 62,
                TileFamily.Sanduiche => 160,
                TileFamily.Plastico => t.Unit == "un" ? 95 : 85,
                TileFamily.Policarbonato => t.Unit == "un" ? 140 : 120,
                TileFamily.FibraDeVidro => 110,
                TileFamily.Polialuminio => 85,
                _ => 75
            });
        P("Cumeeira (peça)", "un", 9); P("Cumeeira metálica", "m", 45); P("Vidro laminado", "m²", 350); P("Policarbonato (domo)", "m²", 420); P("Espigão (peça)", "un", 9); P("Fixação de telha", "un", 0.8);
        foreach (var g in c.Gutters) P(g.Name, "m", g.Shape switch
        {
            GutterShape.Platibanda => g.WidthM > 0.35 ? 230 : 180,
            GutterShape.Alvenaria => g.WidthM > 0.35 ? 260 : 210,
            _ => g.Material switch { "PVC" => g.WidthM > 0.15 ? 75 : 60, "Alumínio" => 120, "Cobre" => 420, _ => g.WidthM > 0.15 ? 110 : 90 }
        });
        P("Condutor PVC Ø75", "m", 35); P("Condutor PVC Ø100", "m", 55); P("Condutor PVC Ø150", "m", 95); P("Condutor galvanizado Ø100", "m", 90);
        P("Condutor PVC Ø88 (pluvial)", "m", 48); P("Condutor PVC retangular 10×6,5", "m", 60); P("Condutor PVC quadrado 6,5×6,5", "m", 45);
        P("Condutor galvanizado Ø75", "m", 70); P("Condutor galvanizado retangular 10×7", "m", 95); P("Condutor alumínio retangular 10×7,5 (branco)", "m", 120); P("Condutor cobre Ø80", "m", 320);
        P("Suporte de calha", "un", 6); P("Tela de proteção de calha", "m", 18); P("Tirante de calha", "un", 9); P("Bocal de saída", "un", 25);
        P("Curva de condutor", "un", 18); P("Curva 45° de condutor", "un", 16); P("Joelho 60° de condutor", "un", 15); P("Joelho 90° de condutor", "un", 14);
        P("Luva de condutor", "un", 6); P("Caixa de areia", "un", 180); P("Contrarufo", "m", 45); P("Emenda de calha", "un", 12); P("Braçadeira de condutor", "un", 7); P("Extravasor", "un", 40);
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
        void L(string k, string u, double h, int st) => c.Labor.Add(new LaborRate { Key = k, Unit = u, HoursPerUnit = h, Stage = st });
        L("Apoios", "un", 0.5, 1); L("Frechal", "m", 0.15, 1);
        L("Tesoura", "m", 0.25, 2); L("Içamento de tesoura", "un", 0.8, 2);
        L("Terça", "m", 0.12, 3); L("Cumeeira estrutural", "m", 0.15, 3); L("Espigão/Rincão", "m", 0.25, 3); L("Tirante de terça", "m", 0.1, 3);
        L("Contraventamento", "m", 0.1, 4);
        L("Caibro", "m", 0.08, 5); L("Ripa", "m", 0.04, 5); L("Deck", "m²", 0.2, 5);
        L("Telhamento", "m²", 0.35, 6); L("Subcobertura", "m²", 0.05, 6); L("Isolante", "m²", 0.08, 6); L("Cumeeira de telha", "m", 0.3, 6);
        L("Calha", "m", 0.4, 7); L("Condutor", "m", 0.25, 7); L("Rufo", "m", 0.3, 7);
        L("Forro", "m²", 0.5, 8); L("Forro de beiral", "m²", 0.6, 8); L("Testeira", "m", 0.2, 8);
        L("Impermeabilização", "m²", 0.25, 6);
        L("Claraboia", "un", 4, 6); L("Passagem", "un", 1.5, 6);

        c.StockLengths["Madeira"] = new() { 2.5, 3, 3.5, 4, 4.5, 5, 5.5, 6 };
        c.StockLengths["AcoLaminado"] = new() { 6, 12 };
        c.StockLengths["AcoLeve"] = new() { 6 };
        c.StockLengths["Aluminio"] = new() { 6 };
        c.StockLengths["PVC"] = new() { 3, 6 };
        return c;
    }
}
