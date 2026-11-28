using System;
using System.Collections.Generic;
using System.Linq;

namespace Record.Core
{
    /// <summary>
    /// Tracker の区間・期間・時点記録から、日ごとのレポート（ファイル別・時系列）を作る。
    /// 5秒未満の切り替えの吸収、同種区間の結合、0時での分割、アクティブ合計の計算を行う。
    /// </summary>
    internal static class ReportBuilder
    {
        /// <summary>これ未満のアクティブ区間は直前のアクティブ区間に含める（R-04）。</summary>
        public static readonly TimeSpan AbsorbThreshold = TimeSpan.FromSeconds(5);

        /// <summary>同じ項目を閉じてからこの時間以内に開き直した場合は1行にまとめる（X-08）。</summary>
        public static readonly TimeSpan ReopenMergeGap = TimeSpan.FromSeconds(60);

        public static Dictionary<DateTime, DayReport> Build(Tracker tracker, DateTime now, IEnumerable<DateTime> days)
        {
            return Build(tracker.Segments, tracker.Spans, tracker.Markers, now, days);
        }

        /// <summary>
        /// 指定した日のレポートを作る。内容のない日（記録が止まっていた区間しかない日を含む）の値は null。
        /// </summary>
        public static Dictionary<DateTime, DayReport> Build(
            IReadOnlyList<Segment> segments,
            IReadOnlyList<FileSpan> spans,
            IReadOnlyList<Marker> markers,
            DateTime now,
            IEnumerable<DateTime> days)
        {
            var dayList = days.Select(d => d.Date).Distinct().OrderBy(d => d).ToList();
            var result = new Dictionary<DateTime, DayReport>();
            if (dayList.Count == 0) return result;

            var rangeStart = dayList[0];
            var rangeEnd = dayList[dayList.Count - 1].AddDays(1);

            var mergedSpans = MergeSpans(spans, now, rangeStart - ReopenMergeGap, rangeEnd + ReopenMergeGap);

            var windowStart = rangeStart;
            foreach (var s in mergedSpans)
            {
                if (s.Start < windowStart) windowStart = s.Start;
            }
            windowStart = windowStart.AddDays(-1);

            var normalized = Normalize(segments, now, windowStart, rangeEnd);
            var activeByKey = new Dictionary<string, List<Seg>>();
            foreach (var s in normalized)
            {
                if (s.Kind != SegmentKind.Active || s.Item == null) continue;
                List<Seg> list;
                if (!activeByKey.TryGetValue(s.Item.Key, out list))
                {
                    list = new List<Seg>();
                    activeByKey[s.Item.Key] = list;
                }
                list.Add(s);
            }

            var keptSpans = mergedSpans
                .Where(s => s.ConfirmedOpen || ActiveOverlap(activeByKey, s.Item.Key, s.Start, s.End ?? now) >= AbsorbThreshold)
                .ToList();

            foreach (var day in dayList)
            {
                result[day] = BuildDay(day, now, normalized, keptSpans, markers, activeByKey);
            }
            return result;
        }

        private static DayReport BuildDay(
            DateTime day,
            DateTime now,
            List<Seg> normalized,
            List<Span> spans,
            IReadOnlyList<Marker> markers,
            Dictionary<string, List<Seg>> activeByKey)
        {
            var dayStart = day;
            var dayEnd = day.AddDays(1);
            var report = new DayReport(day);
            var hasContent = false;

            var timeline = new List<TimelineRow>();
            foreach (var s in normalized)
            {
                if (s.Start >= dayEnd || s.End <= dayStart) continue;
                var rowStart = Max(s.Start, dayStart);
                var rowEnd = Min(s.End, dayEnd);
                if (rowEnd <= rowStart) continue;
                timeline.Add(new TimelineRow
                {
                    Start = rowStart,
                    End = rowEnd,
                    IsPoint = false,
                    Kind = Labels.Of(s.Kind),
                    App = s.Item?.App ?? "",
                    Name = s.Item?.Name ?? "",
                    Path = s.Item?.Path ?? "",
                });
                if (!Labels.IsGap(s.Kind)) hasContent = true;
            }

            foreach (var m in markers)
            {
                if (m.Time < dayStart || m.Time >= dayEnd) continue;
                timeline.Add(new TimelineRow
                {
                    Start = m.Time,
                    End = m.Time,
                    IsPoint = true,
                    Kind = Labels.Of(m.Kind),
                    App = "",
                    Name = "",
                    Path = "",
                });
                hasContent = true;
            }

            report.Timeline.AddRange(timeline.OrderBy(r => r.Start).ThenBy(r => r.IsPoint ? 0 : 1));

            var files = new List<FileRow>();
            foreach (var s in spans)
            {
                var spanEnd = s.End ?? now;
                if (s.Start >= dayEnd) continue;
                if (spanEnd < dayStart) continue;
                if (spanEnd == dayStart && s.Start < dayStart) continue; // 前日の24:00ちょうどに終わった
                var rowStart = Max(s.Start, dayStart);
                var rowEnd = Min(spanEnd, dayEnd);
                if (rowEnd < rowStart) continue;
                files.Add(new FileRow
                {
                    App = s.Item.App,
                    Name = s.Item.Name,
                    Path = s.Item.Path,
                    Start = rowStart,
                    End = rowEnd,
                    IsOpen = s.End == null && spanEnd <= dayEnd,
                    OpenDuration = rowEnd - rowStart,
                    Active = ActiveOverlap(activeByKey, s.Item.Key, rowStart, rowEnd),
                });
                hasContent = true;
            }
            report.Files.AddRange(files.OrderBy(f => f.Start).ThenBy(f => f.Name, StringComparer.CurrentCulture));

            return hasContent ? report : null;
        }

        /// <summary>区間を確定させ（進行中は now まで）、5秒未満の吸収と同種結合を行う。</summary>
        private static List<Seg> Normalize(IReadOnlyList<Segment> segments, DateTime now, DateTime windowStart, DateTime windowEnd)
        {
            var materialized = new List<Seg>();
            foreach (var s in segments)
            {
                var end = s.End ?? now;
                if (end <= s.Start) continue;
                if (end <= windowStart || s.Start >= windowEnd) continue;
                materialized.Add(new Seg { Start = s.Start, End = end, Kind = s.Kind, Item = s.Item });
            }

            var result = new List<Seg>(materialized.Count);
            foreach (var s in materialized.OrderBy(x => x.Start))
            {
                var last = result.Count > 0 ? result[result.Count - 1] : null;
                if (last != null && last.End == s.Start)
                {
                    var shortActive = s.Kind == SegmentKind.Active && s.End - s.Start < AbsorbThreshold;
                    if (shortActive && last.Kind == SegmentKind.Active)
                    {
                        last.End = s.End;
                        continue;
                    }
                    if (last.Kind == s.Kind && last.Item?.Key == s.Item?.Key)
                    {
                        last.End = s.End;
                        continue;
                    }
                }
                result.Add(s);
            }
            return result;
        }

        /// <summary>同じ項目で間隔が短い期間を結合する。</summary>
        private static List<Span> MergeSpans(IReadOnlyList<FileSpan> spans, DateTime now, DateTime from, DateTime to)
        {
            var selected = spans
                .Where(s => s.Start < to && (s.End ?? now) >= from)
                .Select(s => new Span { Item = s.Item, Start = s.Start, End = s.End, ConfirmedOpen = s.ConfirmedOpen })
                .ToList();

            var result = new List<Span>();
            foreach (var group in selected.GroupBy(s => s.Item.Key))
            {
                Span current = null;
                foreach (var s in group.OrderBy(x => x.Start))
                {
                    if (current != null && current.End.HasValue && s.Start - current.End.Value <= ReopenMergeGap)
                    {
                        current.End = s.End.HasValue && s.End.Value < current.End.Value ? current.End : s.End;
                        current.ConfirmedOpen |= s.ConfirmedOpen;
                        if (current.Item.Path.Length == 0 && s.Item.Path.Length > 0) current.Item = s.Item;
                        continue;
                    }
                    current = s;
                    result.Add(current);
                }
            }
            return result;
        }

        private static TimeSpan ActiveOverlap(Dictionary<string, List<Seg>> activeByKey, string key, DateTime from, DateTime to)
        {
            List<Seg> list;
            if (!activeByKey.TryGetValue(key, out list)) return TimeSpan.Zero;
            var total = TimeSpan.Zero;
            foreach (var s in list)
            {
                var a = Max(s.Start, from);
                var b = Min(s.End, to);
                if (b > a) total += b - a;
            }
            return total;
        }

        private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;

        private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;

        private sealed class Seg
        {
            public DateTime Start;
            public DateTime End;
            public SegmentKind Kind;
            public ItemInfo Item;
        }

        private sealed class Span
        {
            public ItemInfo Item;
            public DateTime Start;
            public DateTime? End;
            public bool ConfirmedOpen;
        }
    }
}
