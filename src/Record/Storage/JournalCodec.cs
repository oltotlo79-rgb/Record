using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Record.Core;

namespace Record.Storage
{
    /// <summary>イベントと1行のテキスト（タブ区切り）を相互変換する。</summary>
    internal static class JournalCodec
    {
        private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff";

        private static readonly Dictionary<EventType, string> TypeTokens = new Dictionary<EventType, string>
        {
            { EventType.Start, "START" },
            { EventType.Stop, "STOP" },
            { EventType.Heartbeat, "HB" },
            { EventType.Foreground, "FG" },
            { EventType.Idle, "IDLE" },
            { EventType.Busy, "BUSY" },
            { EventType.Lock, "LOCK" },
            { EventType.Unlock, "UNLOCK" },
            { EventType.Sleep, "SLEEP" },
            { EventType.Resume, "RESUME" },
            { EventType.SwitchOut, "SWOUT" },
            { EventType.SwitchIn, "SWIN" },
            { EventType.LidClose, "LIDCLOSE" },
            { EventType.LidOpen, "LIDOPEN" },
            { EventType.Open, "OPEN" },
            { EventType.Close, "CLOSE" },
        };

        private static readonly Dictionary<string, EventType> TokenTypes = CreateReverse();

        private static Dictionary<string, EventType> CreateReverse()
        {
            var d = new Dictionary<string, EventType>(StringComparer.Ordinal);
            foreach (var kv in TypeTokens) d[kv.Value] = kv.Key;
            return d;
        }

        public static string Encode(RecordEvent e)
        {
            var sb = new StringBuilder(64);
            sb.Append(e.Time.ToString(TimeFormat, CultureInfo.InvariantCulture));
            sb.Append('\t').Append(TypeTokens[e.Type]);
            switch (e.Type)
            {
                case EventType.Stop:
                    sb.Append('\t').Append(e.Reason.ToString().ToUpperInvariant());
                    break;
                case EventType.Foreground:
                case EventType.Open:
                    sb.Append('\t').Append(Escape(e.Item.Key));
                    sb.Append('\t').Append(Escape(e.Item.App));
                    sb.Append('\t').Append(Escape(e.Item.Name));
                    sb.Append('\t').Append(Escape(e.Item.Path));
                    break;
                case EventType.Close:
                    sb.Append('\t').Append(Escape(e.Item.Key));
                    break;
            }
            return sb.ToString();
        }

        /// <summary>1行を読む。壊れた行は null。</summary>
        public static RecordEvent Decode(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            var parts = line.Split('\t');
            if (parts.Length < 2) return null;

            DateTime time;
            if (!DateTime.TryParseExact(parts[0], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
            {
                return null;
            }
            EventType type;
            if (!TokenTypes.TryGetValue(parts[1], out type)) return null;

            switch (type)
            {
                case EventType.Stop:
                    if (parts.Length < 3) return null;
                    StopReason reason;
                    if (!Enum.TryParse(parts[2], true, out reason)) return null;
                    return RecordEvent.Stop(time, reason);
                case EventType.Foreground:
                case EventType.Open:
                    if (parts.Length < 6) return null;
                    var item = new ItemInfo(Unescape(parts[2]), Unescape(parts[3]), Unescape(parts[4]), Unescape(parts[5]));
                    return type == EventType.Foreground ? RecordEvent.Foreground(time, item) : RecordEvent.Open(time, item);
                case EventType.Close:
                    if (parts.Length < 3) return null;
                    return RecordEvent.Close(time, Unescape(parts[2]));
                default:
                    return RecordEvent.Simple(time, type);
            }
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOfAny(new[] { '\\', '\t', '\r', '\n' }) < 0) return s;
            var sb = new StringBuilder(s.Length + 8);
            foreach (var c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        private static string Unescape(string s)
        {
            if (string.IsNullOrEmpty(s) || s.IndexOf('\\') < 0) return s ?? "";
            var sb = new StringBuilder(s.Length);
            for (var i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    var n = s[++i];
                    switch (n)
                    {
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'n': sb.Append('\n'); break;
                        default: sb.Append(n); break;
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }
    }
}
