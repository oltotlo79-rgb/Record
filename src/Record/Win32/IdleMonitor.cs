using System;
using System.Windows.Forms;

namespace Record.Win32
{
    /// <summary>
    /// 10秒ごとに最後の操作時刻を確認し、5分操作がなければ離席、操作が戻れば復帰を通知する。
    /// また、定期処理の間隔が大きく空いた場合（通知の来ないスリープ）を検知する。UI スレッドで使う。
    /// </summary>
    internal sealed class IdleMonitor : IDisposable
    {
        public static readonly TimeSpan IdleThreshold = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan SleepGapThreshold = TimeSpan.FromSeconds(90);

        private readonly Timer timer;
        private bool idle;
        private DateTime lastTick;

        public IdleMonitor()
        {
            timer = new Timer { Interval = (int)TickInterval.TotalMilliseconds };
            timer.Tick += (s, e) => Tick();
        }

        /// <summary>離席になった。引数は最後に操作した時刻。</summary>
        public event Action<DateTime> IdleStarted;

        /// <summary>操作が戻った。引数は操作が戻った時刻。</summary>
        public event Action<DateTime> InputResumed;

        /// <summary>定期処理が止まっていた（スリープしていた）と推定される。引数は開始と終了。</summary>
        public event Action<DateTime, DateTime> SleepGapDetected;

        public void Start()
        {
            idle = false;
            lastTick = DateTime.Now;
            timer.Start();
        }

        public void Stop()
        {
            timer.Stop();
        }

        /// <summary>スリープ前に呼ぶ（間隔の空きを二重に検知しないため）。</summary>
        public void Pause()
        {
            timer.Stop();
        }

        /// <summary>復帰・ロック解除の後に呼ぶ。離席状態を解除して計測をやり直す。</summary>
        public void Reset()
        {
            idle = false;
            lastTick = DateTime.Now;
            if (!timer.Enabled) timer.Start();
        }

        public void Dispose()
        {
            timer.Dispose();
        }

        private void Tick()
        {
            try
            {
                var now = DateTime.Now;
                if (now - lastTick > SleepGapThreshold)
                {
                    var from = lastTick;
                    lastTick = now;
                    idle = false;
                    SleepGapDetected?.Invoke(from, now);
                    return;
                }
                lastTick = now;

                var idleMs = NativeMethods.GetIdleMilliseconds();
                var lastInput = now - TimeSpan.FromMilliseconds(idleMs);
                if (!idle && idleMs >= IdleThreshold.TotalMilliseconds)
                {
                    idle = true;
                    IdleStarted?.Invoke(lastInput);
                }
                else if (idle && idleMs < IdleThreshold.TotalMilliseconds)
                {
                    idle = false;
                    InputResumed?.Invoke(lastInput);
                }
            }
            catch (Exception ex)
            {
                App.ErrorLog.Write("IdleMonitor.Tick", ex);
            }
        }
    }
}
