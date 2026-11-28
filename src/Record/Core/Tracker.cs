using System;
using System.Collections.Generic;
using System.Linq;

namespace Record.Core
{
    /// <summary>
    /// イベントを順に適用して、時系列の区間・ファイルを開いていた期間・時点の記録を作る状態機械。
    /// 単一スレッドから使う前提（スレッドセーフではない）。
    /// </summary>
    internal sealed class Tracker
    {
        private readonly List<Segment> segments = new List<Segment>();
        private readonly List<FileSpan> spans = new List<FileSpan>();
        private readonly List<Marker> markers = new List<Marker>();
        private readonly Dictionary<string, FileSpan> openSpans = new Dictionary<string, FileSpan>();
        private readonly Dictionary<DateTime, int> dayVersions = new Dictionary<DateTime, int>();

        private DateTime lastEventTime = DateTime.MinValue;
        private DateTime? stopTime;
        private StopReason stopReason;

        private bool sleeping;
        private bool switchedOut;
        private bool locked;
        private bool idle;
        private ItemInfo foreground;

        public IReadOnlyList<Segment> Segments => segments;

        public IReadOnlyList<FileSpan> Spans => spans;

        public IReadOnlyList<Marker> Markers => markers;

        /// <summary>日ごとの変更回数。日の内容が変わるたびに増える。</summary>
        public IReadOnlyDictionary<DateTime, int> DayVersions => dayVersions;

        public bool IsRecording { get; private set; }

        public Segment CurrentSegment { get; private set; }

        /// <summary>記録中に最後に受け取ったイベントの時刻。</summary>
        public DateTime LastEventTime => lastEventTime;

        public int GetDayVersion(DateTime day)
        {
            int v;
            return dayVersions.TryGetValue(day.Date, out v) ? v : 0;
        }

        public void Apply(RecordEvent e)
        {
            if (e == null) throw new ArgumentNullException(nameof(e));

            if (e.Type == EventType.Start)
            {
                ApplyStart(e.Time);
                return;
            }

            if (!IsRecording)
            {
                return;
            }

            if (e.Time > lastEventTime)
            {
                lastEventTime = e.Time;
            }

            var t = e.Time;
            switch (e.Type)
            {
                case EventType.Stop:
                    CloseAll(t);
                    IsRecording = false;
                    stopTime = Max(t, lastEventTime);
                    stopReason = e.Reason;
                    break;

                case EventType.Heartbeat:
                    break;

                case EventType.Foreground:
                {
                    var item = e.Item;
                    FileSpan open;
                    if (item.Path.Length == 0 && openSpans.TryGetValue(item.Key, out open) && open.Item.Path.Length > 0)
                    {
                        // 同じ文書をパス付きで把握済みなら、そちらの情報を使う
                        item = open.Item;
                    }
                    foreground = item;
                    // Office 連携でパスまで確認できた文書は、前面だった時間が短くても「開いていた」とみなす
                    EnsureSpan(item, t, IsConfirmedOfficeDocument(item));
                    Recompute(t);
                    break;
                }

                case EventType.Idle:
                    idle = true;
                    Recompute(t);
                    break;

                case EventType.Busy:
                    idle = false;
                    Recompute(t);
                    break;

                case EventType.Lock:
                    locked = true;
                    Recompute(t);
                    break;

                case EventType.Unlock:
                    if (!locked) break;
                    locked = false;
                    idle = false;
                    Recompute(t);
                    break;

                case EventType.Sleep:
                    sleeping = true;
                    Recompute(t);
                    break;

                case EventType.Resume:
                    if (!sleeping) break;
                    sleeping = false;
                    idle = false;
                    Recompute(t);
                    break;

                case EventType.SwitchOut:
                    switchedOut = true;
                    Recompute(t);
                    break;

                case EventType.SwitchIn:
                    if (!switchedOut) break;
                    switchedOut = false;
                    idle = false;
                    Recompute(t);
                    break;

                case EventType.LidClose:
                    AddMarker(t, MarkerKind.LidClosed);
                    break;

                case EventType.LidOpen:
                    AddMarker(t, MarkerKind.LidOpened);
                    break;

                case EventType.Open:
                    EnsureSpan(e.Item, t, true);
                    break;

                case EventType.Close:
                    CloseSpan(e.Item.Key, t);
                    break;
            }
        }

        /// <summary>現在進行中の項目（区間・開いている期間）が含まれる日。</summary>
        public IEnumerable<DateTime> GetInProgressDays(DateTime now)
        {
            DateTime? earliest = null;
            if (CurrentSegment != null) earliest = CurrentSegment.Start;
            foreach (var s in openSpans.Values)
            {
                if (earliest == null || s.Start < earliest.Value) earliest = s.Start;
            }
            if (earliest == null) yield break;
            for (var d = earliest.Value.Date; d <= now.Date; d = d.AddDays(1))
            {
                yield return d;
            }
        }

        /// <summary>cutoff より前に終わった項目を捨てる（メモリ節約）。</summary>
        public void Prune(DateTime cutoff)
        {
            segments.RemoveAll(s => s.End.HasValue && s.End.Value < cutoff);
            spans.RemoveAll(s => s.End.HasValue && s.End.Value < cutoff);
            markers.RemoveAll(m => m.Time < cutoff);
            foreach (var day in dayVersions.Keys.Where(d => d < cutoff.Date).ToList())
            {
                dayVersions.Remove(day);
            }
        }

        private void ApplyStart(DateTime t)
        {
            if (IsRecording)
            {
                // 前のセッションが STOP なしで終わっている（電源断・強制終了など）
                var end = lastEventTime;
                CloseAll(end);
                AddGap(SegmentKind.Interrupted, end, t);
            }
            else if (stopTime.HasValue)
            {
                AddGap(GapKindOf(stopReason), stopTime.Value, t);
            }

            IsRecording = true;
            stopTime = null;
            sleeping = switchedOut = locked = idle = false;
            foreground = null;
            CurrentSegment = null;
            if (t > lastEventTime) lastEventTime = t;
            AddMarker(t, MarkerKind.RecordingStarted);
        }

        private static SegmentKind GapKindOf(StopReason reason)
        {
            switch (reason)
            {
                case StopReason.Shutdown: return SegmentKind.StoppedShutdown;
                case StopReason.Logoff: return SegmentKind.StoppedLogoff;
                default: return SegmentKind.StoppedUser;
            }
        }

        private SegmentKind? DesiredKind()
        {
            if (sleeping) return SegmentKind.Sleep;
            if (switchedOut) return SegmentKind.SwitchedOut;
            if (locked) return SegmentKind.Locked;
            if (idle) return SegmentKind.Idle;
            if (foreground != null) return SegmentKind.Active;
            return null;
        }

        private void Recompute(DateTime t)
        {
            var kind = DesiredKind();
            var item = kind == SegmentKind.Active ? foreground : null;
            var current = CurrentSegment;

            if (current != null && kind.HasValue && current.Kind == kind.Value && current.Key == item?.Key)
            {
                return;
            }
            if (current == null && !kind.HasValue)
            {
                return;
            }

            var at = t;
            if (current != null)
            {
                if (at < current.Start) at = current.Start;
                current.End = at;
                Touch(current.Start, at);
            }

            if (!kind.HasValue)
            {
                CurrentSegment = null;
                return;
            }

            CurrentSegment = new Segment(at, null, kind.Value, item);
            segments.Add(CurrentSegment);
            Touch(at, at);
        }

        private void EnsureSpan(ItemInfo item, DateTime t, bool confirmedOpen)
        {
            FileSpan span;
            if (openSpans.TryGetValue(item.Key, out span))
            {
                if (confirmedOpen) span.ConfirmedOpen = true;
                if (span.Item.Path.Length == 0 && item.Path.Length > 0) span.Item = item;
                return;
            }
            span = new FileSpan(item, t, null, confirmedOpen);
            openSpans[item.Key] = span;
            spans.Add(span);
            Touch(t, t);
        }

        private void CloseSpan(string key, DateTime t)
        {
            FileSpan span;
            if (!openSpans.TryGetValue(key, out span)) return;
            span.End = Max(t, span.Start);
            openSpans.Remove(key);
            Touch(span.Start, span.End.Value);
        }

        private void CloseAll(DateTime t)
        {
            if (CurrentSegment != null)
            {
                CurrentSegment.End = Max(t, CurrentSegment.Start);
                Touch(CurrentSegment.Start, CurrentSegment.End.Value);
                CurrentSegment = null;
            }
            foreach (var span in openSpans.Values)
            {
                span.End = Max(t, span.Start);
                Touch(span.Start, span.End.Value);
            }
            openSpans.Clear();
        }

        private void AddGap(SegmentKind kind, DateTime from, DateTime to)
        {
            if (to <= from) return;
            segments.Add(new Segment(from, to, kind, null));
            Touch(from, to);
        }

        private void AddMarker(DateTime t, MarkerKind kind)
        {
            markers.Add(new Marker(t, kind));
            Touch(t, t);
        }

        private void Touch(DateTime from, DateTime to)
        {
            for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            {
                int v;
                dayVersions.TryGetValue(d, out v);
                dayVersions[d] = v + 1;
            }
        }

        private static bool IsConfirmedOfficeDocument(ItemInfo item)
        {
            return item.Path.Length > 0 && item.Key.StartsWith("O|", StringComparison.Ordinal);
        }

        private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    }
}
