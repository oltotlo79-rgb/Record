using System;
using System.IO;
using Microsoft.Win32;

namespace Record.App
{
    /// <summary>ユーザーのスタートアップ登録（HKCU\...\Run）とデスクトップ配置の判定。</summary>
    internal static class AutoStart
    {
        public const string Argument = "--autostart";
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Record";

        public static bool IsOnDesktop(string exePath)
        {
            try
            {
                var dir = Normalize(Path.GetDirectoryName(Path.GetFullPath(exePath)));
                var desktop = Normalize(AppInfo.DesktopDirectory);
                return desktop.Length > 0 && string.Equals(dir, desktop, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        public static string CommandFor(string exePath) => "\"" + exePath + "\" " + Argument;

        /// <summary>登録がない、または別のパスなら登録し直す。</summary>
        public static void EnsureRegistered(string exePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return;
                    var expected = CommandFor(exePath);
                    var current = key.GetValue(ValueName) as string;
                    if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue(ValueName, expected, RegistryValueKind.String);
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("AutoStart.EnsureRegistered", ex);
            }
        }

        private static string Normalize(string path)
        {
            return string.IsNullOrEmpty(path) ? "" : Path.GetFullPath(path).TrimEnd('\\');
        }
    }
}
