using Record.Capture;
using Xunit;

namespace Record.Tests
{
    public class TitleParserTests
    {
        [Theory]
        [InlineData("見積.xlsx - Excel", "見積.xlsx")]
        [InlineData("見積.xlsx  [読み取り専用] - Excel", "見積.xlsx")]
        [InlineData("古い資料.doc [互換モード] - Word", "古い資料.doc")]
        [InlineData("提案 - コピー.pptx - PowerPoint", "提案 - コピー.pptx")]
        [InlineData("見積 - 保存済み - Excel", "見積")]
        [InlineData("操作記録_oltot_2026-11.xlsx  -  読み取り専用 - Excel", "操作記録_oltot_2026-11.xlsx")]
        [InlineData("古い資料.doc  -  互換モード - Word", "古い資料.doc")]
        [InlineData("Excel", "Excel")]
        [InlineData("", "(タイトルなし)")]
        public void Office_titles(string title, string expected)
        {
            Assert.Equal(expected, TitleParser.Office(title));
        }

        [Theory]
        [InlineData("資料.pdf - Adobe Acrobat Reader (64-bit)", "資料.pdf")]
        [InlineData("Adobe Acrobat Reader (64-bit)", "Adobe Acrobat Reader (64-bit)")]
        public void Pdf_titles(string title, string expected)
        {
            Assert.Equal(expected, TitleParser.Pdf(title));
        }

        [Theory]
        [InlineData("社内ポータル - Google Chrome", "社内ポータル - Google Chrome")]
        [InlineData("manual.pdf - 個人 - Microsoft Edge", "manual.pdf")]
        [InlineData("   ", "(タイトルなし)")]
        public void Browser_titles(string title, string expected)
        {
            Assert.Equal(expected, TitleParser.Browser(title));
        }

        [Theory]
        [InlineData("notepad.exe", "*memo.txt - メモ帳", "memo.txt", "")]
        [InlineData("notepad.exe", "memo.txt - Notepad", "memo.txt", "")]
        [InlineData("Code.exe", "● Program.cs - Record - Visual Studio Code", "Program.cs", "")]
        [InlineData("Code.exe", "Program.cs - Record - Visual Studio Code", "Program.cs", "")]
        [InlineData("sakura.exe", @"C:\work\a.txt - sakura 2.4.2.6", "a.txt", @"C:\work\a.txt")]
        [InlineData("sakura.exe", "a.txt (更新) - sakura 2.4.2.6", "a.txt", "")]
        [InlineData("notepad.exe", "", "(タイトルなし)", "")]
        public void Editor_titles(string process, string title, string expectedName, string expectedPath)
        {
            string name, path;
            TitleParser.Editor(process, title, out name, out path);
            Assert.Equal(expectedName, name);
            Assert.Equal(expectedPath, path);
        }

        [Theory]
        [InlineData("ドキュメント - エクスプローラー", "ドキュメント")]
        [InlineData("ダウンロード", "ダウンロード")]
        [InlineData("", "(タイトルなし)")]
        public void Explorer_titles(string title, string expected)
        {
            Assert.Equal(expected, TitleParser.Explorer(title));
        }

        [Theory]
        [InlineData("EXCEL.EXE", AppCategory.Office)]
        [InlineData("winword.exe", AppCategory.Office)]
        [InlineData("explorer.exe", AppCategory.Explorer)]
        [InlineData("AcroRd32.exe", AppCategory.Pdf)]
        [InlineData("Code.exe", AppCategory.Editor)]
        [InlineData("msedge.exe", AppCategory.Browser)]
        [InlineData("slack.exe", AppCategory.Other)]
        [InlineData("", AppCategory.Other)]
        public void Classify(string process, AppCategory expected)
        {
            Assert.Equal(expected, AppClassifier.Classify(process));
        }
    }
}
