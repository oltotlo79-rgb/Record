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
        private const int AppModelErrorNoApplication = 15703;
        private const int ErrorInsufficientBuffer = 122;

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

        /// <summary>パッケージ アプリの AppUserModelID（例: Microsoft.WindowsNotepad_8wekyb3d8bbwe!App）。それ以外は空文字。</summary>
        public static string GetAppUserModelId(uint pid)
        {
            if (pid == 0) return "";
            var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return "";
            try
            {
                var length = 256u;
                var sb = new StringBuilder((int)length);
                var result = NativeMethods.GetApplicationUserModelId(handle, ref length, sb);
                if (result == ErrorInsufficientBuffer)
                {
                    sb = new StringBuilder((int)length);
                    result = NativeMethods.GetApplicationUserModelId(handle, ref length, sb);
                }
                return result == 0 ? sb.ToString() : "";
            }
            catch (EntryPointNotFoundException)
            {
                return "";
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        /// <summary>
        /// ストアアプリは共通のホスト（ApplicationFrameHost.exe）のウィンドウに表示されるため、
        /// その中の実際のアプリのウィンドウ（別プロセス）を探してプロセス ID を返す。見つからなければ 0。
        /// </summary>
        public static uint FindHostedAppProcess(IntPtr frameHwnd, uint framePid)
        {
            uint found = 0;
            NativeMethods.EnumChildWindows(frameHwnd, (child, l) =>
            {
                var pid = NativeMethods.GetWindowProcessId(child);
                if (pid != 0 && pid != framePid)
                {
                    found = pid;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>実行ファイルのバージョン情報から表示名を決める（ファイルの説明 → 製品名 → ファイル名）。</summary>
        public static string GetDisplayName(string imagePath, string fallbackProcessName)
        {
            if (string.IsNullOrEmpty(imagePath))
            {
                return string.IsNullOrEmpty(fallbackProcessName) ? "不明" : Path.GetFileNameWithoutExtension(fallbackProcessName);
            }
            return DisplayNames.GetOrAdd(imagePath, ReadDisplayName);
        }

        /// <summary>
        /// 表示名を選ぶ。ファイルの説明が「Notepad.exe」のようにファイル名そのものの場合は、製品名を優先する。
        /// </summary>
        public static string ChooseDisplayName(string fileDescription, string productName, string fileName)
        {
            var description = (fileDescription ?? "").Trim();
            var product = (productName ?? "").Trim();
            var baseName = Path.GetFileNameWithoutExtension(fileName ?? "");
            var descriptionIsFileName = description.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                || string.Equals(description, baseName, StringComparison.OrdinalIgnoreCase);

            if (description.Length > 0 && !descriptionIsFileName) return description;
            if (product.Length > 0) return product;
            if (description.Length > 0) return Path.GetFileNameWithoutExtension(description);
            return baseName.Length > 0 ? baseName : "不明";
        }

        private static string ReadDisplayName(string imagePath)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(imagePath);
                return ChooseDisplayName(info.FileDescription, info.ProductName, imagePath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                return ChooseDisplayName(null, null, imagePath);
            }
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

        /// <summary>パッケージ アプリの AppUserModelID（それ以外は空文字）。</summary>
        public string AppUserModelId { get; set; }

        public DateTime Time { get; set; }

        public static WindowSnapshot Capture(IntPtr hwnd, DateTime time)
        {
            var pid = NativeMethods.GetWindowProcessId(hwnd);
            var image = ProcessInfo.GetImagePath(pid);

            // ストアアプリ: ホストではなく中身のアプリのプロセスを記録対象にする
            if (string.Equals(Path.GetFileName(image), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                var hosted = ProcessInfo.FindHostedAppProcess(hwnd, pid);
                if (hosted != 0)
                {
                    var hostedImage = ProcessInfo.GetImagePath(hosted);
                    if (hostedImage.Length > 0)
                    {
                        pid = hosted;
                        image = hostedImage;
                    }
                }
            }

            return new WindowSnapshot
            {
                Hwnd = hwnd,
                ProcessId = pid,
                Title = NativeMethods.GetWindowTitle(hwnd),
                ClassName = NativeMethods.GetWindowClass(hwnd),
                ImagePath = image,
                ProcessName = string.IsNullOrEmpty(image) ? "" : Path.GetFileName(image).ToLowerInvariant(),
                AppUserModelId = ProcessInfo.GetAppUserModelId(pid),
                Time = time,
            };
        }
    }
}
