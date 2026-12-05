using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Record.Excel;
using Xunit;

namespace Record.Tests
{
    public class ZipPackageTests
    {
        [Fact]
        public void Crc32_matches_standard_check_value()
        {
            Assert.Equal(0xCBF43926u, Crc32.Compute(Encoding.ASCII.GetBytes("123456789")));
            Assert.Equal(0u, Crc32.Compute(new byte[0]));
        }

        [Fact]
        public void Written_zip_is_readable_and_parts_can_be_reused()
        {
            var big = new StringBuilder();
            for (var i = 0; i < 5000; i++) big.Append("<row r=\"").Append(i).Append("\">見積.xlsx</row>");
            var bigPart = ZipPart.FromText(big.ToString());
            var entries = new List<KeyValuePair<string, ZipPart>>
            {
                new KeyValuePair<string, ZipPart>("a.xml", ZipPart.FromText("<a>あいう</a>")),
                new KeyValuePair<string, ZipPart>("dir/big.xml", bigPart),
                new KeyValuePair<string, ZipPart>("empty.txt", ZipPart.FromText("")),
                new KeyValuePair<string, ZipPart>("日本語.txt", ZipPart.FromText("x")),
            };

            // 同じ圧縮済みパーツを2回の書き出しで使い回す
            for (var round = 0; round < 2; round++)
            {
                var ms = new MemoryStream();
                ZipPackage.Write(ms, entries, new DateTime(2026, 12, 5, 13, 45, 31));
                using (var zip = new ZipArchive(new MemoryStream(ms.ToArray()), ZipArchiveMode.Read))
                {
                    Assert.Equal(4, zip.Entries.Count);
                    Assert.Equal("<a>あいう</a>", Read(zip.GetEntry("a.xml")));
                    Assert.Equal(big.ToString(), Read(zip.GetEntry("dir/big.xml")));
                    Assert.Equal("", Read(zip.GetEntry("empty.txt")));
                    Assert.Equal("x", Read(zip.GetEntry("日本語.txt")));
                    var e = zip.GetEntry("dir/big.xml");
                    Assert.True(e.CompressedLength < e.Length / 5);
                    Assert.Equal(new DateTime(2026, 12, 5, 13, 45, 30), e.LastWriteTime.DateTime);
                }
            }
            Assert.Equal(big.ToString(), bigPart.ReadText());
        }

        private static string Read(ZipArchiveEntry e)
        {
            using (var r = new StreamReader(e.Open(), Encoding.UTF8))
            {
                return r.ReadToEnd();
            }
        }
    }

    public class ExportScheduleTests
    {
        private static readonly DateTime T = new DateTime(2026, 12, 5, 10, 0, 0);

        [Fact]
        public void First_write_happens_immediately()
        {
            Assert.True(ExportSchedule.ShouldWrite(T, DateTime.MinValue, T.AddSeconds(-1)));
        }

        [Fact]
        public void Waits_five_minutes_between_writes()
        {
            Assert.False(ExportSchedule.ShouldWrite(T.AddMinutes(1), T, T.AddMinutes(1)));
            Assert.False(ExportSchedule.ShouldWrite(T.AddMinutes(4).AddSeconds(59), T, T.AddMinutes(4)));
            Assert.True(ExportSchedule.ShouldWrite(T.AddMinutes(5), T, T.AddMinutes(4)));
        }

        [Fact]
        public void Does_not_write_while_away_and_writes_once_input_resumes()
        {
            // 前回の書き込み以降に操作がない（離席・ロック中）
            Assert.False(ExportSchedule.ShouldWrite(T.AddMinutes(30), T, T.AddMinutes(-1)));
            // 操作が戻った
            Assert.True(ExportSchedule.ShouldWrite(T.AddMinutes(31), T, T.AddMinutes(30).AddSeconds(40)));
        }

        [Fact]
        public void Writes_when_clock_was_set_back()
        {
            Assert.True(ExportSchedule.ShouldWrite(T.AddHours(-1), T, T.AddHours(-1)));
        }
    }
}
