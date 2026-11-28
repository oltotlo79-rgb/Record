using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Record.Win32
{
    /// <summary>
    /// すべてのモニター（最小化・別の仮想デスクトップを含む）に開いている、アプリのウィンドウを列挙する。
    /// タスクバーや Alt+Tab に出るウィンドウとほぼ同じ基準で選ぶ。
    /// </summary>
    internal static class WindowEnumerator
    {
        private static readonly uint OwnProcessId = (uint)Process.GetCurrentProcess().Id;

        private static readonly HashSet<string> ExcludedClasses = new HashSet<string>(StringComparer.Ordinal)
        {
            "Progman",                      // デスクトップ
            "WorkerW",                      // デスクトップ
            "Shell_TrayWnd",                // タスクバー
            "Shell_SecondaryTrayWnd",       // サブモニターのタスクバー
            "Windows.UI.Core.CoreWindow",   // 入力エクスペリエンスなどのシステム UI
        };

        public static List<IntPtr> GetAppWindows()
        {
            var result = new List<IntPtr>();
            NativeMethods.EnumWindows((hwnd, l) =>
            {
                try
                {
                    if (IsAppWindow(hwnd)) result.Add(hwnd);
                }
                catch (Exception)
                {
                    // 列挙中に閉じられたウィンドウなどは飛ばす
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        private static bool IsAppWindow(IntPtr hwnd)
        {
            if (!NativeMethods.IsWindowVisible(hwnd)) return false;
            if (NativeMethods.GetWindowProcessId(hwnd) == OwnProcessId) return false;
            return IsCandidate(
                NativeMethods.GetWindowExStyle(hwnd),
                NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero,
                NativeMethods.GetCloaked(hwnd),
                NativeMethods.GetWindowClass(hwnd),
                NativeMethods.GetWindowTitle(hwnd));
        }

        /// <summary>表示中のウィンドウが「アプリのウィンドウ」か（判定の本体。テスト用に分離）。</summary>
        public static bool IsCandidate(long exStyle, bool hasOwner, int cloaked, string className, string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return false;
            if (className != null && ExcludedClasses.Contains(className)) return false;

            var appWindow = (exStyle & NativeMethods.WS_EX_APPWINDOW) != 0;
            if (!appWindow)
            {
                if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return false;
                if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0) return false;
                if (hasOwner) return false;
            }

            // アプリ自身が隠しているもの（中断中のストアアプリなど）は除く。
            // 別の仮想デスクトップにあるもの（シェルによる非表示）は開いているので含める。
            if ((cloaked & (NativeMethods.DWM_CLOAKED_APP | NativeMethods.DWM_CLOAKED_INHERITED)) != 0) return false;
            return true;
        }
    }
}
