using System;
using System.Linq;
using Record.Core;
using Xunit;

namespace Record.Tests
{
    public class ReportBuilderTests
    {
        private static readonly DateTime D = new DateTime(2026, 11, 28);

        private static DateTime T(int h, int m, int s = 0) => D.AddHours(h).AddMinutes(m).AddSeconds(s);

        private static ItemInfo Item(string name) => ItemInfo.Create("App", name, @"C:\work\" + name);

        private static Tracker Started(DateTime at)
        {
            var t = new Tracker();
            t.Apply(RecordEvent.Simple(at, EventType.Start));
            return t;
        }

        private static DayReport Day(Tracker t, DateTime now, DateTime day)
        {
            return ReportBuilder.Build(t, now, new[] { day })[day];
        }

        [Fact]
        public void Short_foreground_is_absorbed_into_previous_and_merged()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 10), Item("b.txt")));
            t.Apply(RecordEvent.Foreground(T(9, 10, 3), Item("a.xlsx")));
            t.Apply(RecordEvent.Stop(T(9, 20), StopReason.User));

            var r = Day(t, T(10, 0), D);
            var active = r.Timeline.Where(x => x.Kind == "アクティブ").ToList();
            Assert.Single(active);
            Assert.Equal(T(9, 0), active[0].Start);
            Assert.Equal(T(9, 20), active[0].End);

            Assert.Single(r.Files);
            Assert.Equal("a.xlsx", r.Files[0].Name);
            Assert.Equal(TimeSpan.FromMinutes(20), r.Files[0].Active);
        }

        [Fact]
        public void Timeline_has_points_before_segments_at_same_time()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            var r = Day(t, T(9, 30), D);
            Assert.Equal("記録開始", r.Timeline[0].Kind);
            Assert.True(r.Timeline[0].IsPoint);
            Assert.Equal("アクティブ", r.Timeline[1].Kind);
            Assert.Equal(T(9, 30), r.Timeline[1].End);
        }

        [Fact]
        public void Midnight_splits_segments_and_spans()
        {
            var t = Started(T(23, 30));
            t.Apply(RecordEvent.Foreground(T(23, 30), Item("a.xlsx")));
            var next = D.AddDays(1);
            t.Apply(RecordEvent.Stop(next.AddMinutes(30), StopReason.User));

            var reports = ReportBuilder.Build(t, next.AddHours(1), new[] { D, next });
            var r1 = reports[D];
            var r2 = reports[next];

            var a1 = r1.Timeline.Single(x => x.Kind == "アクティブ");
            Assert.Equal(T(23, 30), a1.Start);
            Assert.Equal(next, a1.End);
            var a2 = r2.Timeline.Single(x => x.Kind == "アクティブ");
            Assert.Equal(next, a2.Start);
            Assert.Equal(next.AddMinutes(30), a2.End);

            Assert.Equal(TimeSpan.FromMinutes(30), r1.Files.Single().Active);
            Assert.Equal(next, r1.Files.Single().End);
            Assert.False(r1.Files.Single().IsOpen);
            Assert.Equal(TimeSpan.FromMinutes(30), r2.Files.Single().Active);
        }

        [Fact]
        public void Open_span_reports_open_until_now()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            var r = Day(t, T(10, 0), D);
            var f = r.Files.Single();
            Assert.True(f.IsOpen);
            Assert.Equal(TimeSpan.FromHours(1), f.OpenDuration);
            Assert.Equal(TimeSpan.FromHours(1), f.Active);
        }

        [Fact]
        public void Idle_is_excluded_from_active_total()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Simple(T(9, 40), EventType.Idle));
            t.Apply(RecordEvent.Simple(T(9, 52), EventType.Busy));
            t.Apply(RecordEvent.Stop(T(10, 0), StopReason.User));

            var r = Day(t, T(11, 0), D);
            Assert.Equal(TimeSpan.FromMinutes(48), r.Files.Single().Active);
            Assert.Equal(TimeSpan.FromHours(1), r.Files.Single().OpenDuration);
            Assert.Contains(r.Timeline, x => x.Kind == "離席" && x.Start == T(9, 40) && x.End == T(9, 52));
        }

        [Fact]
        public void Foreground_only_spans_with_little_activity_are_dropped_but_office_spans_kept()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Open(T(9, 0), Item("opened.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("main.docx")));
            t.Apply(RecordEvent.Foreground(T(9, 5), Item("passing.txt")));
            t.Apply(RecordEvent.Foreground(T(9, 5, 2), Item("main.docx")));

            var r = Day(t, T(10, 0), D);
            var names = r.Files.Select(f => f.Name).ToList();
            Assert.Contains("opened.xlsx", names);
            Assert.Contains("main.docx", names);
            Assert.DoesNotContain("passing.txt", names);
            Assert.Equal(TimeSpan.Zero, r.Files.Single(f => f.Name == "opened.xlsx").Active);
        }

        [Fact]
        public void Reopen_within_60_seconds_is_merged()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Close(T(9, 10), Item("a.xlsx").Key));
            t.Apply(RecordEvent.Foreground(T(9, 10, 30), Item("b.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 10, 40), Item("a.xlsx")));
            t.Apply(RecordEvent.Stop(T(9, 30), StopReason.User));

            var r = Day(t, T(10, 0), D);
            var a = r.Files.Where(f => f.Name == "a.xlsx").ToList();
            Assert.Single(a);
            Assert.Equal(T(9, 0), a[0].Start);
            Assert.Equal(T(9, 30), a[0].End);
        }

        [Fact]
        public void Reopen_after_60_seconds_is_separate_row()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Close(T(9, 10), Item("a.xlsx").Key));
            t.Apply(RecordEvent.Foreground(T(9, 10), Item("b.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 20), Item("a.xlsx")));
            t.Apply(RecordEvent.Stop(T(9, 30), StopReason.User));

            var r = Day(t, T(10, 0), D);
            Assert.Equal(2, r.Files.Count(f => f.Name == "a.xlsx"));
        }

        [Fact]
        public void Day_with_only_gap_has_no_report()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Stop(T(17, 0), StopReason.Shutdown));
            t.Apply(RecordEvent.Simple(D.AddDays(3).AddHours(9), EventType.Start));

            var reports = ReportBuilder.Build(t, D.AddDays(3).AddHours(10), new[] { D, D.AddDays(1), D.AddDays(3) });
            Assert.NotNull(reports[D]);
            Assert.Null(reports[D.AddDays(1)]);
            Assert.NotNull(reports[D.AddDays(3)]);
            Assert.Contains(reports[D].Timeline, x => x.Kind == "停止中（シャットダウン・再起動）" && x.End == D.AddDays(1));
            Assert.Contains(reports[D.AddDays(3)].Timeline, x => x.Kind == "停止中（シャットダウン・再起動）" && x.Start == D.AddDays(3));
        }

        [Fact]
        public void Files_are_sorted_by_start()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("b.xlsx")));
            t.Apply(RecordEvent.Open(T(8, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 30), Item("c.xlsx")));
            var r = Day(t, T(10, 0), D);
            Assert.Equal(new[] { "a.xlsx", "b.xlsx", "c.xlsx" }, r.Files.Select(f => f.Name).ToArray());
        }
    }
}
