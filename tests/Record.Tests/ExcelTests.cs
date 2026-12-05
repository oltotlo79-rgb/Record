using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Record.Core;
using Record.Excel;
using Xunit;

namespace Record.Tests
{
    public sealed class ExcelTests : IDisposable
    {
        private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly DateTime D = new DateTime(2026, 11, 28);

        private readonly string dir;

        public ExcelTests()
        {
            dir = Path.Combine(Path.GetTempPath(), "RecordTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        public void Dispose()
        {
            foreach (var f in Directory.GetFiles(dir)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(dir, true);
        }

        private static DayReport SampleReport()
        {
            var r = new DayReport(D);
            r.Files.Add(new FileRow
            {
                App = "Microsoft Excel", Name = "見積<&>.xlsx", Path = @"C:\work\見積<&>.xlsx",
                Start = D.AddHours(9), End = D.AddHours(17), IsOpen = false,
                OpenDuration = TimeSpan.FromHours(8), Active = TimeSpan.FromMinutes(135),
            });
            r.Files.Add(new FileRow
            {
                App = "Google Chrome", Name = "ポータル\u0001", Path = "",
                Start = D.AddHours(10), End = D.AddHours(11), IsOpen = true,
                OpenDuration = TimeSpan.FromHours(1), Active = TimeSpan.FromMinutes(5),
            });
            r.Timeline.Add(new TimelineRow { Start = D.AddHours(9), End = D.AddHours(9), IsPoint = true, Kind = "記録開始", App = "", Name = "", Path = "" });
            r.Timeline.Add(new TimelineRow { Start = D.AddHours(9), End = D.AddDays(1), Kind = "アクティブ", App = "Microsoft Excel", Name = "見積.xlsx", Path = @"C:\work\見積.xlsx" });
            return r;
        }

        private static Dictionary<string, string> ReadZip(byte[] bytes)
        {
            var result = new Dictionary<string, string>();
            using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            {
                foreach (var e in zip.Entries)
                {
                    using (var r = new StreamReader(e.Open()))
                    {
                        result[e.FullName] = r.ReadToEnd();
                    }
                }
            }
            return result;
        }

        [Fact]
        public void Workbook_contains_required_parts_and_well_formed_xml()
        {
            var sheet = DaySheetRenderer.Render(SampleReport(), "yamada", "PC-01", D.AddHours(17));
            var parts = ReadZip(XlsxWriter.ToBytes(new[] { sheet }));

            Assert.Contains("[Content_Types].xml", parts.Keys);
            Assert.Contains("_rels/.rels", parts.Keys);
            Assert.Contains("xl/workbook.xml", parts.Keys);
            Assert.Contains("xl/_rels/workbook.xml.rels", parts.Keys);
            Assert.Contains("xl/styles.xml", parts.Keys);
            Assert.Contains("xl/worksheets/sheet1.xml", parts.Keys);
            foreach (var p in parts.Values) XDocument.Parse(p);

            var wb = XDocument.Parse(parts["xl/workbook.xml"]);
            Assert.Equal("2026-11-28", wb.Descendants(Main + "sheet").Single().Attribute("name").Value);
            Assert.Contains("_xlnm._FilterDatabase", parts["xl/workbook.xml"]);
        }

        [Fact]
        public void Sheet_has_header_rows_values_and_styles()
        {
            var sheet = DaySheetRenderer.Render(SampleReport(), "yamada", "PC-01", D.AddHours(17));
            var x = XDocument.Parse(sheet.Xml);
            var texts = x.Descendants(Main + "t").Select(t => t.Value).ToList();

            Assert.StartsWith("操作記録　2026-11-28（土）", texts[0]);
            Assert.Contains("ユーザー名：yamada", texts[1]);
            Assert.Contains("PC名：PC-01", texts[1]);
            Assert.Contains("見積<&>.xlsx", texts);
            Assert.Contains("ポータル", texts);
            Assert.Contains("（開いている）", texts);
            Assert.Contains("記録開始", texts);

            var a6 = x.Descendants(Main + "c").Single(c => (string)c.Attribute("r") == "A6");
            Assert.Equal("3", (string)a6.Attribute("s"));
            Assert.Equal(9.0 / 24, double.Parse(a6.Element(Main + "v").Value, System.Globalization.CultureInfo.InvariantCulture), 9);

            // 24:00 は 1.0
            var lastRow = x.Descendants(Main + "row").Last();
            var end = lastRow.Elements(Main + "c").Single(c => ((string)c.Attribute("r")).StartsWith("B"));
            Assert.Equal("1", end.Element(Main + "v").Value);

            Assert.NotNull(x.Descendants(Main + "pane").SingleOrDefault());
            Assert.NotNull(x.Descendants(Main + "autoFilter").SingleOrDefault());
        }

        [Fact]
        public void Column_names()
        {
            Assert.Equal("A", WorksheetBuilder.ColumnName(1));
            Assert.Equal("Z", WorksheetBuilder.ColumnName(26));
            Assert.Equal("AA", WorksheetBuilder.ColumnName(27));
        }

        [Fact]
        public void File_name_is_sanitized_and_monthly()
        {
            var ex = new WorkbookExporter(dir, "ya:ma*da");
            Assert.Equal(Path.Combine(dir, "操作記録_ya_ma_da_2026-11.xlsx"), ex.GetPath(2026, 11));
        }

        [Fact]
        public void New_file_is_created_read_only_and_can_be_updated()
        {
            var ex = new WorkbookExporter(dir, "u");
            var path = ex.GetPath(2026, 11);
            var sheet = DaySheetRenderer.Render(SampleReport(), "u", "pc", D);

            Assert.True(ex.Write(path, new[] { sheet }));
            Assert.True((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);
            Assert.True((File.GetAttributes(path) & FileAttributes.Hidden) == 0);
            // 書き込みのたびに検索の索引づけが中身を読み直さないよう、内容のインデックスの対象外にする
            Assert.True((File.GetAttributes(path) & FileAttributes.NotContentIndexed) != 0);

            Assert.True(ex.Write(path, new[] { sheet, sheet }.Select((s, i) => new XlsxSheet("S" + i, s.Xml, s.FilterRef)).ToList()));
            Assert.True((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);
            Assert.Equal(2, ReadZip(File.ReadAllBytes(path)).Keys.Count(k => k.StartsWith("xl/worksheets/")));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }

        [Fact]
        public void Locked_file_returns_false_and_keeps_original()
        {
            var ex = new WorkbookExporter(dir, "u");
            var path = ex.GetPath(2026, 11);
            var sheet = DaySheetRenderer.Render(SampleReport(), "u", "pc", D);
            Assert.True(ex.Write(path, new[] { sheet }));
            var original = File.ReadAllBytes(path);

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.False(ex.Write(path, new[] { new XlsxSheet("other", sheet.Xml, null) }));
            }

            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.True((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0);
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }

        [Fact]
        public void File_opened_with_shared_write_is_overwritten_in_place()
        {
            var ex = new WorkbookExporter(dir, "u");
            var path = ex.GetPath(2026, 11);
            var sheet = DaySheetRenderer.Render(SampleReport(), "u", "pc", D);
            Assert.True(ex.Write(path, new[] { sheet }));

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                Assert.True(ex.Write(path, new[] { new XlsxSheet("other", sheet.Xml, null) }));
            }
            Assert.Contains("other", ReadZip(File.ReadAllBytes(path))["xl/workbook.xml"]);
        }

        [Fact]
        public void Export_service_writes_current_month_from_tracker()
        {
            var tracker = new Tracker();
            tracker.Apply(RecordEvent.Simple(D.AddHours(9), EventType.Start));
            tracker.Apply(RecordEvent.Foreground(D.AddHours(9), ItemInfo.Create("App", "a.xlsx", @"C:\a.xlsx")));

            var ex = new WorkbookExporter(dir, "u");
            var service = new ExportService(tracker, ex, "u", "pc");
            Assert.True(service.Export(D.AddHours(10), true));

            var parts = ReadZip(File.ReadAllBytes(ex.GetPath(2026, 11)));
            Assert.Contains("a.xlsx", parts["xl/worksheets/sheet1.xml"]);
        }

        [Fact]
        public void Export_service_skips_unchanged_past_months_after_mark_all_exported()
        {
            var tracker = new Tracker();
            var oct = new DateTime(2026, 10, 15, 9, 0, 0);
            tracker.Apply(RecordEvent.Simple(oct, EventType.Start));
            tracker.Apply(RecordEvent.Foreground(oct, ItemInfo.Create("App", "a.xlsx", @"C:\a.xlsx")));
            tracker.Apply(RecordEvent.Stop(oct.AddHours(1), StopReason.User));

            var ex = new WorkbookExporter(dir, "u");
            var service = new ExportService(tracker, ex, "u", "pc");
            service.MarkAllExported();
            tracker.Apply(RecordEvent.Simple(D.AddHours(9), EventType.Start));
            tracker.Apply(RecordEvent.Foreground(D.AddHours(9), ItemInfo.Create("App", "b.xlsx", @"C:\b.xlsx")));
            Assert.True(service.Export(D.AddHours(10), true));

            Assert.True(File.Exists(ex.GetPath(2026, 11)));
            // 10月は「記録停止」区間の分だけ変わるので書かれる（10/15〜10/31 は記録停止のみ → 10/15 のみシート）
            var octParts = ReadZip(File.ReadAllBytes(ex.GetPath(2026, 10)));
            Assert.Single(octParts.Keys, k => k.StartsWith("xl/worksheets/"));
        }
    }
}
