using System;
using Record.Capture;
using Record.Win32;
using Xunit;

namespace Record.Tests
{
    public class LidStateFilterTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 11, 28, 9, 0, 0);

        [Fact]
        public void Initial_report_right_after_registration_is_not_recorded()
        {
            var f = new LidStateFilter();
            f.Reset(T0);
            Assert.False(f.ShouldReport(true, T0.AddMilliseconds(50)));
            Assert.True(f.ShouldReport(false, T0.AddMinutes(10)));
            Assert.True(f.ShouldReport(true, T0.AddMinutes(20)));
        }

        [Fact]
        public void First_change_is_recorded_when_no_initial_report_arrives()
        {
            var f = new LidStateFilter();
            f.Reset(T0);
            Assert.True(f.ShouldReport(false, T0.AddMinutes(30)));
        }

        [Fact]
        public void Duplicate_state_is_ignored()
        {
            var f = new LidStateFilter();
            f.Reset(T0);
            Assert.False(f.ShouldReport(true, T0));
            Assert.False(f.ShouldReport(true, T0.AddMinutes(5)));
            Assert.True(f.ShouldReport(false, T0.AddMinutes(6)));
            Assert.False(f.ShouldReport(false, T0.AddMinutes(7)));
        }

        [Fact]
        public void Reset_forgets_previous_state()
        {
            var f = new LidStateFilter();
            f.Reset(T0);
            f.ShouldReport(true, T0);
            f.Reset(T0.AddHours(1));
            Assert.False(f.ShouldReport(true, T0.AddHours(1).AddSeconds(1)));
        }
    }

    public class AppNameTests
    {
        [Theory]
        [InlineData("Microsoft Excel", "Microsoft Office", @"C:\x\EXCEL.EXE", "Microsoft Excel")]
        [InlineData("Notepad.exe", "Notepad", @"C:\x\Notepad.exe", "Notepad")]
        [InlineData("notepad", "Microsoft® Windows® Operating System", @"C:\x\notepad.exe", "Microsoft® Windows® Operating System")]
        [InlineData("", "Google Chrome", @"C:\x\chrome.exe", "Google Chrome")]
        [InlineData("", "", @"C:\x\CalculatorApp.exe", "CalculatorApp")]
        [InlineData("Tool.exe", "", @"C:\x\tool.exe", "Tool")]
        [InlineData(null, null, null, "不明")]
        public void Choose_display_name(string description, string product, string file, string expected)
        {
            Assert.Equal(expected, ProcessInfo.ChooseDisplayName(description, product, file));
        }
    }
}
