using System;

namespace Record.Capture
{
    /// <summary>ファイル特定の方法を決めるアプリの分類。</summary>
    public enum AppCategory
    {
        Other,
        Office,
        Explorer,
        Pdf,
        Editor,
        Browser,
    }

    internal enum OfficeApp
    {
        None,
        Excel,
        Word,
        PowerPoint,
    }

    internal static class AppClassifier
    {
        /// <summary>プロセス名（例: excel.exe。大文字小文字は問わない）から分類する。</summary>
        public static AppCategory Classify(string processName)
        {
            switch (Normalize(processName))
            {
                case "excel.exe":
                case "winword.exe":
                case "powerpnt.exe":
                    return AppCategory.Office;
                case "explorer.exe":
                    return AppCategory.Explorer;
                case "acrobat.exe":
                case "acrord32.exe":
                    return AppCategory.Pdf;
                case "notepad.exe":
                case "code.exe":
                case "sakura.exe":
                    return AppCategory.Editor;
                case "chrome.exe":
                case "msedge.exe":
                case "firefox.exe":
                    return AppCategory.Browser;
                default:
                    return AppCategory.Other;
            }
        }

        public static OfficeApp OfficeAppOf(string processName)
        {
            switch (Normalize(processName))
            {
                case "excel.exe": return OfficeApp.Excel;
                case "winword.exe": return OfficeApp.Word;
                case "powerpnt.exe": return OfficeApp.PowerPoint;
                default: return OfficeApp.None;
            }
        }

        /// <summary>Office アプリのプロセス名（拡張子なし。Process.GetProcessesByName 用）。</summary>
        public static string ProcessNameOf(OfficeApp app)
        {
            switch (app)
            {
                case OfficeApp.Excel: return "EXCEL";
                case OfficeApp.Word: return "WINWORD";
                case OfficeApp.PowerPoint: return "POWERPNT";
                default: return null;
            }
        }

        private static string Normalize(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return "";
            var n = processName.Trim().ToLowerInvariant();
            if (!n.EndsWith(".exe", StringComparison.Ordinal)) n += ".exe";
            return n;
        }
    }
}
