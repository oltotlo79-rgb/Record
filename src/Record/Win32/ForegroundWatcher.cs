using System;
using System.Windows.Forms;

namespace Record.Win32
{
    /// <summary>
    /// 前面ウィンドウの切り替えと、前面ウィンドウのタイトル変更を Windows からの通知で検知する。
    /// 定期的な走査はしない。タイトル変更の通知は前面ウィンドウのプロセスに限定して受け取り、
    /// 連続した変更は 500ms まとめてから通知する。UI スレッドで使う。
    /// </summary>
    internal sealed class ForegroundWatcher : IDisposable
    {
        private const int TitleDebounceMs = 500;

        private static readonly uint OwnProcessId = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;

        // ネイティブ側から呼ばれるデリゲートは GC されないようにフィールドで保持する
        private readonly NativeMethods.WinEventDelegate foregroundProc;
        private readonly NativeMethods.WinEventDelegate nameChangeProc;
        private readonly Timer debounce;

        private IntPtr foregroundHook = IntPtr.Zero;
        private IntPtr nameChangeHook = IntPtr.Zero;
        private uint nameChangePid;
        private IntPtr currentHwnd = IntPtr.Zero;
        private IntPtr lastReportedHwnd = IntPtr.Zero;
        private string lastReportedTitle;

        public ForegroundWatcher()
        {
            foregroundProc = OnForeground;
            nameChangeProc = OnNameChange;
            debounce = new Timer { Interval = TitleDebounceMs };
            debounce.Tick += (s, e) =>
            {
                debounce.Stop();
                Report(currentHwnd, DateTime.Now, false);
            };
        }

        /// <summary>前面ウィンドウ（またはそのタイトル）が変わった。引数はウィンドウと検知時刻。</summary>
        public event Action<IntPtr, DateTime> Changed;

        public void Start()
        {
            if (foregroundHook != IntPtr.Zero) return;
            foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, foregroundProc, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
            Report(NativeMethods.GetForegroundWindow(), DateTime.Now, true);
        }

        public void Stop()
        {
            debounce.Stop();
            if (foregroundHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(foregroundHook);
                foregroundHook = IntPtr.Zero;
            }
            UnhookNameChange();
        }

        /// <summary>次の通知を、同じウィンドウ・同じタイトルでも必ず出す（ロック解除・復帰の後など）。</summary>
        public void ForceReportCurrent()
        {
            Report(NativeMethods.GetForegroundWindow(), DateTime.Now, true);
        }

        public void Dispose()
        {
            Stop();
            debounce.Dispose();
        }

        private void OnForeground(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                debounce.Stop();
                Report(hwnd, DateTime.Now, false);
            }
            catch (Exception ex)
            {
                App.ErrorLog.Write("ForegroundWatcher.OnForeground", ex);
            }
        }

        private void OnNameChange(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (hwnd != currentHwnd || idObject != NativeMethods.OBJID_WINDOW || idChild != NativeMethods.CHILDID_SELF) return;
            debounce.Stop();
            debounce.Start();
        }

        private void Report(IntPtr hwnd, DateTime time, bool force)
        {
            if (hwnd == IntPtr.Zero) return;
            // 自分のウィンドウ（ポップアップやそのオーナー）は記録しない
            if (NativeMethods.GetWindowProcessId(hwnd) == OwnProcessId) return;
            currentHwnd = hwnd;
            RehookNameChange(hwnd);

            var title = NativeMethods.GetWindowTitle(hwnd);
            if (!force && hwnd == lastReportedHwnd && title == lastReportedTitle) return;
            lastReportedHwnd = hwnd;
            lastReportedTitle = title;
            Changed?.Invoke(hwnd, time);
        }

        private void RehookNameChange(IntPtr hwnd)
        {
            var pid = NativeMethods.GetWindowProcessId(hwnd);
            if (pid == 0 || (pid == nameChangePid && nameChangeHook != IntPtr.Zero)) return;
            UnhookNameChange();
            nameChangeHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_OBJECT_NAMECHANGE, NativeMethods.EVENT_OBJECT_NAMECHANGE,
                IntPtr.Zero, nameChangeProc, pid, 0, NativeMethods.WINEVENT_OUTOFCONTEXT);
            nameChangePid = pid;
        }

        private void UnhookNameChange()
        {
            if (nameChangeHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(nameChangeHook);
                nameChangeHook = IntPtr.Zero;
            }
            nameChangePid = 0;
        }
    }
}
