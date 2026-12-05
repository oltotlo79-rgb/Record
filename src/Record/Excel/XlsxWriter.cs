using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Record.Excel
{
    /// <summary>styles.xml に定義済みのセルスタイル（cellXfs の番号）。</summary>
    internal enum CellStyle
    {
        Default = 0,
        Title = 1,
        Header = 2,
        Time = 3,
        Duration = 4,
        DateTime = 5,
        Section = 6,
    }

    /// <summary>1セルの値。</summary>
    internal struct Cell
    {
        private Cell(string text, double? number, CellStyle style)
        {
            TextValue = text;
            NumberValue = number;
            Style = style;
        }

        public string TextValue { get; }

        public double? NumberValue { get; }

        public CellStyle Style { get; }

        public bool IsEmpty => TextValue == null && NumberValue == null && Style == CellStyle.Default;

        public static Cell Empty => new Cell(null, null, CellStyle.Default);

        public static Cell Text(string text, CellStyle style = CellStyle.Default) => new Cell(text ?? "", null, style);

        public static Cell Number(double value, CellStyle style = CellStyle.Default) => new Cell(null, value, style);
    }

    /// <summary>
    /// 生成済みのシート。worksheet パーツは作成時に圧縮して持つ
    /// （キャッシュした過去の日のシートは、書き出しのたびに圧縮し直さない。メモリも小さく済む）。
    /// </summary>
    internal sealed class XlsxSheet
    {
        public XlsxSheet(string name, string xml, string filterRef)
        {
            Name = name;
            Part = ZipPart.FromText(xml);
            FilterRef = filterRef;
        }

        public string Name { get; }

        /// <summary>worksheet パーツの XML 全体（圧縮から展開して返す）。</summary>
        public string Xml => Part.ReadText();

        /// <summary>圧縮済みの worksheet パーツ。</summary>
        public ZipPart Part { get; }

        /// <summary>オートフィルターの範囲（例: $A$10:$G$20）。なければ null。</summary>
        public string FilterRef { get; }
    }

    /// <summary>1枚のシートを組み立てる。</summary>
    internal sealed class WorksheetBuilder
    {
        private const int MaxCellText = 32767;

        private readonly string name;
        private readonly StringBuilder rows = new StringBuilder(4096);
        private double[] widths = new double[0];
        private int frozenRows;
        private int rowCount;
        private string filterRef;

        public WorksheetBuilder(string name)
        {
            this.name = name;
        }

        public int RowCount => rowCount;

        public void SetColumnWidths(params double[] columnWidths)
        {
            widths = columnWidths ?? new double[0];
        }

        public void FreezeTopRows(int count)
        {
            frozenRows = count;
        }

        /// <summary>行を追加し、その行番号（1始まり）を返す。</summary>
        public int AddRow(params Cell[] cells)
        {
            rowCount++;
            var r = rowCount;
            rows.Append("<row r=\"").Append(r).Append("\">");
            if (cells != null)
            {
                for (var i = 0; i < cells.Length; i++)
                {
                    var c = cells[i];
                    if (c.IsEmpty) continue;
                    var reference = ColumnName(i + 1) + r.ToString(CultureInfo.InvariantCulture);
                    rows.Append("<c r=\"").Append(reference).Append('"');
                    if (c.Style != CellStyle.Default) rows.Append(" s=\"").Append((int)c.Style).Append('"');
                    if (c.NumberValue.HasValue)
                    {
                        rows.Append("><v>").Append(c.NumberValue.Value.ToString("R", CultureInfo.InvariantCulture)).Append("</v></c>");
                    }
                    else if (c.TextValue != null)
                    {
                        var text = c.TextValue.Length > MaxCellText ? c.TextValue.Substring(0, MaxCellText) : c.TextValue;
                        rows.Append(" t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(XmlText.Escape(text)).Append("</t></is></c>");
                    }
                    else
                    {
                        rows.Append("/>");
                    }
                }
            }
            rows.Append("</row>");
            return r;
        }

        public void SetAutoFilter(int firstRow, int lastRow, int firstColumn, int lastColumn)
        {
            filterRef = "$" + ColumnName(firstColumn) + "$" + firstRow + ":$" + ColumnName(lastColumn) + "$" + Math.Max(firstRow, lastRow);
        }

        public XlsxSheet Build()
        {
            var sb = new StringBuilder(rows.Length + 1024);
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            sb.Append("<sheetViews><sheetView workbookViewId=\"0\">");
            if (frozenRows > 0)
            {
                var topLeft = "A" + (frozenRows + 1);
                sb.Append("<pane ySplit=\"").Append(frozenRows).Append("\" topLeftCell=\"").Append(topLeft).Append("\" activePane=\"bottomLeft\" state=\"frozen\"/>");
                sb.Append("<selection pane=\"bottomLeft\" activeCell=\"").Append(topLeft).Append("\" sqref=\"").Append(topLeft).Append("\"/>");
            }
            sb.Append("</sheetView></sheetViews>");
            sb.Append("<sheetFormatPr defaultRowHeight=\"18.75\"/>");
            if (widths.Length > 0)
            {
                sb.Append("<cols>");
                for (var i = 0; i < widths.Length; i++)
                {
                    sb.Append("<col min=\"").Append(i + 1).Append("\" max=\"").Append(i + 1).Append("\" width=\"")
                        .Append(widths[i].ToString(CultureInfo.InvariantCulture)).Append("\" customWidth=\"1\"/>");
                }
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>").Append(rows).Append("</sheetData>");
            if (filterRef != null)
            {
                sb.Append("<autoFilter ref=\"").Append(filterRef.Replace("$", "")).Append("\"/>");
            }
            sb.Append("</worksheet>");
            return new XlsxSheet(name, sb.ToString(), filterRef);
        }

        public static string ColumnName(int column)
        {
            var s = "";
            while (column > 0)
            {
                var m = (column - 1) % 26;
                s = (char)('A' + m) + s;
                column = (column - m) / 26;
            }
            return s;
        }
    }

    internal static class XmlText
    {
        /// <summary>XML の文字列として安全にする（XML で使えない制御文字は除く）。</summary>
        public static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 16);
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                switch (c)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default:
                        if (c == '\t' || c == '\n' || c == '\r')
                        {
                            sb.Append(c);
                        }
                        else if (c < 0x20 || c == 0xFFFE || c == 0xFFFF)
                        {
                            // XML 1.0 で使えない文字は捨てる
                        }
                        else if (char.IsHighSurrogate(c))
                        {
                            if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                            {
                                sb.Append(c).Append(s[i + 1]);
                                i++;
                            }
                        }
                        else if (char.IsLowSurrogate(c))
                        {
                            // 対になっていない下位サロゲートは捨てる
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.ToString();
        }
    }

    /// <summary>シートの集まりを .xlsx（Office Open XML）として書き出す。</summary>
    internal static class XlsxWriter
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static byte[] ToBytes(IList<XlsxSheet> sheets)
        {
            using (var ms = new MemoryStream())
            {
                Write(ms, sheets);
                return ms.ToArray();
            }
        }

        public static void Write(Stream output, IList<XlsxSheet> sheets)
        {
            if (sheets == null || sheets.Count == 0) throw new ArgumentException("シートが1枚以上必要です。", nameof(sheets));

            var entries = new List<KeyValuePair<string, ZipPart>>(sheets.Count + 5)
            {
                Entry("[Content_Types].xml", ZipPart.FromText(ContentTypes(sheets.Count))),
                Entry("_rels/.rels", RootRelsPart.Value),
                Entry("xl/workbook.xml", ZipPart.FromText(Workbook(sheets))),
                Entry("xl/_rels/workbook.xml.rels", ZipPart.FromText(WorkbookRels(sheets.Count))),
                Entry("xl/styles.xml", StylesPart.Value),
            };
            for (var i = 0; i < sheets.Count; i++)
            {
                entries.Add(Entry("xl/worksheets/sheet" + (i + 1) + ".xml", sheets[i].Part));
            }
            ZipPackage.Write(output, entries, DateTime.Now);
        }

        private static KeyValuePair<string, ZipPart> Entry(string name, ZipPart part) => new KeyValuePair<string, ZipPart>(name, part);

        private static readonly Lazy<ZipPart> RootRelsPart = new Lazy<ZipPart>(() => ZipPart.FromText(
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
            "</Relationships>"));

        private static readonly Lazy<ZipPart> StylesPart = new Lazy<ZipPart>(() => ZipPart.FromText(Styles));

        private static string ContentTypes(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (var i = 1; i <= sheetCount; i++)
            {
                sb.Append("<Override PartName=\"/xl/worksheets/sheet").Append(i)
                    .Append(".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            }
            sb.Append("</Types>");
            return sb.ToString();
        }

        private static string Workbook(IList<XlsxSheet> sheets)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">");
            // 最新の日（最後のシート）を開いたときに表示する
            sb.Append("<bookViews><workbookView activeTab=\"").Append(sheets.Count - 1).Append("\"/></bookViews>");
            sb.Append("<sheets>");
            for (var i = 0; i < sheets.Count; i++)
            {
                sb.Append("<sheet name=\"").Append(XmlText.Escape(sheets[i].Name)).Append("\" sheetId=\"").Append(i + 1)
                    .Append("\" r:id=\"rId").Append(i + 1).Append("\"/>");
            }
            sb.Append("</sheets>");

            var hasFilter = false;
            for (var i = 0; i < sheets.Count; i++) hasFilter |= sheets[i].FilterRef != null;
            if (hasFilter)
            {
                sb.Append("<definedNames>");
                for (var i = 0; i < sheets.Count; i++)
                {
                    if (sheets[i].FilterRef == null) continue;
                    sb.Append("<definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"").Append(i).Append("\" hidden=\"1\">")
                        .Append(XmlText.Escape("'" + sheets[i].Name.Replace("'", "''") + "'!" + sheets[i].FilterRef))
                        .Append("</definedName>");
                }
                sb.Append("</definedNames>");
            }
            sb.Append("</workbook>");
            return sb.ToString();
        }

        private static string WorkbookRels(int sheetCount)
        {
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            sb.Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (var i = 1; i <= sheetCount; i++)
            {
                sb.Append("<Relationship Id=\"rId").Append(i)
                    .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet")
                    .Append(i).Append(".xml\"/>");
            }
            sb.Append("<Relationship Id=\"rId").Append(sheetCount + 1)
                .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        private const string FontBody = "<sz val=\"11\"/><name val=\"游ゴシック\"/><family val=\"3\"/><charset val=\"128\"/>";

        private static readonly string Styles =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<numFmts count=\"3\">" +
            "<numFmt numFmtId=\"164\" formatCode=\"[hh]:mm:ss\"/>" +
            "<numFmt numFmtId=\"165\" formatCode=\"[h]:mm:ss\"/>" +
            "<numFmt numFmtId=\"166\" formatCode=\"yyyy/mm/dd hh:mm:ss\"/>" +
            "</numFmts>" +
            "<fonts count=\"4\">" +
            "<font>" + FontBody + "</font>" +
            "<font><b/><sz val=\"14\"/><name val=\"游ゴシック\"/><family val=\"3\"/><charset val=\"128\"/></font>" +
            "<font><b/>" + FontBody + "</font>" +
            "<font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"游ゴシック\"/><family val=\"3\"/><charset val=\"128\"/></font>" +
            "</fonts>" +
            "<fills count=\"3\">" +
            "<fill><patternFill patternType=\"none\"/></fill>" +
            "<fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF2F4F6F\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
            "</fills>" +
            "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"7\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>" +
            "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"166\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "</cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";
    }
}
