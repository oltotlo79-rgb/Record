using System;
using System.IO;
using System.Linq;
using Record.Core;
using Record.Storage;
using Xunit;

namespace Record.Tests
{
    public sealed class JournalStoreTests : IDisposable
    {
        private static readonly DateTime D = new DateTime(2026, 11, 28, 9, 0, 0);
        private readonly string dir;

        public JournalStoreTests()
        {
            dir = Path.Combine(Path.GetTempPath(), "RecordJournal_" + Guid.NewGuid().ToString("N"));
        }

        public void Dispose()
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Fact]
        public void Appended_events_are_read_back_in_order()
        {
            using (var store = new JournalStore(dir))
            {
                store.Append(RecordEvent.Simple(D, EventType.Start), D);
                store.Append(RecordEvent.Foreground(D, ItemInfo.Create("A", "x", "")), D);
                store.Append(RecordEvent.Simple(D.AddDays(1), EventType.Heartbeat), D.AddDays(1));
                store.FlushToDisk();

                var events = store.ReadFrom(D.Date).ToList();
                Assert.Equal(new[] { EventType.Start, EventType.Foreground, EventType.Heartbeat }, events.Select(e => e.Type).ToArray());
            }
        }

        [Fact]
        public void Events_go_to_file_of_write_date_not_event_date()
        {
            using (var store = new JournalStore(dir))
            {
                store.Append(RecordEvent.Simple(D.AddMinutes(-5), EventType.Idle), D.AddDays(1));
            }
            Assert.True(File.Exists(Path.Combine(dir, "2026-11-29.log")));
            Assert.False(File.Exists(Path.Combine(dir, "2026-11-28.log")));
        }

        [Fact]
        public void Read_from_skips_older_files_and_broken_lines()
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "2026-11-01.log"), "2026-11-01T09:00:00.000\tSTART\n");
            File.WriteAllText(Path.Combine(dir, "2026-11-28.log"), "broken\n2026-11-28T09:00:00.000\tSTART\n");
            File.WriteAllText(Path.Combine(dir, "notes.log"), "2026-11-28T09:00:00.000\tSTART\n");
            using (var store = new JournalStore(dir))
            {
                var events = store.ReadFrom(new DateTime(2026, 11, 10)).ToList();
                Assert.Single(events);
                Assert.Equal(new DateTime(2026, 11, 28, 9, 0, 0), events[0].Time);
            }
        }

        [Fact]
        public void Delete_older_than_removes_old_files_only()
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "2025-10-01.log"), "");
            File.WriteAllText(Path.Combine(dir, "2026-11-28.log"), "");
            using (var store = new JournalStore(dir))
            {
                store.DeleteOlderThan(new DateTime(2025, 10, 28));
            }
            Assert.False(File.Exists(Path.Combine(dir, "2025-10-01.log")));
            Assert.True(File.Exists(Path.Combine(dir, "2026-11-28.log")));
        }
    }
}
