using System;
using Record.Core;
using Record.Storage;
using Xunit;

namespace Record.Tests
{
    public class JournalCodecTests
    {
        private static readonly DateTime At = new DateTime(2026, 11, 28, 9, 2, 11, 123);

        [Theory]
        [InlineData(EventType.Start)]
        [InlineData(EventType.Heartbeat)]
        [InlineData(EventType.Idle)]
        [InlineData(EventType.Busy)]
        [InlineData(EventType.Lock)]
        [InlineData(EventType.Unlock)]
        [InlineData(EventType.Sleep)]
        [InlineData(EventType.Resume)]
        [InlineData(EventType.SwitchOut)]
        [InlineData(EventType.SwitchIn)]
        [InlineData(EventType.LidClose)]
        [InlineData(EventType.LidOpen)]
        public void Simple_events_round_trip(EventType type)
        {
            var e = JournalCodec.Decode(JournalCodec.Encode(RecordEvent.Simple(At, type)));
            Assert.Equal(type, e.Type);
            Assert.Equal(At, e.Time);
        }

        [Theory]
        [InlineData(StopReason.User)]
        [InlineData(StopReason.Shutdown)]
        [InlineData(StopReason.Logoff)]
        public void Stop_round_trips_reason(StopReason reason)
        {
            var e = JournalCodec.Decode(JournalCodec.Encode(RecordEvent.Stop(At, reason)));
            Assert.Equal(EventType.Stop, e.Type);
            Assert.Equal(reason, e.Reason);
        }

        [Fact]
        public void Foreground_round_trips_fields_with_special_characters()
        {
            var item = ItemInfo.Create("Microsoft Excel", "a\tb\\c\r\nd.xlsx", @"C:\Users\x\見積 - コピー.xlsx");
            var e = JournalCodec.Decode(JournalCodec.Encode(RecordEvent.Foreground(At, item)));
            Assert.Equal(EventType.Foreground, e.Type);
            Assert.Equal(item.Key, e.Item.Key);
            Assert.Equal(item.App, e.Item.App);
            Assert.Equal(item.Name, e.Item.Name);
            Assert.Equal(item.Path, e.Item.Path);
        }

        [Fact]
        public void Open_and_close_round_trip()
        {
            var item = ItemInfo.Create("Microsoft Word", "議事録.docx", @"C:\d\議事録.docx");
            var open = JournalCodec.Decode(JournalCodec.Encode(RecordEvent.Open(At, item)));
            Assert.Equal(EventType.Open, open.Type);
            Assert.Equal(item.Path, open.Item.Path);

            var close = JournalCodec.Decode(JournalCodec.Encode(RecordEvent.Close(At, item.Key)));
            Assert.Equal(EventType.Close, close.Type);
            Assert.Equal(item.Key, close.Item.Key);
        }

        [Theory]
        [InlineData("")]
        [InlineData("garbage")]
        [InlineData("2026-11-28T09:02:11.123\tUNKNOWN")]
        [InlineData("2026-13-28T09:02:11.123\tSTART")]
        [InlineData("2026-11-28T09:02:11.123\tFG\tonly-key")]
        [InlineData("2026-11-28T09:02:11.123\tSTOP\tWHATEVER")]
        public void Broken_lines_decode_to_null(string line)
        {
            Assert.Null(JournalCodec.Decode(line));
        }
    }
}
