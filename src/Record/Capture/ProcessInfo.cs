using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using Record.Win32;

namespace Record.Capture
{
    /// <summary>プロセスの実行ファイルパスと表示名を取得する（表示名はキャッシュ）。</summary>
    internal static class ProcessInfo
    {
        private static readonly ConcurrentDictionary<string, string> DisplayNames =
            new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>実行ファイルのフルパス。取得できなければ空文字。</summary>
        public static string GetImagePath(uint pid)
        {
            if (pid == 0) return "";
            var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return "";
            try
            {
                var size = 1024u;
                var sb = new StringBuilder((int)size);
                return NativeMethods.QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : "";
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        /// <summary>アプリの表示名（ファイルの説明 → 製品名 → プロセス名）。</summary>
        public static string GetDisplayName(string imagePath, string fallbackProcessName)
        {
            if (string.IsNullOrEmpty(imagePath))
            {
                return string.IsNullOrEmpty(fallbackProcessName) ? "不明" : Path.GetFileNameWithoutExtension(fallbackProcessName);
            }
            return DisplayNames.GetOrAdd(imagePath, ReadDisplayName);
        }

        private static string ReadDisplayName(string imagePath)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(imagePath);
                if (!string.IsNullOrWhiteSpace(info.FileDescription)) return info.FileDescription.Trim();
                if (!string.IsNullOrWhiteSpace(info.ProductName)) return info.ProductName.Trim();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                // ストアアプリなど読めない場合はファイル名にする
            }
            return Path.GetFileNameWithoutExtension(imagePath);
        }
    }

    /// <summary>前面ウィンドウを検知した時点の情報（UI スレッドですばやく取る）。</summary>
    internal sealed class WindowSnapshot
    {
        public IntPtr Hwnd { get; set; }

        public uint ProcessId { get; set; }

        public string Title { get; set; }

        public string ClassName { get; set; }

        public string ImagePath { get; set; }

        /// <summary>小文字のファイル名（例: excel.exe）。</summary>
        public string ProcessName { get; set; }

        public DateTime Time { get; set; }

        public static WindowSnapshot Capture(IntPtr hwnd, DateTime time)
        {
            var pid = NativeMethods.GetWindowProcessId(hwnd);
            var image = ProcessInfo.GetImagePath(pid);
            return new WindowSnapshot
            {
                Hwnd = hwnd,
                ProcessId = pid,
                Title = NativeMethods.GetWindowTitle(hwnd),
                ClassName = NativeMethods.GetWindowClass(hwnd),
                ImagePath = image,
                ProcessName = string.IsNullOrEmpty(image) ? "" : Path.GetFileName(image).ToLowerInvariant(),
                Time = time,
            };
        }
    }
}
