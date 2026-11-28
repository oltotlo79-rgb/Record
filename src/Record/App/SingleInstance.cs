using System;
using System.Threading;
using Record.Win32;

namespace Record.App
{
    /// <summary>同じユーザーのセッションで1つだけ動くようにする。</summary>
    internal sealed class SingleInstance : IDisposable
    {
        private const string MutexName = @"Local\Record.SingleInstance.v1";
        private readonly Mutex mutex;

        private SingleInstance(Mutex mutex, bool isFirst)
        {
            this.mutex = mutex;
            IsFirst = isFirst;
        }

        public bool IsFirst { get; }

        public static SingleInstance Acquire()
        {
            bool createdNew;
            var m = new Mutex(true, MutexName, out createdNew);
            return new SingleInstance(m, createdNew);
        }

        /// <summary>動いている本体に「停止確認を表示して」と伝える。</summary>
        public static void SignalExisting()
        {
            var hwnd = NativeMethods.FindWindow(null, HiddenWindow.Caption);
            if (hwnd != IntPtr.Zero && HiddenWindow.StopRequestMessage != 0)
            {
                // ユーザーが起動したこのプロセスには前面に出す権利があるので、本体へ譲る
                NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
                NativeMethods.PostMessage(hwnd, HiddenWindow.StopRequestMessage, IntPtr.Zero, IntPtr.Zero);
            }
        }

        public void Dispose()
        {
            if (IsFirst)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                    // 別スレッドから呼ばれた場合など。プロセス終了で解放される
                }
            }
            mutex.Dispose();
        }
    }
}
