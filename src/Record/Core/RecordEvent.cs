using System;

namespace Record.Core
{
    /// <summary>記録の元になるイベントの種類。</summary>
    public enum EventType
    {
        Start,
        Stop,
        Heartbeat,
        Foreground,
        Idle,
        Busy,
        Lock,
        Unlock,
        Sleep,
        Resume,
        SwitchOut,
        SwitchIn,
        LidClose,
        LidOpen,
        Open,
        Close,
    }

    /// <summary>記録停止の理由。</summary>
    public enum StopReason
    {
        User,
        Shutdown,
        Logoff,
    }

    /// <summary>記録対象の項目（ファイルまたはウィンドウ）。不変。</summary>
    internal sealed class ItemInfo
    {
        public ItemInfo(string key, string app, string name, string path)
        {
            Key = key ?? "";
            App = app ?? "";
            Name = name ?? "";
            Path = path ?? "";
        }

        /// <summary>同一性の判定に使うキー。</summary>
        public string Key { get; }

        /// <summary>アプリ名（例: Microsoft Excel）。</summary>
        public string App { get; }

        /// <summary>ファイル名またはウィンドウタイトル。</summary>
        public string Name { get; }

        /// <summary>フルパス（取得できない場合は空文字）。</summary>
        public string Path { get; }

        /// <summary>キーを作る。パスがあればパス、なければアプリ名と名前。</summary>
        public static string MakeKey(string app, string name, string path)
        {
            if (!string.IsNullOrEmpty(path))
            {
                return "P|" + path.ToLowerInvariant();
            }
            return "T|" + (app ?? "") + "|" + (name ?? "");
        }

        public static ItemInfo Create(string app, string name, string path)
        {
            return new ItemInfo(MakeKey(app, name, path), app, name, path);
        }

        private static readonly string[] OfficeExtensions =
        {
            ".xlsx", ".xlsm", ".xlsb", ".xls", ".xltx", ".xltm", ".csv",
            ".docx", ".docm", ".doc", ".dotx", ".rtf",
            ".pptx", ".pptm", ".ppt", ".ppsx", ".potx",
        };

        /// <summary>
        /// Office 文書の項目を作る。キーは「アプリ名＋拡張子を除いたファイル名」とし、
        /// ウィンドウタイトルからしか名前が取れない場合（Office 連携がまだ使えない起動直後など）と、
        /// Office 連携でパスが取れた場合とで同じ項目になるようにする。
        /// </summary>
        public static ItemInfo CreateOffice(string app, string name, string path)
        {
            var baseName = name ?? "";
            foreach (var ext in OfficeExtensions)
            {
                if (baseName.Length > ext.Length && baseName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    baseName = baseName.Substring(0, baseName.Length - ext.Length);
                    break;
                }
            }
            return new ItemInfo("O|" + (app ?? "") + "|" + baseName.ToLowerInvariant(), app, name, path);
        }

        public static ItemInfo KeyOnly(string key)
        {
            return new ItemInfo(key, "", "", "");
        }
    }

    /// <summary>時刻付きのイベント。不変。</summary>
    internal sealed class RecordEvent
    {
        private RecordEvent(DateTime time, EventType type, ItemInfo item, StopReason reason)
        {
            Time = time;
            Type = type;
            Item = item;
            Reason = reason;
        }

        public DateTime Time { get; }

        public EventType Type { get; }

        /// <summary>Foreground / Open / Close のときの項目。Close はキーのみ。</summary>
        public ItemInfo Item { get; }

        /// <summary>Stop のときの理由。</summary>
        public StopReason Reason { get; }

        public static RecordEvent Simple(DateTime time, EventType type)
        {
            if (type == EventType.Foreground || type == EventType.Open || type == EventType.Close || type == EventType.Stop)
            {
                throw new ArgumentException("この種類には追加の情報が必要です: " + type);
            }
            return new RecordEvent(time, type, null, StopReason.User);
        }

        public static RecordEvent Stop(DateTime time, StopReason reason)
        {
            return new RecordEvent(time, EventType.Stop, null, reason);
        }

        public static RecordEvent Foreground(DateTime time, ItemInfo item)
        {
            return new RecordEvent(time, EventType.Foreground, item ?? throw new ArgumentNullException(nameof(item)), StopReason.User);
        }

        public static RecordEvent Open(DateTime time, ItemInfo item)
        {
            return new RecordEvent(time, EventType.Open, item ?? throw new ArgumentNullException(nameof(item)), StopReason.User);
        }

        public static RecordEvent Close(DateTime time, string key)
        {
            return new RecordEvent(time, EventType.Close, ItemInfo.KeyOnly(key), StopReason.User);
        }
    }
}
