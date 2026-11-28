using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Record.Core
{
    /// <summary>
    /// 処理を1本の専用スレッドで順番に実行する。Tracker・ジャーナル・Excel出力はこのスレッドだけが触る。
    /// </summary>
    internal sealed class EventPipeline : IDisposable
    {
        private readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        private readonly Thread worker;
        private readonly Action<Exception> onError;

        public EventPipeline(Action<Exception> onError)
        {
            this.onError = onError;
            worker = new Thread(Run)
            {
                IsBackground = true,
                Name = "Record.Pipeline",
                Priority = ThreadPriority.BelowNormal,
            };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        public void Post(Action action)
        {
            if (action == null) return;
            try
            {
                queue.Add(action);
            }
            catch (InvalidOperationException)
            {
                // 終了処理中に来たものは捨てる
            }
        }

        /// <summary>それまでに積んだ処理がすべて終わるまで待つ。時間内に終われば true。</summary>
        public bool Flush(int timeoutMs)
        {
            if (Thread.CurrentThread == worker) return true;
            using (var done = new ManualResetEventSlim(false))
            {
                try
                {
                    queue.Add(() => done.Set());
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
                return done.Wait(timeoutMs);
            }
        }

        public void Dispose()
        {
            queue.CompleteAdding();
            worker.Join(3000);
        }

        private void Run()
        {
            foreach (var action in queue.GetConsumingEnumerable())
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    try
                    {
                        onError?.Invoke(ex);
                    }
                    catch (Exception)
                    {
                        // エラー記録の失敗では止めない
                    }
                }
            }
        }
    }
}
