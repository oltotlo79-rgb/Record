using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Record.Win32
{
    /// <summary>
    /// 画面にもタスクバーにも出ない、通知受信用のトップレベルウィンドウ。
    /// 電源（スリープ・復帰・蓋）、セッション（ロック・ユーザー切替）、終了通知、
    /// 2つ目に起動されたインスタンスからの停止確認要求を受け取る。
    /// ポップアップのオーナーにも使う（オーナーなしのポップアップはタスクバーに出るため）。
    /// </summary>
    internal sealed class HiddenWindow : NativeWindow, IDisposable
    {
        public const string Caption = "Record.HiddenWindow.v1";

        public static readonly int StopRequestMessage = NativeMethods.RegisterWindowMessage("Record.ShowStopConfirm.v1");

        private IntPtr lidNotification = IntPtr.Zero;
        private bool sessionRegistered;
        private bool lidInitialReceived;

        public HiddenWindow()
        {
            var cp = new CreateParams
            {
                Caption = Caption,
                ExStyle = NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
                Style = NativeMethods.WS_POPUP,
                X = -32000,
                Y = -32000,
                Width = 1,
                Height = 1,
            };
            CreateHandle(cp);
        }

        public event EventHandler Suspending;

        public event EventHandler Resumed;

        public event EventHandler Locked;

        public event EventHandler Unlocked;

        public event EventHandler SwitchedOut;

        public event EventHandler SwitchedIn;

        /// <summary>蓋の開閉（true = 開いた）。</summary>
        public event EventHandler<bool> LidChanged;

        /// <summary>シャットダウン・再起動・ログオフ（true = ログオフ）。</summary>
        public event EventHandler<bool> SessionEnding;

        public event EventHandler StopRequested;

        /// <summary>電源・セッション通知の受信を始める（記録開始時）。</summary>
        public void RegisterNotifications()
        {
            if (!sessionRegistered)
            {
                sessionRegistered = NativeMethods.WTSRegisterSessionNotification(Handle, NativeMethods.NOTIFY_FOR_THIS_SESSION);
            }
            if (lidNotification == IntPtr.Zero)
            {
                var guid = NativeMethods.GUID_LIDSWITCH_STATE_CHANGE;
                lidInitialReceived = false;
                lidNotification = NativeMethods.RegisterPowerSettingNotification(Handle, ref guid, NativeMethods.DEVICE_NOTIFY_WINDOW_HANDLE);
            }
        }

        public void UnregisterNotifications()
        {
            if (sessionRegistered && Handle != IntPtr.Zero)
            {
                NativeMethods.WTSUnRegisterSessionNotification(Handle);
                sessionRegistered = false;
            }
            if (lidNotification != IntPtr.Zero)
            {
                NativeMethods.UnregisterPowerSettingNotification(lidNotification);
                lidNotification = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            UnregisterNotifications();
            if (Handle != IntPtr.Zero) DestroyHandle();
        }

        protected override void WndProc(ref Message m)
        {
            try
            {
                if (HandleMessage(ref m)) return;
            }
            catch (Exception ex)
            {
                App.ErrorLog.Write("HiddenWindow.WndProc", ex);
            }
            base.WndProc(ref m);
        }

        private bool HandleMessage(ref Message m)
        {
            switch (m.Msg)
            {
                case NativeMethods.WM_POWERBROADCAST:
                    HandlePower(ref m);
                    m.Result = (IntPtr)1;
                    return true;

                case NativeMethods.WM_WTSSESSION_CHANGE:
                    HandleSession(m.WParam.ToInt32());
                    return false;

                case NativeMethods.WM_QUERYENDSESSION:
                    m.Result = (IntPtr)1;
                    return true;

                case NativeMethods.WM_ENDSESSION:
                    if (m.WParam != IntPtr.Zero)
                    {
                        var logoff = (m.LParam.ToInt64() & NativeMethods.ENDSESSION_LOGOFF) != 0;
                        SessionEnding?.Invoke(this, logoff);
                    }
                    m.Result = IntPtr.Zero;
                    return true;
            }

            if (m.Msg == StopRequestMessage && StopRequestMessage != 0)
            {
                StopRequested?.Invoke(this, EventArgs.Empty);
                return true;
            }
            return false;
        }

        private void HandlePower(ref Message m)
        {
            switch (m.WParam.ToInt32())
            {
                case NativeMethods.PBT_APMSUSPEND:
                    Suspending?.Invoke(this, EventArgs.Empty);
                    break;
                case NativeMethods.PBT_APMRESUMEAUTOMATIC:
                case NativeMethods.PBT_APMRESUMESUSPEND:
                    Resumed?.Invoke(this, EventArgs.Empty);
                    break;
                case NativeMethods.PBT_POWERSETTINGCHANGE:
                    if (m.LParam == IntPtr.Zero) break;
                    var setting = (NativeMethods.POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(NativeMethods.POWERBROADCAST_SETTING));
                    if (setting.PowerSetting != NativeMethods.GUID_LIDSWITCH_STATE_CHANGE) break;
                    if (!lidInitialReceived)
                    {
                        // 登録直後に現在の状態が1回届くので、開閉の記録にはしない
                        lidInitialReceived = true;
                        break;
                    }
                    LidChanged?.Invoke(this, setting.Data != 0);
                    break;
            }
        }

        private void HandleSession(int code)
        {
            switch (code)
            {
                case NativeMethods.WTS_SESSION_LOCK:
                    Locked?.Invoke(this, EventArgs.Empty);
                    break;
                case NativeMethods.WTS_SESSION_UNLOCK:
                    Unlocked?.Invoke(this, EventArgs.Empty);
                    break;
                case NativeMethods.WTS_CONSOLE_DISCONNECT:
                case NativeMethods.WTS_REMOTE_DISCONNECT:
                    SwitchedOut?.Invoke(this, EventArgs.Empty);
                    break;
                case NativeMethods.WTS_CONSOLE_CONNECT:
                case NativeMethods.WTS_REMOTE_CONNECT:
                    SwitchedIn?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
    }
}
