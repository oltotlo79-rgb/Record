using System;

namespace Record.Capture
{
    /// <summary>エクスプローラーのウィンドウが開いているフォルダのパスを取得する。</summary>
    internal sealed class ExplorerProbe
    {
        private readonly ComExecutor executor;

        public ExplorerProbe(ComExecutor executor)
        {
            this.executor = executor;
        }

        /// <summary>hwnd のエクスプローラーが表示しているフォルダのパス。取得できなければ null。</summary>
        public string GetFolderPath(IntPtr hwnd, string title)
        {
            var target = hwnd.ToInt64();
            return executor.Run(() => Read(target, title ?? ""), OfficeProbe.TimeoutMs, (string)null);
        }

        private static string Read(long hwnd, string title)
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return null;
            using (var com = new ComScope())
            {
                var shell = com.Track(Activator.CreateInstance(shellType));
                var windows = com.Get(shell, "Windows");
                if (windows == null) return null;
                var count = Convert.ToInt32(com.Get(windows, "Count"));

                string first = null;
                for (var i = 0; i < count; i++)
                {
                    object window;
                    try
                    {
                        window = com.Get(windows, "Item", i);
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (window == null) continue;

                    long windowHwnd;
                    try
                    {
                        windowHwnd = Convert.ToInt64(com.Get(window, "HWND"));
                    }
                    catch (Exception)
                    {
                        continue;
                    }
                    if (windowHwnd != hwnd) continue;

                    string path;
                    string locationName;
                    try
                    {
                        var document = com.Get(window, "Document");
                        var folder = com.Get(document, "Folder");
                        var self = com.Get(folder, "Self");
                        path = com.GetString(self, "Path");
                        locationName = com.GetString(window, "LocationName") ?? "";
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(path) || path.StartsWith("::", StringComparison.Ordinal)) path = null;

                    // Windows 11 のタブでは同じ HWND が複数あるため、タイトルと一致するタブを優先する
                    if (locationName.Length > 0 && (title == locationName || title.StartsWith(locationName + " - ", StringComparison.Ordinal)))
                    {
                        return path;
                    }
                    if (first == null) first = path;
                }
                return first;
            }
        }
    }
}
