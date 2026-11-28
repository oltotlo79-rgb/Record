using System;
using System.Globalization;
using Record.Core;

namespace Record.Excel
{
    /// <summary>1日分のレポートを日付シートにする。</summary>
    internal static class DaySheetRenderer
    {
        public const int ColumnCount = 7;

        private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");

        public static string SheetName(DateTime date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        public static XlsxSheet Render(DayReport report, string userName, string machineName, DateTime updatedAt)
        {
            var date = report.Date;
            var w = new WorksheetBuilder(SheetName(date));
            w.SetColumnWidths(11, 15, 15, 34, 26, 50, 70);
            w.FreezeTopRows(2);

            w.AddRow(Cell.Text("操作記録　" + date.ToString("yyyy-MM-dd（ddd）", Japanese), CellStyle.Title));
            w.AddRow(Cell.Text(
                "ユーザー名：" + userName +
                "　　PC名：" + machineName +
                "　　最終更新：" + updatedAt.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture)));
            w.AddRow();

            w.AddRow(Cell.Text("■ファイル別", CellStyle.Section));
            w.AddRow(
                Header("開始"), Header("終了"), Header("開いていた時間"), Header("アクティブ合計"),
                Header("アプリ"), Header("ファイル名"), Header("場所（フルパス）"));
            if (report.Files.Count == 0)
            {
                w.AddRow(Cell.Text("（記録なし）"));
            }
            foreach (var f in report.Files)
            {
                w.AddRow(
                    TimeOfDay(f.Start, date),
                    f.IsOpen ? Cell.Text("（開いている）") : TimeOfDay(f.End, date),
                    DurationBetween(f.Start, f.End),
                    Duration(f.Active),
                    Cell.Text(f.App),
                    Cell.Text(f.Name),
                    Cell.Text(f.Path));
            }
            w.AddRow();

            w.AddRow(Cell.Text("■時系列", CellStyle.Section));
            var headerRow = w.AddRow(
                Header("開始"), Header("終了"), Header("時間"), Header("種別"),
                Header("アプリ"), Header("ファイル名／タイトル"), Header("場所（フルパス）"));
            foreach (var t in report.Timeline)
            {
                w.AddRow(
                    TimeOfDay(t.Start, date),
                    TimeOfDay(t.End, date),
                    t.IsPoint ? Cell.Empty : DurationBetween(t.Start, t.End),
                    Cell.Text(t.Kind),
                    Cell.Text(t.App),
                    Cell.Text(t.Name),
                    Cell.Text(t.Path));
            }
            w.SetAutoFilter(headerRow, w.RowCount, 1, ColumnCount);

            return w.Build();
        }

        private static Cell Header(string text) => Cell.Text(text, CellStyle.Header);

        /// <summary>シートの日付の0時からの経過日数（24:00 は 1.0）。秒未満は切り捨て。表示は [hh]:mm:ss。</summary>
        private static Cell TimeOfDay(DateTime time, DateTime date)
        {
            return Cell.Number(WholeSeconds(time, date) / 86400.0, CellStyle.Time);
        }

        /// <summary>表示上の開始・終了（秒単位）の差。表の「終了−開始」と一致させる。</summary>
        private static Cell DurationBetween(DateTime start, DateTime end)
        {
            var seconds = Math.Max(0, WholeSeconds(end, start.Date) - WholeSeconds(start, start.Date));
            return Cell.Number(seconds / 86400.0, CellStyle.Duration);
        }

        private static double WholeSeconds(DateTime time, DateTime date)
        {
            return Math.Floor((time - date).TotalSeconds);
        }

        private static Cell Duration(TimeSpan span)
        {
            var seconds = Math.Round(Math.Max(0, span.TotalSeconds));
            return Cell.Number(seconds / 86400.0, CellStyle.Duration);
        }
    }
}
