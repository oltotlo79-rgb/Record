using System;
using System.Linq;
using System.Windows.Forms;
using Record.App;

namespace Record
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => ErrorLog.Write("ThreadException", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => ErrorLog.Write("UnhandledException: " + e.ExceptionObject);

            var autostart = args.Any(a => string.Equals(a, AutoStart.Argument, StringComparison.OrdinalIgnoreCase));
            var allowAnywhere = false;
#if DEBUG
            // 開発時の動作確認用: --sandbox=<フォルダ> でデスクトップ以外から起動し、データと出力をそのフォルダに閉じ込める
            var sandbox = args.FirstOrDefault(a => a.StartsWith("--sandbox=", StringComparison.OrdinalIgnoreCase));
            if (sandbox != null)
            {
                AppInfo.UseSandbox(sandbox.Substring("--sandbox=".Length).Trim('"'));
                allowAnywhere = true;
            }
#endif

            var exePath = Application.ExecutablePath;
            if (!allowAnywhere && !AutoStart.IsOnDesktop(exePath))
            {
                if (!autostart) Messages.Warn(IntPtr.Zero, Messages.PlacementError);
                return 0;
            }

            using (var instance = SingleInstance.Acquire())
            {
                if (!instance.IsFirst)
                {
                    SingleInstance.SignalExisting();
                    return 0;
                }

                if (!allowAnywhere) AutoStart.EnsureRegistered(exePath);

                using (var app = new RecorderApp())
                {
                    if (!app.ConfirmAndStart()) return 0;
                    Application.Run(app);
                }
            }
            return 0;
        }
    }
}
