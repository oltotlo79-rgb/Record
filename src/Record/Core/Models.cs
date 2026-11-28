using System;
using System.Collections.Generic;

namespace Record.Core
{
    /// <summary>時系列の区間の種別。</summary>
    public enum SegmentKind
    {
        Active,
        Idle,
        Locked,
        SwitchedOut,
        Sleep,
        StoppedShutdown,
        StoppedLogoff,
        StoppedUser,
        Interrupted,
    }

    /// <summary>時点の記録の種別。</summary>
    internal enum MarkerKind
    {
        RecordingStarted,
        LidClosed,
        LidOpened,
    }

    internal static class Labels
    {
        public static string Of(SegmentKind kind)
        {
            switch (kind)
            {
                case SegmentKind.Active: return "アクティブ";
                case SegmentKind.Idle: return "離席";
                case SegmentKind.Locked: return "画面ロック";
                case SegmentKind.SwitchedOut: return "ユーザー切替";
                case SegmentKind.Sleep: return "スリープ";
                case SegmentKind.StoppedShutdown: return "停止中（シャットダウン・再起動）";
                case SegmentKind.StoppedLogoff: return "停止中（ログオフ）";
                case SegmentKind.StoppedUser: return "記録停止";
                case SegmentKind.Interrupted: return "中断（推定）";
                default: return kind.ToString();
            }
        }

        public static string Of(MarkerKind kind)
        {
            switch (kind)
            {
                case MarkerKind.RecordingStarted: return "記録開始";
                case MarkerKind.LidClosed: return "蓋を閉じた";
                case MarkerKind.LidOpened: return "蓋を開いた";
                default: return kind.ToString();
            }
        }

        /// <summary>記録が止まっていた区間（シートを作る根拠にしない区間）か。</summary>
        public static bool IsGap(SegmentKind kind)
        {
            return kind == SegmentKind.StoppedShutdown
                || kind == SegmentKind.StoppedLogoff
                || kind == SegmentKind.StoppedUser
                || kind == SegmentKind.Interrupted;
        }
    }

    /// <summary>時系列の区間。End が null なら進行中。</summary>
    internal sealed class Segment
    {
        public Segment(DateTime start, DateTime? end, SegmentKind kind, ItemInfo item)
        {
            Start = start;
            End = end;
            Kind = kind;
            Item = item;
        }

        public DateTime Start { get; set; }

        public DateTime? End { get; set; }

        public SegmentKind Kind { get; }

        /// <summary>アクティブ区間の項目。それ以外は null。</summary>
        public ItemInfo Item { get; }

        public string Key => Item?.Key;
    }

    /// <summary>ファイル（ウィンドウ）を開いていた期間。End が null なら開いている。</summary>
    internal sealed class FileSpan
    {
        public FileSpan(ItemInfo item, DateTime start, DateTime? end, bool confirmedOpen)
        {
            Item = item;
            Start = start;
            End = end;
            ConfirmedOpen = confirmedOpen;
        }

        public ItemInfo Item { get; set; }

        public DateTime Start { get; set; }

        public DateTime? End { get; set; }

        /// <summary>
        /// 開いていることを確認できた期間か（Office の文書一覧、または全モニターのウィンドウ一覧で検知）。
        /// 確認できたものは、前面だった時間が短くてもファイル別の表に載せる。
        /// </summary>
        public bool ConfirmedOpen { get; set; }
    }

    /// <summary>時点の記録。</summary>
    internal sealed class Marker
    {
        public Marker(DateTime time, MarkerKind kind)
        {
            Time = time;
            Kind = kind;
        }

        public DateTime Time { get; }

        public MarkerKind Kind { get; }
    }

    /// <summary>1日分のレポート。</summary>
    internal sealed class DayReport
    {
        public DayReport(DateTime date)
        {
            Date = date.Date;
        }

        public DateTime Date { get; }

        public List<FileRow> Files { get; } = new List<FileRow>();

        public List<TimelineRow> Timeline { get; } = new List<TimelineRow>();
    }

    /// <summary>ファイル別の表の1行。</summary>
    internal sealed class FileRow
    {
        public string App { get; set; }

        public string Name { get; set; }

        public string Path { get; set; }

        public DateTime Start { get; set; }

        /// <summary>この日の中での終了時刻（開いている場合は集計時点）。</summary>
        public DateTime End { get; set; }

        /// <summary>集計時点でまだ開いているか。</summary>
        public bool IsOpen { get; set; }

        public TimeSpan OpenDuration { get; set; }

        public TimeSpan Active { get; set; }
    }

    /// <summary>時系列の表の1行。</summary>
    internal sealed class TimelineRow
    {
        public DateTime Start { get; set; }

        public DateTime End { get; set; }

        public bool IsPoint { get; set; }

        public string Kind { get; set; }

        public string App { get; set; }

        public string Name { get; set; }

        public string Path { get; set; }
    }
}
