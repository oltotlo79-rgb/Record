using System;
using Record.Win32;

namespace Record.App
{
    /// <summary>ポップアップの文言と表示。</summary>
    internal static class Messages
    {
        public const string StartConfirm =
            "操作記録を開始します。\n" +
            "このPCで開いたファイル・アプリと操作時間を記録し、デスクトップのExcelファイルに出力します。\n" +
            "（キーボードの入力内容や画面の内容は記録しません）\n\n" +
            "記録を開始しますか？";

        public const string StopConfirm = "記録をやめますか？";

        public const string PlacementError = "操作記録はデスクトップに置いてから起動してください。";

        /// <summary>OK / キャンセルの確認。最前面に出す。OK なら true。</summary>
        public static bool Confirm(IntPtr owner, string text)
        {
            var previous = NativeMethods.GetForegroundWindow();
            var result = NativeMethods.MessageBox(
                owner, text, AppInfo.AppName,
                NativeMethods.MB_OKCANCEL | NativeMethods.MB_ICONQUESTION | NativeMethods.MB_TOPMOST | NativeMethods.MB_SETFOREGROUND);
            RestoreForeground(previous);
            return result == NativeMethods.IDOK;
        }

        /// <summary>ポップアップを閉じた後、元の作業ウィンドウに戻す（非表示のオーナーに残さない）。</summary>
        private static void RestoreForeground(IntPtr previous)
        {
            if (previous == IntPtr.Zero || !NativeMethods.IsWindow(previous)) return;
            if (NativeMethods.GetWindowProcessId(previous) == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return;
            NativeMethods.SetForegroundWindow(previous);
        }

        public static void Warn(IntPtr owner, string text)
        {
            NativeMethods.MessageBox(
                owner, text, AppInfo.AppName,
                NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING | NativeMethods.MB_TOPMOST | NativeMethods.MB_SETFOREGROUND);
        }

        /// <summary>表示中のポップアップを前面に出す。</summary>
        public static void BringPopupToFront()
        {
            var hwnd = NativeMethods.FindWindow("#32770", AppInfo.AppName);
            if (hwnd != IntPtr.Zero) NativeMethods.SetForegroundWindow(hwnd);
        }
    }
}
