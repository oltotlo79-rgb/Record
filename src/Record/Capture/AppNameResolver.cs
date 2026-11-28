using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Record.Win32;

namespace Record.Capture
{
    /// <summary>
    /// アプリの表示名を決める。パッケージ アプリ（ストアアプリ・新しいメモ帳など）は
    /// スタートメニューに表示される名前（例: メモ帳、電卓）を使い、それ以外は実行ファイルの情報を使う。
    /// </summary>
    internal sealed class AppNameResolver
    {
        private const int TimeoutMs = 1000;

        private readonly ComExecutor executor;
        private readonly ConcurrentDictionary<string, string> packagedNames =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public AppNameResolver(ComExecutor executor)
        {
            this.executor = executor;
        }

        public string Resolve(WindowSnapshot w)
        {
            return Resolve(w.AppUserModelId, w.ImagePath, w.ProcessName);
        }

        /// <summary>プロセス ID から表示名を決める（ウィンドウを伴わない場合）。</summary>
        public string ResolveProcess(uint pid, string fallbackProcessName)
        {
            return Resolve(ProcessInfo.GetAppUserModelId(pid), ProcessInfo.GetImagePath(pid), fallbackProcessName);
        }

        private string Resolve(string aumid, string imagePath, string processName)
        {
            if (!string.IsNullOrEmpty(aumid))
            {
                string cached;
                if (packagedNames.TryGetValue(aumid, out cached)) return cached;
                var name = executor.Run(() => ReadPackagedName(aumid), TimeoutMs, (string)null);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    packagedNames[aumid] = name;
                    return name;
                }
            }
            return ProcessInfo.GetDisplayName(imagePath, processName);
        }

        /// <summary>shell:AppsFolder にあるアプリの表示名。STA スレッドで呼ぶ。</summary>
        private static string ReadPackagedName(string aumid)
        {
            var folder = NativeMethods.FOLDERID_AppsFolder;
            var iid = NativeMethods.IID_IShellItem;
            NativeMethods.IShellItem item = null;
            try
            {
                NativeMethods.SHCreateItemInKnownFolder(ref folder, 0, aumid, ref iid, out item);
                IntPtr p;
                item.GetDisplayName(NativeMethods.SIGDN_NORMALDISPLAY, out p);
                try
                {
                    return Marshal.PtrToStringUni(p);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(p);
                }
            }
            catch (COMException)
            {
                return null;
            }
            catch (ArgumentException)
            {
                return null;
            }
            finally
            {
                if (item != null) Marshal.ReleaseComObject(item);
            }
        }
    }
}
