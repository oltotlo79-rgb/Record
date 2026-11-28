using System;
using System.Linq;
using Record.Core;
using Xunit;

namespace Record.Tests
{
    public class TrackerTests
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

        [Fact]
        public void Foreground_changes_split_active_segments()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 10), Item("b.docx")));

            Assert.Equal(2, t.Segments.Count);
            Assert.Equal(T(9, 0), t.Segments[0].Start);
            Assert.Equal(T(9, 10), t.Segments[0].End);
            Assert.Equal(SegmentKind.Active, t.Segments[0].Kind);
            Assert.Equal("a.xlsx", t.Segments[0].Item.Name);
            Assert.Null(t.Segments[1].End);
            Assert.Equal("b.docx", t.Segments[1].Item.Name);
        }

        [Fact]
        public void Same_item_foreground_again_does_not_split()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 5), Item("a.xlsx")));
            Assert.Single(t.Segments);
        }

        [Fact]
        public void Idle_starts_at_last_input_time_and_busy_resumes_active()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Simple(T(9, 40), EventType.Idle)); // detected at 9:45, last input 9:40
            t.Apply(RecordEvent.Simple(T(9, 52), EventType.Busy));

            Assert.Equal(3, t.Segments.Count);
            Assert.Equal(T(9, 40), t.Segments[0].End);
            Assert.Equal(SegmentKind.Idle, t.Segments[1].Kind);
            Assert.Equal(T(9, 40), t.Segments[1].Start);
            Assert.Equal(T(9, 52), t.Segments[1].End);
            Assert.Equal(SegmentKind.Active, t.Segments[2].Kind);
            Assert.Equal("a.xlsx", t.Segments[2].Item.Name);
        }

        [Fact]
        public void Idle_never_goes_back_before_current_segment_start()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 42), Item("popup")));
            t.Apply(RecordEvent.Simple(T(9, 40), EventType.Idle));

            var idle = t.Segments.Single(s => s.Kind == SegmentKind.Idle);
            Assert.Equal(T(9, 42), idle.Start);
            Assert.All(t.Segments, s => Assert.True(s.End == null || s.End >= s.Start));
        }

        [Fact]
        public void Lock_has_priority_over_idle_and_unlock_clears_idle()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Simple(T(10, 0), EventType.Lock));
            t.Apply(RecordEvent.Simple(T(10, 0), EventType.Idle));
            t.Apply(RecordEvent.Simple(T(10, 30), EventType.Unlock));

            Assert.Equal(new[] { SegmentKind.Active, SegmentKind.Locked, SegmentKind.Active }, t.Segments.Select(s => s.Kind).ToArray());
            Assert.Equal(T(10, 30), t.Segments[1].End);
        }

        [Fact]
        public void Sleep_and_resume_make_sleep_segment_and_lid_markers()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Simple(T(11, 58), EventType.LidClose));
            t.Apply(RecordEvent.Simple(T(11, 58), EventType.Sleep));
            t.Apply(RecordEvent.Simple(T(13, 0), EventType.Resume));
            t.Apply(RecordEvent.Simple(T(13, 0), EventType.LidOpen));

            var sleep = t.Segments.Single(s => s.Kind == SegmentKind.Sleep);
            Assert.Equal(T(11, 58), sleep.Start);
            Assert.Equal(T(13, 0), sleep.End);
            Assert.Equal(new[] { MarkerKind.RecordingStarted, MarkerKind.LidClosed, MarkerKind.LidOpened }, t.Markers.Select(m => m.Kind).ToArray());
        }

        [Fact]
        public void Resume_while_not_sleeping_is_ignored()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Simple(T(9, 5), EventType.Resume));
            Assert.Single(t.Segments);
        }

        [Theory]
        [InlineData(StopReason.User, SegmentKind.StoppedUser)]
        [InlineData(StopReason.Shutdown, SegmentKind.StoppedShutdown)]
        [InlineData(StopReason.Logoff, SegmentKind.StoppedLogoff)]
        public void Stop_then_start_creates_gap_by_reason(StopReason reason, SegmentKind expected)
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Stop(T(12, 0), reason));
            Assert.False(t.IsRecording);
            Assert.Null(t.CurrentSegment);
            t.Apply(RecordEvent.Simple(T(13, 0), EventType.Start));

            var gap = t.Segments.Single(s => s.Kind == expected);
            Assert.Equal(T(12, 0), gap.Start);
            Assert.Equal(T(13, 0), gap.End);
        }

        [Fact]
        public void Start_without_stop_closes_previous_session_as_interrupted()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Simple(T(10, 0), EventType.Heartbeat));
            // power loss, then next boot
            t.Apply(RecordEvent.Simple(T(11, 0), EventType.Start));

            Assert.Equal(T(10, 0), t.Segments[0].End);
            Assert.Equal(T(10, 0), t.Spans[0].End);
            var gap = t.Segments.Single(s => s.Kind == SegmentKind.Interrupted);
            Assert.Equal(T(10, 0), gap.Start);
            Assert.Equal(T(11, 0), gap.End);
        }

        [Fact]
        public void Events_while_not_recording_are_ignored()
        {
            var t = new Tracker();
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Simple(T(9, 1), EventType.Lock));
            Assert.Empty(t.Segments);
            Assert.Empty(t.Spans);
        }

        [Fact]
        public void Foreground_and_open_close_maintain_file_spans()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Open(T(9, 0), Item("book.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 5), Item("book.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 6), Item("memo.txt")));
            t.Apply(RecordEvent.Close(T(9, 30), Item("book.xlsx").Key));

            Assert.Equal(2, t.Spans.Count);
            var book = t.Spans.Single(s => s.Item.Name == "book.xlsx");
            Assert.True(book.ConfirmedOpen);
            Assert.Equal(T(9, 0), book.Start);
            Assert.Equal(T(9, 30), book.End);
            var memo = t.Spans.Single(s => s.Item.Name == "memo.txt");
            Assert.False(memo.ConfirmedOpen);
            Assert.Null(memo.End);
        }

        [Fact]
        public void Office_document_with_path_and_title_only_share_one_span()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), ItemInfo.CreateOffice("Microsoft Excel", "見積", "")));
            t.Apply(RecordEvent.Open(T(9, 1), ItemInfo.CreateOffice("Microsoft Excel", "見積.xlsx", @"C:\d\見積.xlsx")));
            t.Apply(RecordEvent.Foreground(T(9, 2), Item("memo.txt")));
            t.Apply(RecordEvent.Foreground(T(9, 3), ItemInfo.CreateOffice("Microsoft Excel", "見積", "")));

            var excel = t.Spans.Single(s => s.Item.App == "Microsoft Excel");
            Assert.True(excel.ConfirmedOpen);
            Assert.Equal(@"C:\d\見積.xlsx", excel.Item.Path);
            Assert.Equal(@"C:\d\見積.xlsx", t.CurrentSegment.Item.Path);
        }

        [Fact]
        public void Confirmed_office_document_from_foreground_counts_as_open()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), ItemInfo.CreateOffice("Microsoft Excel", "a.xlsx", @"C:\d\a.xlsx")));
            Assert.True(t.Spans.Single().ConfirmedOpen);
        }

        [Fact]
        public void Stop_closes_open_spans()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Stop(T(17, 0), StopReason.User));
            Assert.Equal(T(17, 0), t.Spans[0].End);
            Assert.Equal(T(17, 0), t.Segments[0].End);
        }

        [Fact]
        public void Day_versions_change_for_touched_days()
        {
            var t = Started(T(23, 0));
            t.Apply(RecordEvent.Foreground(T(23, 0), Item("a.xlsx")));
            var before = t.GetDayVersion(D.AddDays(1));
            t.Apply(RecordEvent.Foreground(D.AddDays(1).AddMinutes(30), Item("b.xlsx")));
            Assert.NotEqual(before, t.GetDayVersion(D.AddDays(1)));
            Assert.True(t.GetDayVersion(D) > 0);
        }

        [Fact]
        public void Prune_removes_finished_items_before_cutoff()
        {
            var t = Started(T(9, 0));
            t.Apply(RecordEvent.Foreground(T(9, 0), Item("a.xlsx")));
            t.Apply(RecordEvent.Stop(T(10, 0), StopReason.User));
            t.Apply(RecordEvent.Simple(D.AddDays(3).AddHours(9), EventType.Start));
            t.Prune(D.AddDays(2));

            Assert.All(t.Segments, s => Assert.True(s.End == null || s.End >= D.AddDays(2)));
            Assert.Empty(t.Spans);
            Assert.Single(t.Markers);
        }

        [Fact]
        public void In_progress_days_cover_current_segment_and_open_spans()
        {
            var t = Started(T(22, 0));
            t.Apply(RecordEvent.Foreground(T(22, 0), Item("a.xlsx")));
            var days = t.GetInProgressDays(D.AddDays(1).AddHours(1)).ToList();
            Assert.Equal(new[] { D, D.AddDays(1) }, days);
        }
    }
}
