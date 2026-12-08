using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;
using Roofix.Core.Catalog;
using Roofix.Core.Generation;
using Roofix.Core.Quantities;

namespace Roofix.Core.Export;

/// <summary>Tabela genérica usada por todos os formatos.</summary>
public sealed class Sheet
{
    public string Name { get; set; }
    public List<string> Header { get; } = new();
    public List<List<object>> Rows { get; } = new();
    public Sheet(string name, params string[] header) { Name = name; Header.AddRange(header); }
    public void Add(params object[] cells) => Rows.Add(cells.ToList());
}

public static class Exporters
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ montagem das tabelas
    public static List<Sheet> BuildSheets(Takeoff t, string title)
    {
        var res = new List<Sheet>();
        var s0 = new Sheet("Resumo", "Indicador", "Valor");
        s0.Add("Projeto", title ?? "");
        s0.Add("Gerado em", DateTime.Now.ToString("dd/MM/yyyy HH:mm", Br));
        foreach (var kv in t.Summary) s0.Add(kv.Key, kv.Value);
        res.Add(s0);

        var s1 = new Sheet("Quantitativo", "Etapa", "Categoria", "Item", "Unidade", "Quantidade", "Massa (kg)", "Preço unitário", "Material", "Horas", "Mão de obra", "Total");
        foreach (var l in t.Lines)
            s1.Add(l.Stage, l.Category, l.Item, l.Unit, Math.Round(l.Qty, 3), Math.Round(l.MassKg, 2), Math.Round(l.UnitPrice, 2), Math.Round(l.MaterialCost, 2), Math.Round(l.LaborHours, 2), Math.Round(l.LaborCost, 2), Math.Round(l.Total, 2));
        s1.Add("", "", "TOTAL DIRETO", "", "", "", "", Math.Round(t.MaterialCost, 2), Math.Round(t.LaborHours, 2), Math.Round(t.LaborCost, 2), Math.Round(t.DirectCost, 2));
        if (t.BdiPct > 0) s1.Add("", "", $"TOTAL COM BDI ({t.BdiPct:0.#}%)", "", "", "", "", "", "", "", Math.Round(t.TotalCost, 2));
        res.Add(s1);

        var s2 = new Sheet("Romaneio", "Marca", "Função", "Perfil", "Descrição", "Comprimento (m)", "Quantidade", "Massa unit. (kg)", "Massa total (kg)", "Içamento", "Etapa");
        foreach (var p in t.Pieces)
            s2.Add(p.Mark, p.Role, p.Profile, p.Name, Math.Round(p.LengthM, 3), p.Count, Math.Round(p.UnitMassKg, 2), Math.Round(p.TotalMassKg, 2), p.Lifting, p.Stage);
        res.Add(s2);

        var s3 = new Sheet("Plano de corte", "Perfil", "Barra nº", "Barra comercial (m)", "Peças (m)", "Sobra (m)", "Emendas do perfil", "Perda do perfil (%)");
        foreach (var c in t.Cuts)
        {
            int i = 0;
            foreach (var b in c.Bars.OrderByDescending(b => b.StockLength))
            {
                i++;
                s3.Add(c.Profile, i, b.StockLength, string.Join(" + ", b.Pieces.Select(x => x.ToString("0.000", Br))), Math.Round(b.Waste(0.005), 3), i == 1 ? c.Splices : "", i == 1 ? Math.Round(c.WastePct, 1) : "");
            }
        }
        res.Add(s3);

        var s4 = new Sheet("Etapas", "Etapa", "Horas", "Dias", "Início (dia)", "Fim (dia)");
        foreach (var st in t.Stages) s4.Add(st.Name, Math.Round(st.Hours, 1), st.Days, st.StartDay, st.StartDay + st.Days);
        res.Add(s4);
        return res;
    }

    static string Fmt(object o, CultureInfo ci) => o switch
    {
        null => "",
        double d => d.ToString("0.###", ci),
        float f => f.ToString("0.###", ci),
        int i => i.ToString(ci),
        _ => o.ToString()
    };

    // ------------------------------------------------------------------ CSV (Excel pt-BR: ';' e vírgula decimal)
    public static void Csv(Sheet s, string path)
    {
        var sb = new StringBuilder();
        static string Q(string v) => v.IndexOfAny(new[] { ';', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        sb.AppendLine(string.Join(";", s.Header.Select(Q)));
        foreach (var r in s.Rows) sb.AppendLine(string.Join(";", r.Select(c => Q(Fmt(c, Br)))));
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public static List<string> CsvAll(IEnumerable<Sheet> sheets, string basePath)
    {
        var dir = Path.GetDirectoryName(basePath) ?? ".";
        var name = Path.GetFileNameWithoutExtension(basePath);
        var files = new List<string>();
        foreach (var s in sheets) { var f = Path.Combine(dir, $"{name} - {Safe(s.Name)}.csv"); Csv(s, f); files.Add(f); }
        return files;
    }

    static readonly char[] Invalid = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).Distinct().ToArray();
    static string Safe(string n) => string.Concat(n.Select(c => Invalid.Contains(c) || char.IsControl(c) ? '_' : c));

    // ------------------------------------------------------------------ XLSX (OpenXML mínimo, sem dependências)
    public static void Xlsx(IReadOnlyList<Sheet> sheets, string path)
    {
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void W(string name, string content)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var sw = new StreamWriter(e.Open(), new UTF8Encoding(false));
            sw.Write(content);
        }
        var ct = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        for (int i = 0; i < sheets.Count; i++)
            ct.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        ct.Append("</Types>");
        W("[Content_Types].xml", ct.ToString());
        W("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        var wb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
        var rels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < sheets.Count; i++)
        {
            var nm = new string((sheets[i].Name ?? $"Planilha{i + 1}").Where(c => !"[]:*?/\\".Contains(c)).ToArray());
            if (nm.Length > 31) nm = nm[..31];
            if (nm.Length == 0) nm = $"Planilha{i + 1}";
            while (!used.Add(nm)) nm = (nm.Length > 28 ? nm[..28] : nm) + i;
            wb.Append($"<sheet name=\"{SecurityElement.Escape(nm)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
            rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
        }
        wb.Append("</sheets></workbook>");
        rels.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
        W("xl/workbook.xml", wb.ToString());
        W("xl/_rels/workbook.xml.rels", rels.ToString());
        W("xl/styles.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<fonts count=\"2\"><font><sz val=\"10\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts>" +
            "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF8A3B12\"/><bgColor indexed=\"64\"/></patternFill></fill></fills>" +
            "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>" +
            "<xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>");
        for (int i = 0; i < sheets.Count; i++)
        {
            var s = sheets[i];
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
            for (int c = 0; c < s.Header.Count; c++)
            {
                var w = Math.Clamp(Math.Max(s.Header[c].Length, s.Rows.Select(r => c < r.Count ? Fmt(r[c], Inv).Length : 0).DefaultIfEmpty(0).Max()) + 2, 8, 60);
                sb.Append($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{w}\" customWidth=\"1\"/>");
            }
            sb.Append("</cols><sheetData>");
            void Row(int r, IList<object> cells, bool header)
            {
                sb.Append($"<row r=\"{r}\">");
                for (int c = 0; c < cells.Count; c++)
                {
                    var refc = Col(c) + r;
                    var v = cells[c];
                    if (!header && v is double or int or float)
                        sb.Append($"<c r=\"{refc}\"><v>{Convert.ToDouble(v, Inv).ToString("R", Inv)}</v></c>");
                    else
                        sb.Append($"<c r=\"{refc}\" t=\"inlineStr\"{(header ? " s=\"1\"" : "")}><is><t xml:space=\"preserve\">{SecurityElement.Escape(Fmt(v, Br))}</t></is></c>");
                }
                sb.Append("</row>");
            }
            Row(1, s.Header.Cast<object>().ToList(), true);
            for (int r = 0; r < s.Rows.Count; r++) Row(r + 2, s.Rows[r], false);
            sb.Append("</sheetData>");
            if (s.Rows.Count > 0) sb.Append($"<autoFilter ref=\"A1:{Col(s.Header.Count - 1)}{s.Rows.Count + 1}\"/>");
            sb.Append("</worksheet>");
            W($"xl/worksheets/sheet{i + 1}.xml", sb.ToString());
        }
    }

    static string Col(int c)
    {
        var s = "";
        c++;
        while (c > 0) { var m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; }
        return s;
    }

    // ------------------------------------------------------------------ PDF (texto/tabelas, Helvetica, WinAnsi)
    public static void Pdf(IReadOnlyList<Sheet> sheets, string title, string path)
    {
        const double W = 842, H = 595, M = 30; // A4 paisagem
        var pages = new List<StringBuilder>();
        StringBuilder cur = null; double y = 0;
        void NewPage()
        {
            cur = new StringBuilder(); pages.Add(cur); y = H - M;
            Text(cur, M, y, 13, true, $"Roofix — {title}"); y -= 8;
            cur.Append($"0.54 0.23 0.07 RG 1 w {M} {y:0.##} m {W - M} {y:0.##} l S 0 0 0 RG\n"); y -= 14;
        }
        NewPage();
        foreach (var s in sheets)
        {
            if (y < M + 80) NewPage();
            Text(cur, M, y, 11, true, s.Name); y -= 15;
            // larguras proporcionais ao conteúdo
            var n = s.Header.Count;
            var lens = Enumerable.Range(0, n).Select(c => (double)Math.Clamp(Math.Max(s.Header[c].Length, s.Rows.Select(r => c < r.Count ? Fmt(r[c], Br).Length : 0).DefaultIfEmpty(0).Max()), 4, 50)).ToArray();
            var tot = lens.Sum();
            var widths = lens.Select(l => l / tot * (W - 2 * M)).ToArray();
            double fs = Math.Clamp(7.5 * (W - 2 * M) / (tot * 4.6), 5.5, 8);
            void Header()
            {
                cur.Append($"0.93 0.88 0.84 rg {M} {y - 3:0.##} {W - 2 * M} {fs + 4:0.##} re f 0 g\n");
                double x = M;
                for (int c = 0; c < n; c++) { Text(cur, x + 2, y, fs, true, Clip(s.Header[c], widths[c], fs)); x += widths[c]; }
                y -= fs + 5;
            }
            Header();
            foreach (var r in s.Rows)
            {
                if (y < M + 10) { NewPage(); Text(cur, M, y, 9, true, s.Name + " (cont.)"); y -= 13; Header(); }
                double x = M;
                for (int c = 0; c < n && c < r.Count; c++) { Text(cur, x + 2, y, fs, false, Clip(Fmt(r[c], Br), widths[c], fs)); x += widths[c]; }
                y -= fs + 3;
            }
            y -= 12;
        }
        for (int i = 0; i < pages.Count; i++) Text(pages[i], W - M - 60, 15, 7, false, $"Página {i + 1} de {pages.Count}");

        // monta o arquivo
        var objs = new List<byte[]>();
        int fontR = 3, fontB = 4;
        var kids = string.Join(" ", Enumerable.Range(0, pages.Count).Select(i => $"{5 + i * 2} 0 R"));
        objs.Add(Latin("<< /Type /Catalog /Pages 2 0 R >>"));
        objs.Add(Latin($"<< /Type /Pages /Kids [{kids}] /Count {pages.Count} >>"));
        objs.Add(Latin("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
        objs.Add(Latin("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
        for (int i = 0; i < pages.Count; i++)
        {
            var content = WinAnsi(pages[i].ToString());
            objs.Add(Latin($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {W} {H}] /Resources << /Font << /F1 {fontR} 0 R /F2 {fontB} 0 R >> >> /Contents {6 + i * 2} 0 R >>"));
            var head = Latin($"<< /Length {content.Length} >>\nstream\n");
            var tail = Latin("\nendstream");
            objs.Add(head.Concat(content).Concat(tail).ToArray());
        }
        using var fs2 = File.Create(path);
        void Wr(byte[] b) => fs2.Write(b, 0, b.Length);
        Wr(Latin("%PDF-1.4\n%âãÏÓ\n"));
        var offsets = new List<long>();
        for (int i = 0; i < objs.Count; i++)
        {
            offsets.Add(fs2.Position);
            Wr(Latin($"{i + 1} 0 obj\n")); Wr(objs[i]); Wr(Latin("\nendobj\n"));
        }
        var xref = fs2.Position;
        var sbx = new StringBuilder($"xref\n0 {objs.Count + 1}\n0000000000 65535 f \n");
        foreach (var o in offsets) sbx.Append($"{o:0000000000} 00000 n \n");
        sbx.Append($"trailer\n<< /Size {objs.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        Wr(Latin(sbx.ToString()));
    }

    static string Clip(string s, double width, double fs)
    {
        var max = Math.Max(1, (int)(width / (fs * 0.5)));
        return s.Length <= max ? s : s[..Math.Max(1, max - 1)] + "…";
    }

    static void Text(StringBuilder sb, double x, double y, double size, bool bold, string text)
    {
        var esc = new StringBuilder();
        foreach (var ch in text ?? "")
        {
            if (ch is '(' or ')' or '\\') esc.Append('\\');
            esc.Append(ch);
        }
        sb.Append(string.Format(Inv, "BT /{0} {1:0.##} Tf {2:0.##} {3:0.##} Td ({4}) Tj ET\n", bold ? "F2" : "F1", size, x, y, esc));
    }

    static byte[] Latin(string s) => s.Select(c => (byte)(c <= 0xFF ? c : '?')).ToArray();

    /// <summary>Converte para WinAnsiEncoding (cp1252) sem depender de provedores de codificação.</summary>
    static byte[] WinAnsi(string s)
    {
        var b = new byte[s.Length];
        for (int i = 0; i < s.Length; i++)
        {
            var c = s[i];
            b[i] = c switch
            {
                '€' => 0x80, '‚' => 0x82, '„' => 0x84, '…' => 0x85, '–' => 0x96, '—' => 0x97, '‘' => 0x91, '’' => 0x92, '“' => 0x93, '”' => 0x94,
                '•' => 0x95, '™' => 0x99, 'Œ' => 0x8C, 'œ' => 0x9C, '×' => 0xD7,
                _ => c <= 0xFF ? (byte)c : (byte)'?'
            };
        }
        return b;
    }

    // ------------------------------------------------------------------ JSON
    public static void Json(Takeoff t, IEnumerable<GenElement> elements, string path)
    {
        var data = new
        {
            Gerado = DateTime.Now,
            Resumo = t.Summary,
            Itens = t.Lines,
            Romaneio = t.Pieces,
            Corte = t.Cuts.Select(c => new { c.Profile, c.Splices, c.WastePct, Barras = c.Bars.Select(b => new { b.StockLength, b.Pieces }) }),
            Etapas = t.Stages,
            Elementos = elements.Select(e => new
            {
                e.Key, e.Mark, e.Role, e.Category, e.Name, e.Profile, e.LengthM, e.MassKg, e.VolumeM3, e.AreaM2, e.Stage,
                Inicio = new[] { e.Start.X, e.Start.Y, e.Start.Z }, Fim = new[] { e.End.X, e.End.Y, e.End.Z }, e.Data
            })
        };
        File.WriteAllText(path, JsonSerializer.Serialize(data, new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }), new UTF8Encoding(false));
    }

    // ------------------------------------------------------------------ DSTV NC1 (peças de aço)
    public static int Dstv(IEnumerable<GenElement> elements, Catalog.Catalog cat, string steelGrade, string folder, string order = "ROOFIX")
    {
        Directory.CreateDirectory(folder);
        int n = 0;
        foreach (var g in elements.Where(e => e.Kind == ShapeKind.Member && !string.IsNullOrEmpty(e.Mark) && !string.IsNullOrEmpty(e.Profile)).GroupBy(e => e.Mark))
        {
            var e = g.First();
            var p = cat.Profile(e.Profile);
            if (p == null || !p.IsSteel) continue;
            var code = p.Shape switch
            {
                Catalog.ProfileShape.I => "I", Catalog.ProfileShape.U => "U", Catalog.ProfileShape.L => "L",
                Catalog.ProfileShape.TuboRetangular => "M", Catalog.ProfileShape.TuboRedondo => "RO", Catalog.ProfileShape.Barra => "RU",
                Catalog.ProfileShape.Retangular => "B", _ => "SO"
            };
            string F(double v) => v.ToString("0.00", Inv).PadLeft(10);
            var sb = new StringBuilder();
            sb.AppendLine("ST");
            sb.AppendLine("** Roofix - peça " + e.Mark);
            sb.AppendLine("  " + order);
            sb.AppendLine("  " + e.Mark);
            sb.AppendLine("  1");
            sb.AppendLine("  " + e.Mark);
            sb.AppendLine("  " + (steelGrade ?? "A36"));
            sb.AppendLine("  " + g.Count());
            sb.AppendLine("  " + e.Profile);
            sb.AppendLine("  " + code);
            var L = e.LengthM * 1000;
            sb.AppendLine(F(L));
            sb.AppendLine(F(L));
            sb.AppendLine(F(p.Depth * 1000));
            sb.AppendLine(F(p.Width * 1000));
            sb.AppendLine(F((p.Tf > 0 ? p.Tf : p.T) * 1000));
            sb.AppendLine(F(p.T * 1000));
            sb.AppendLine(F(0));
            sb.AppendLine(F(p.MassPerMeter(0)));
            sb.AppendLine(F(p.Section.Perimeter));
            // ângulos de corte de extremidade (alma/aba) a partir dos planos de corte
            double Angle(CutPlane c) => c == null ? 0 : Math.Round(Math.Acos(Math.Min(1, Math.Abs(c.Normal.Normalize().Dot(e.Direction)))) * 180 / Math.PI, 2);
            var c0 = e.Cuts.OrderBy(c => (c.Point - e.Start).Length).FirstOrDefault();
            var c1 = e.Cuts.OrderBy(c => (c.Point - e.End).Length).FirstOrDefault();
            sb.AppendLine(F(Angle(c0)));
            sb.AppendLine(F(Angle(c1)));
            sb.AppendLine(F(0));
            sb.AppendLine(F(0));
            sb.AppendLine("  Roofix");
            sb.AppendLine("EN");
            File.WriteAllText(Path.Combine(folder, Safe(e.Mark) + ".nc1"), sb.ToString(), Encoding.ASCII);
            n++;
        }
        return n;
    }

    /// <summary>Exporta tudo em uma pasta: XLSX, PDF, CSVs, JSON e (opcional) DSTV.</summary>
    public static List<string> ExportAll(Takeoff t, IReadOnlyList<GenElement> elements, Catalog.Catalog cat, string title, string folder, bool dstv, string steelGrade)
    {
        Directory.CreateDirectory(folder);
        var name = Safe(string.IsNullOrWhiteSpace(title) ? "Roofix" : title.Trim());
        if (name.Length > 80) name = name[..80].TrimEnd();
        var sheets = BuildSheets(t, title);
        var files = new List<string>();
        var x = Path.Combine(folder, name + ".xlsx"); Xlsx(sheets, x); files.Add(x);
        var p = Path.Combine(folder, name + ".pdf"); Pdf(sheets, title, p); files.Add(p);
        files.AddRange(CsvAll(sheets, Path.Combine(folder, name + ".csv")));
        var j = Path.Combine(folder, name + ".json"); Json(t, elements, j); files.Add(j);
        if (dstv)
        {
            var d = Path.Combine(folder, "DSTV");
            if (Dstv(elements, cat, steelGrade, d) > 0) files.AddRange(Directory.GetFiles(d, "*.nc1"));
        }
        return files;
    }
}
