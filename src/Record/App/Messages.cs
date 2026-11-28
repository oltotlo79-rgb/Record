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

        // フックのデリゲートは GC されないようフィールドで保持する
        private static NativeMethods.HookProc hookProc;
        private static IntPtr hook = IntPtr.Zero;
        private static IntPtr targetMonitor = IntPtr.Zero;

        /// <summary>OK / キャンセルの確認。最前面に出す。OK なら true。</summary>
        public static bool Confirm(IntPtr owner, string text)
        {
            var previous = NativeMethods.GetForegroundWindow();
            var result = Show(owner, text,
                NativeMethods.MB_OKCANCEL | NativeMethods.MB_ICONQUESTION | NativeMethods.MB_TOPMOST | NativeMethods.MB_SETFOREGROUND);
            RestoreForeground(previous);
            return result == NativeMethods.IDOK;
        }

        public static void Warn(IntPtr owner, string text)
        {
            Show(owner, text,
                NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING | NativeMethods.MB_TOPMOST | NativeMethods.MB_SETFOREGROUND);
        }

        /// <summary>表示中のポップアップを前面に出す。</summary>
        public static void BringPopupToFront()
        {
            var hwnd = NativeMethods.FindWindow("#32770", AppInfo.AppName);
            if (hwnd != IntPtr.Zero) NativeMethods.SetForegroundWindow(hwnd);
        }

        /// <summary>
        /// メッセージボックスを、マウスカーソルがあるモニターの中央に表示する
        /// （複数モニターのとき、作業中の画面とは別の画面に出ないようにする）。
        /// </summary>
        private static int Show(IntPtr owner, string text, uint type)
        {
            NativeMethods.POINT cursor;
            targetMonitor = NativeMethods.GetCursorPos(out cursor)
                ? NativeMethods.MonitorFromPoint(cursor, NativeMethods.MONITOR_DEFAULTTONEAREST)
                : IntPtr.Zero;

            if (targetMonitor != IntPtr.Zero && hook == IntPtr.Zero)
            {
                hookProc = CenterOnTargetMonitor;
                hook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_CBT, hookProc, IntPtr.Zero, NativeMethods.GetCurrentThreadId());
            }
            try
            {
                return NativeMethods.MessageBox(owner, text, AppInfo.AppName, type);
            }
            finally
            {
                Unhook();
            }
        }

        private static IntPtr CenterOnTargetMonitor(int nCode, IntPtr wParam, IntPtr lParam)
        {
            var current = hook;
            if (nCode == NativeMethods.HCBT_ACTIVATE)
            {
                try
                {
                    if (NativeMethods.GetWindowClass(wParam) == "#32770")
                    {
                        CenterWindow(wParam, targetMonitor);
                        Unhook();
                    }
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("Messages.CenterOnTargetMonitor", ex);
                }
            }
            return NativeMethods.CallNextHookEx(current, nCode, wParam, lParam);
        }

        private static void CenterWindow(IntPtr hwnd, IntPtr monitor)
        {
            var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.MONITORINFO)) };
            NativeMethods.RECT rect;
            if (!NativeMethods.GetMonitorInfo(monitor, ref info) || !NativeMethods.GetWindowRect(hwnd, out rect)) return;
            var work = info.rcWork;
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            var x = work.Left + Math.Max(0, (work.Right - work.Left - width) / 2);
            var y = work.Top + Math.Max(0, (work.Bottom - work.Top - height) / 2);
            NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }

        private static void Unhook()
        {
            if (hook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
        }

        /// <summary>ポップアップを閉じた後、元の作業ウィンドウに戻す（非表示のオーナーに残さない）。</summary>
        private static void RestoreForeground(IntPtr previous)
        {
            if (previous == IntPtr.Zero || !NativeMethods.IsWindow(previous)) return;
            if (NativeMethods.GetWindowProcessId(previous) == (uint)System.Diagnostics.Process.GetCurrentProcess().Id) return;
            NativeMethods.SetForegroundWindow(previous);
        }
    }
}
