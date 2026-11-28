using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Record.App
{
    /// <summary>想定外のエラーを %LOCALAPPDATA%\Record\error.log に記録する（1MB を超えたら作り直す）。</summary>
    internal static class ErrorLog
    {
        private const long MaxBytes = 1024 * 1024;
        private static readonly object Gate = new object();

        public static void Write(string context, Exception ex)
        {
            Write(context + ": " + ex);
        }

        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    var path = AppInfo.ErrorLogPath;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        info.Delete();
                    }
                    File.AppendAllText(
                        path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + message + Environment.NewLine,
                        new UTF8Encoding(false));
                }
            }
            catch (Exception)
            {
                // エラー記録に失敗しても動作は続ける
            }
        }
    }
}
