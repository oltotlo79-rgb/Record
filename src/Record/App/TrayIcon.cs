using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace Record.App
{
    /// <summary>通知領域のアイコンと右クリックメニュー（軽量な従来型メニューを使う）。</summary>
    internal sealed class TrayIcon : IDisposable
    {
        private readonly NotifyIcon notifyIcon;
        private readonly ContextMenu menu;
        private readonly Icon icon;

        public TrayIcon()
        {
            icon = LoadIcon();
            menu = new ContextMenu(new[]
            {
                new MenuItem("記録を停止", (s, e) => StopRequested?.Invoke(this, EventArgs.Empty)),
                new MenuItem("記録ファイルを開く", (s, e) => OpenFileRequested?.Invoke(this, EventArgs.Empty)),
            });
            notifyIcon = new NotifyIcon
            {
                Icon = icon,
                Text = AppInfo.AppName,
                ContextMenu = menu,
                Visible = false,
            };
        }

        public event EventHandler StopRequested;

        public event EventHandler OpenFileRequested;

        public void Show(DateTime startedAt)
        {
            notifyIcon.Text = AppInfo.AppName + "：記録中（開始 " + startedAt.ToString("HH:mm", CultureInfo.InvariantCulture) + "）";
            notifyIcon.Visible = true;
        }

        public void Hide()
        {
            notifyIcon.Visible = false;
        }

        public void Dispose()
        {
            notifyIcon.Visible = false;
            notifyIcon.Dispose();
            menu.Dispose();
            icon?.Dispose();
        }

        private static Icon LoadIcon()
        {
            try
            {
                using (var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("Record.app.ico"))
                {
                    if (stream != null) return new Icon(stream, SystemInformation.SmallIconSize);
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("TrayIcon.LoadIcon", ex);
            }
            return (Icon)SystemIcons.Application.Clone();
        }
    }
}
