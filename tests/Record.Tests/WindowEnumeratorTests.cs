using Record.Win32;
using Xunit;

namespace Record.Tests
{
    public class WindowEnumeratorTests
    {
        private const long None = 0;
        private const long Tool = 0x80;
        private const long AppWindow = 0x40000;
        private const long NoActivate = 0x08000000;

        [Theory]
        // 通常のアプリのウィンドウ
        [InlineData(None, false, 0, "Chrome_WidgetWin_1", "社内ポータル - Google Chrome", true)]
        // 別の仮想デスクトップにある（シェルによる非表示）ものも開いているので含める
        [InlineData(None, false, 2, "CabinetWClass", "ドキュメント - エクスプローラー", true)]
        // ツールウィンドウでも「アプリのウィンドウ」指定があれば含める
        [InlineData(Tool | AppWindow, false, 0, "X", "ツール", true)]
        // タイトルなし
        [InlineData(None, false, 0, "X", "", false)]
        // ツールウィンドウ・アクティブにならないウィンドウ・持ち主のあるウィンドウ（ダイアログ等）は除く
        [InlineData(Tool, false, 0, "X", "パレット", false)]
        [InlineData(NoActivate, false, 0, "X", "通知", false)]
        [InlineData(None, true, 0, "#32770", "保存の確認", false)]
        // アプリ自身が隠しているもの（中断中のストアアプリ）は除く
        [InlineData(None, false, 1, "ApplicationFrameWindow", "設定", false)]
        [InlineData(None, false, 4, "X", "子", false)]
        // デスクトップ・タスクバー・システム UI は除く
        [InlineData(None, false, 0, "Progman", "Program Manager", false)]
        [InlineData(None, false, 2, "Windows.UI.Core.CoreWindow", "Windows 入力エクスペリエンス", false)]
        public void Is_candidate(long exStyle, bool hasOwner, int cloaked, string className, string title, bool expected)
        {
            Assert.Equal(expected, WindowEnumerator.IsCandidate(exStyle, hasOwner, cloaked, className, title));
        }
    }
}
