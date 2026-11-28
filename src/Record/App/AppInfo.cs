using System;
using System.IO;

namespace Record.App
{
    internal static class AppInfo
    {
        public const string AppName = "操作記録";

        private static string sandboxDirectory;

        /// <summary>%LOCALAPPDATA%\Record（サンドボックス時はその中の data）。</summary>
        public static string DataDirectory => sandboxDirectory != null
            ? Path.Combine(sandboxDirectory, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Record");

        public static string JournalDirectory => Path.Combine(DataDirectory, "journal");

        public static string ErrorLogPath => Path.Combine(DataDirectory, "error.log");

        /// <summary>ユーザーのデスクトップ（OneDrive でリダイレクトされている場合はそのフォルダ）。</summary>
        public static string DesktopDirectory => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        /// <summary>記録 Excel の出力先（通常はデスクトップ、サンドボックス時はその中の desktop）。</summary>
        public static string OutputDirectory => sandboxDirectory != null
            ? Path.Combine(sandboxDirectory, "desktop")
            : DesktopDirectory;

        public static string UserName => Environment.UserName;

        public static string MachineName => Environment.MachineName;

        /// <summary>開発時の動作確認用。データと出力先を指定フォルダの中に閉じ込める。</summary>
        public static void UseSandbox(string directory)
        {
            sandboxDirectory = Path.GetFullPath(directory);
            Directory.CreateDirectory(Path.Combine(sandboxDirectory, "data"));
            Directory.CreateDirectory(Path.Combine(sandboxDirectory, "desktop"));
        }
    }
}
