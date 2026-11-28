using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Record.Capture
{
    /// <summary>
    /// COM 呼び出しを専用の STA スレッドで実行し、時間内に終わらなければあきらめる。
    /// 前の呼び出しがまだ終わっていない間は、新しい呼び出しを待たずに即座にあきらめる
    /// （Office がセル編集中などで応答しない場合に記録処理を止めないため）。
    /// </summary>
    internal sealed class ComExecutor : IDisposable
    {
        private readonly BlockingCollection<Job> queue = new BlockingCollection<Job>();
        private readonly Thread thread;
        private int outstanding;

        public ComExecutor()
        {
            thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "Record.Com",
                Priority = ThreadPriority.BelowNormal,
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        /// <summary>func を実行して結果を返す。失敗・時間切れ・実行中なら fallback。</summary>
        public T Run<T>(Func<T> func, int timeoutMs, T fallback)
        {
            if (Interlocked.CompareExchange(ref outstanding, 1, 0) != 0)
            {
                return fallback;
            }

            var job = new Job(() => func());
            try
            {
                queue.Add(job);
            }
            catch (InvalidOperationException)
            {
                Interlocked.Exchange(ref outstanding, 0);
                return fallback;
            }

            if (!job.Done.Wait(timeoutMs))
            {
                return fallback;
            }
            if (job.Error != null || !(job.Result is T))
            {
                return fallback;
            }
            return (T)job.Result;
        }

        public void Dispose()
        {
            queue.CompleteAdding();
        }

        private void Run()
        {
            foreach (var job in queue.GetConsumingEnumerable())
            {
                try
                {
                    job.Result = job.Func();
                }
                catch (Exception ex)
                {
                    job.Error = ex;
                }
                finally
                {
                    job.Done.Set();
                    Interlocked.Exchange(ref outstanding, 0);
                }
            }
        }

        private sealed class Job
        {
            public Job(Func<object> func)
            {
                Func = func;
            }

            public Func<object> Func { get; }

            public object Result { get; set; }

            public Exception Error { get; set; }

            public ManualResetEventSlim Done { get; } = new ManualResetEventSlim(false);
        }
    }
}
