using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Record.Capture;
using Record.Core;
using Record.Excel;
using Record.Storage;
using Record.Win32;

namespace Record.App
{
    /// <summary>
    /// アプリ本体。UI スレッドで通知を受け、イベントをパイプラインへ流す。
    /// Tracker・ジャーナル・Excel 出力・ファイル特定はパイプラインのスレッドだけで扱う。
    /// </summary>
    internal sealed class RecorderApp : ApplicationContext
    {
        private const int MinuteMs = 60 * 1000;
        private const int UserStopTimeoutMs = 10000;
        private const int SessionEndTimeoutMs = 3000;
        private const int SuspendFlushTimeoutMs = 1500;

        private readonly HiddenWindow window;

        // UI スレッド
        private SynchronizationContext ui;
        private TrayIcon tray;
        private ForegroundWatcher foreground;
        private IdleMonitor idleMonitor;
        private System.Windows.Forms.Timer minuteTimer;
        private State state = State.NotStarted;
        private bool stopConfirmShowing;
        private bool knownSleeping;

        // パイプラインのスレッド
        private EventPipeline pipeline;
        private ComExecutor com;
        private WindowResolver resolver;
        private OpenItemMonitor openItems;
        private JournalStore journal;
        private Tracker tracker;
        private ExportService export;
        private DateTime prunedMonth;
        private bool exportFailing;
        private DateTime lastExcelWrite = DateTime.MinValue;

        public RecorderApp()
        {
            window = new HiddenWindow();
            window.StopRequested += (s, e) => OnStopRequested();
            window.SessionEnding += (s, logoff) => OnSessionEnding(logoff);
        }

        private enum State
        {
            NotStarted,
            Confirming,
            Recording,
            Stopped,
        }

        /// <summary>開始確認を表示し、OK なら記録を始める。キャンセルなら false。</summary>
        public bool ConfirmAndStart()
        {
            state = State.Confirming;
            var ok = Messages.Confirm(window.Handle, Messages.StartConfirm);
            if (!ok || state != State.Confirming)
            {
                state = State.Stopped;
                return false;
            }
            StartRecording();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                minuteTimer?.Dispose();
                foreground?.Dispose();
                idleMonitor?.Dispose();
                tray?.Dispose();
                window.Dispose();
            }
            base.Dispose(disposing);
        }

        // ================= 開始・停止（UI スレッド） =================

        private void StartRecording()
        {
            var now = DateTime.Now;
            ui = new WindowsFormsSynchronizationContext();

            pipeline = new EventPipeline(ex => ErrorLog.Write("Pipeline", ex));
            com = new ComExecutor();
            var officeProbe = new OfficeProbe(com);
            var appNames = new AppNameResolver(com);
            resolver = new WindowResolver(officeProbe, new ExplorerProbe(com), appNames);
            openItems = new OpenItemMonitor(officeProbe, appNames, resolver);
            pipeline.Post(() => InitializeStore(now));

            tray = new TrayIcon();
            tray.StopRequested += (s, e) => OnStopRequested();
            tray.OpenFileRequested += (s, e) => OnOpenFileRequested();
            tray.Show(now);

            window.Suspending += (s, e) => OnSuspending();
            window.Resumed += (s, e) => OnResumed();
            window.Locked += (s, e) => Emit(EventType.Lock);
            window.Unlocked += (s, e) => { Emit(EventType.Unlock); idleMonitor.Reset(); };
            window.SwitchedOut += (s, e) => Emit(EventType.SwitchOut);
            window.SwitchedIn += (s, e) => { Emit(EventType.SwitchIn); idleMonitor.Reset(); };
            window.LidChanged += (s, open) => Emit(open ? EventType.LidOpen : EventType.LidClose);
            window.RegisterNotifications();

            idleMonitor = new IdleMonitor();
            idleMonitor.IdleStarted += t => Emit(RecordEvent.Simple(t, EventType.Idle));
            idleMonitor.InputResumed += t => Emit(RecordEvent.Simple(t, EventType.Busy));
            idleMonitor.SleepGapDetected += OnSleepGap;
            idleMonitor.Start();

            minuteTimer = new System.Windows.Forms.Timer { Interval = MinuteMs };
            minuteTimer.Tick += (s, e) => pipeline.Post(MinuteJob);
            minuteTimer.Start();

            state = State.Recording;

            foreground = new ForegroundWatcher();
            foreground.Changed += OnForegroundChanged;
            foreground.Start();
        }

        private void Stop(StopReason reason, int timeoutMs)
        {
            if (state != State.Recording) return;
            state = State.Stopped;

            minuteTimer.Stop();
            foreground.Stop();
            idleMonitor.Stop();
            window.UnregisterNotifications();
            tray.Hide();

            var now = DateTime.Now;
            pipeline.Post(() =>
            {
                Apply(RecordEvent.Stop(now, reason));
                journal.FlushToDisk();
                openItems.Clear();
                Export(now, true);
                journal.Dispose();
            });
            if (!pipeline.Flush(timeoutMs))
            {
                ErrorLog.Write("停止処理が時間内に終わりませんでした（" + reason + "）");
            }
            pipeline.Dispose();
            com.Dispose();
            ExitThread();
        }

        private void OnStopRequested()
        {
            if (state == State.Confirming)
            {
                Messages.BringPopupToFront();
                return;
            }
            if (state != State.Recording) return;
            if (stopConfirmShowing)
            {
                Messages.BringPopupToFront();
                return;
            }

            stopConfirmShowing = true;
            bool ok;
            try
            {
                ok = Messages.Confirm(window.Handle, Messages.StopConfirm);
            }
            finally
            {
                stopConfirmShowing = false;
            }
            if (ok) Stop(StopReason.User, UserStopTimeoutMs);
        }

        private void OnSessionEnding(bool logoff)
        {
            if (state == State.Recording)
            {
                Stop(logoff ? StopReason.Logoff : StopReason.Shutdown, SessionEndTimeoutMs);
            }
            else
            {
                state = State.Stopped;
            }
        }

        // ================= 通知（UI スレッド） =================

        private void OnForegroundChanged(IntPtr hwnd, DateTime time)
        {
            if (state != State.Recording) return;
            var snapshot = WindowSnapshot.Capture(hwnd, time);
            pipeline.Post(() =>
            {
                var resolved = resolver.Resolve(snapshot);
                openItems.OnForeground(resolved);
                Apply(RecordEvent.Foreground(snapshot.Time, resolved.Item));
            });
        }

        private void OnSuspending()
        {
            if (state != State.Recording) return;
            knownSleeping = true;
            idleMonitor.Pause();
            var now = DateTime.Now;
            pipeline.Post(() =>
            {
                Apply(RecordEvent.Simple(now, EventType.Sleep));
                journal.FlushToDisk();
            });
            pipeline.Flush(SuspendFlushTimeoutMs);
        }

        private void OnResumed()
        {
            if (state != State.Recording) return;
            knownSleeping = false;
            Emit(EventType.Resume);
            idleMonitor.Reset();
        }

        private void OnSleepGap(DateTime from, DateTime to)
        {
            if (state != State.Recording || knownSleeping) return;
            Emit(RecordEvent.Simple(from, EventType.Sleep));
            Emit(RecordEvent.Simple(to, EventType.Resume));
        }

        private void OnOpenFileRequested()
        {
            if (state != State.Recording) return;
            pipeline.Post(() =>
            {
                var now = DateTime.Now;
                // Excel の書き込みは5分ごとなので、開く前に最新の内容を書き出す
                Export(now, true);
                var path = export.CurrentMonthPath(now);
                if (File.Exists(path))
                {
                    ui.Post(_ => OpenFile(path), null);
                }
            });
        }

        private static void OpenFile(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ErrorLog.Write("OpenFile", ex);
            }
        }

        private void Emit(EventType type)
        {
            Emit(RecordEvent.Simple(DateTime.Now, type));
        }

        private void Emit(RecordEvent e)
        {
            if (state != State.Recording) return;
            pipeline.Post(() => Apply(e));
        }

        // ================= パイプラインのスレッド =================

        private void InitializeStore(DateTime now)
        {
            journal = new JournalStore(AppInfo.JournalDirectory);
            journal.DeleteOlderThan(now.Date.AddMonths(-13));

            tracker = new Tracker();
            var firstOfPreviousMonth = FirstOfMonth(now).AddMonths(-1);
            foreach (var e in journal.ReadFrom(firstOfPreviousMonth.AddDays(-31)))
            {
                tracker.Apply(e);
            }
            tracker.Prune(firstOfPreviousMonth);
            prunedMonth = FirstOfMonth(now);

            var exporter = new WorkbookExporter(AppInfo.OutputDirectory, AppInfo.UserName);
            export = new ExportService(tracker, exporter, AppInfo.UserName, AppInfo.MachineName);
            export.MarkAllExported();

            Apply(RecordEvent.Simple(now, EventType.Start));
            journal.FlushToDisk();

            // 記録開始の時点で全モニターに開いているウィンドウ・Office 文書を、開始時刻から「開いていた」として記録する
            foreach (var e in openItems.Check(now))
            {
                Apply(e);
            }
            Export(now, true);
        }

        private void Apply(RecordEvent e)
        {
            journal.Append(e, DateTime.Now);
            tracker.Apply(e);
        }

        private void MinuteJob()
        {
            if (!tracker.IsRecording) return;
            var now = DateTime.Now;
            Apply(RecordEvent.Simple(now, EventType.Heartbeat));
            foreach (var e in openItems.Check(now))
            {
                Apply(e);
            }

            var month = FirstOfMonth(now);
            if (month != prunedMonth)
            {
                tracker.Prune(month.AddMonths(-1));
                prunedMonth = month;
            }

            journal.FlushToDisk();

            var lastInput = now - TimeSpan.FromMilliseconds(NativeMethods.GetIdleMilliseconds());
            if (ExportSchedule.ShouldWrite(now, lastExcelWrite, lastInput))
            {
                Export(now, true);
            }
        }

        private void Export(DateTime now, bool includeCurrentMonth)
        {
            var ok = export.Export(now, includeCurrentMonth);
            if (!ok && !exportFailing)
            {
                exportFailing = true;
                ErrorLog.Write("Excel に書き込めませんでした（次の1分で再試行します）: " + export.Exporter.LastError);
            }
            else if (ok)
            {
                exportFailing = false;
                lastExcelWrite = now;
            }
        }

        private static DateTime FirstOfMonth(DateTime d) => new DateTime(d.Year, d.Month, 1);
    }
}
