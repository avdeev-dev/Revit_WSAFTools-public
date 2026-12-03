using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace VKiPT.Utilities
{
    /// <summary>Ячейка с явным стилем.</summary>
    public sealed class XCell
    {
        public object Value; public int Style;
        public XCell(object value, int style) { Value = value; Style = style; }
    }

    public class XSheet
    {
        public string Name;
        public double[] Widths;
        public bool HeaderRow = true;     // первая строка — заголовок (жирный, заливка, фильтр, закрепление)
        public List<object[]> Rows = new List<object[]>();
        public void Add(params object[] cells) => Rows.Add(cells);
    }

    /// <summary>
    /// Минимальный писатель .xlsx (Office Open XML) без внешних зависимостей —
    /// чтобы не конфликтовать с версиями OpenXml/ClosedXML других плагинов в Revit.
    /// </summary>
    public static class XlsxWriter
    {
        public const int Default = 0, Header = 1, Int = 2, IntRed = 3, Bold = 4, Text = 5;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static void Save(string path, IList<XSheet> sheets)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                Put(zip, "[Content_Types].xml", ContentTypes(sheets.Count));
                Put(zip, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "</Relationships>");
                Put(zip, "xl/workbook.xml", Workbook(sheets));
                Put(zip, "xl/_rels/workbook.xml.rels", WorkbookRels(sheets.Count));
                Put(zip, "xl/styles.xml", Styles);
                for (int i = 0; i < sheets.Count; i++)
                    Put(zip, $"xl/worksheets/sheet{i + 1}.xml", Sheet(sheets[i]));
            }
        }

        static void Put(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                w.Write(content);
        }

        static string ContentTypes(int n)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (int i = 1; i <= n; i++)
                sb.Append($"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            sb.Append("</Types>");
            return sb.ToString();
        }

        static string Workbook(IList<XSheet> sheets)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                      "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
            for (int i = 0; i < sheets.Count; i++)
                sb.Append($"<sheet name=\"{Esc(SheetName(sheets[i].Name))}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
            sb.Append("</sheets><definedNames>");
            for (int i = 0; i < sheets.Count; i++)
            {
                var s = sheets[i];
                if (!s.HeaderRow || s.Rows.Count < 2) continue;
                sb.Append($"<definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"{i}\" hidden=\"1\">" +
                          $"{Esc("'" + SheetName(s.Name).Replace("'", "''") + "'")}!{FilterRef(s, true)}</definedName>");
            }
            sb.Append("</definedNames></workbook>");
            return sb.ToString().Replace("<definedNames></definedNames>", "");
        }

        static string WorkbookRels(int n)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 1; i <= n; i++)
                sb.Append($"<Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>");
            sb.Append($"<Relationship Id=\"rId{n + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        const string Styles =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<fonts count=\"3\">" +
            "<font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"11\"/><color rgb=\"FFC00000\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
            "</fonts>" +
            "<fills count=\"3\">" +
            "<fill><patternFill patternType=\"none\"/></fill>" +
            "<fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFD9E1F2\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
            "</fills>" +
            "<borders count=\"2\">" +
            "<border><left/><right/><top/><bottom/><diagonal/></border>" +
            "<border><left style=\"thin\"><color auto=\"1\"/></left><right style=\"thin\"><color auto=\"1\"/></right>" +
            "<top style=\"thin\"><color auto=\"1\"/></top><bottom style=\"thin\"><color auto=\"1\"/></bottom><diagonal/></border>" +
            "</borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"6\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\">" +
            "<alignment vertical=\"center\" wrapText=\"1\"/></xf>" +
            "<xf numFmtId=\"1\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"1\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment wrapText=\"1\" vertical=\"top\"/></xf>" +
            "</cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";

        static string Sheet(XSheet s)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                      "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");

            if (s.HeaderRow)
                sb.Append("<sheetViews><sheetView workbookViewId=\"0\">" +
                          "<pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/>" +
                          "</sheetView></sheetViews>");
            else
                sb.Append("<sheetViews><sheetView workbookViewId=\"0\"/></sheetViews>");

            if (s.Widths != null && s.Widths.Length > 0)
            {
                sb.Append("<cols>");
                for (int i = 0; i < s.Widths.Length; i++)
                    sb.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{s.Widths[i].ToString(Inv)}\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }

            sb.Append("<sheetData>");
            for (int r = 0; r < s.Rows.Count; r++)
            {
                sb.Append($"<row r=\"{r + 1}\">");
                object[] row = s.Rows[r];
                int defStyle = s.HeaderRow && r == 0 ? Header : Default;
                for (int c = 0; c < row.Length; c++)
                    Cell(sb, Col(c) + (r + 1), row[c], defStyle);
                sb.Append("</row>");
            }
            sb.Append("</sheetData>");

            if (s.HeaderRow && s.Rows.Count > 1)
                sb.Append($"<autoFilter ref=\"{FilterRef(s, false)}\"/>");

            sb.Append("</worksheet>");
            return sb.ToString();
        }

        static void Cell(StringBuilder sb, string r, object v, int style)
        {
            if (v is XCell xc) { v = xc.Value; style = xc.Style; }
            if (v == null) return;
            string st = style > 0 ? $" s=\"{style}\"" : "";

            if (v is double || v is float || v is int || v is long || v is decimal || v is short)
            {
                double d = Convert.ToDouble(v, Inv);
                if (double.IsNaN(d) || double.IsInfinity(d)) return;
                if (style == Default) st = $" s=\"{Int}\"";
                sb.Append($"<c r=\"{r}\"{st}><v>{d.ToString("R", Inv)}</v></c>");
            }
            else
            {
                sb.Append($"<c r=\"{r}\" t=\"inlineStr\"{st}><is><t xml:space=\"preserve\">{Esc(v.ToString())}</t></is></c>");
            }
        }

        static string FilterRef(XSheet s, bool absolute)
        {
            int cols = 1;
            foreach (var row in s.Rows) cols = Math.Max(cols, row.Length);
            string a = absolute ? "$" : "";
            return $"{a}A{a}1:{a}{Col(cols - 1)}{a}{s.Rows.Count}";
        }

        static string Col(int index)
        {
            string s = "";
            index++;
            while (index > 0)
            {
                int m = (index - 1) % 26;
                s = (char)('A' + m) + s;
                index = (index - 1) / 26;
            }
            return s;
        }

        static string SheetName(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in name ?? "Лист")
                if ("[]:*?/\\".IndexOf(ch) < 0) sb.Append(ch);
            string r = sb.ToString().Trim();
            if (r.Length == 0) r = "Лист";
            return r.Length > 31 ? r.Substring(0, 31) : r;
        }

        static string Esc(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default:
                        if (ch >= 0x20 || ch == '\t' || ch == '\n' || ch == '\r') sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
