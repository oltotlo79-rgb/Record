using System;
using System.Collections.Generic;
using System.Linq;
using Record.Core;

namespace Record.Excel
{
    /// <summary>
    /// Tracker の内容を、変更のあった月だけ記録 Excel に書き出す。
    /// 日ごとのシートはキャッシュし、内容が変わった日だけ作り直す。
    /// </summary>
    internal sealed class ExportService
    {
        private readonly Tracker tracker;
        private readonly WorkbookExporter exporter;
        private readonly string userName;
        private readonly string machineName;

        private readonly Dictionary<DateTime, CachedSheet> cache = new Dictionary<DateTime, CachedSheet>();
        private readonly Dictionary<DateTime, int> exported = new Dictionary<DateTime, int>();
        private DateTime? lastExportTime;

        public ExportService(Tracker tracker, WorkbookExporter exporter, string userName, string machineName)
        {
            this.tracker = tracker;
            this.exporter = exporter;
            this.userName = userName;
            this.machineName = machineName;
        }

        public WorkbookExporter Exporter => exporter;

        /// <summary>今ある内容はすべて出力済みとみなす（起動時、過去の月を書き直さないため）。</summary>
        public void MarkAllExported()
        {
            foreach (var kv in tracker.DayVersions)
            {
                exported[kv.Key] = kv.Value;
            }
        }

        /// <summary>
        /// 必要な月を書き出す。すべて成功したら true。
        /// </summary>
        /// <param name="now">集計時点。</param>
        /// <param name="includeCurrentMonth">当月を必ず書くか（記録中・ファイルを開く要求時）。</param>
        public bool Export(DateTime now, bool includeCurrentMonth)
        {
            var months = new SortedSet<DateTime>();
            var currentMonth = new DateTime(now.Year, now.Month, 1);
            if (includeCurrentMonth) months.Add(currentMonth);

            foreach (var kv in tracker.DayVersions)
            {
                int v;
                if (!exported.TryGetValue(kv.Key, out v) || v != kv.Value)
                {
                    months.Add(new DateTime(kv.Key.Year, kv.Key.Month, 1));
                }
            }
            if (lastExportTime.HasValue && lastExportTime.Value.Date < now.Date)
            {
                var d = lastExportTime.Value.Date;
                months.Add(new DateTime(d.Year, d.Month, 1));
            }

            var allOk = true;
            foreach (var month in months)
            {
                allOk &= ExportMonth(month, now);
                if (month != currentMonth)
                {
                    // 過去の月のキャッシュは持ち続けない
                    foreach (var day in cache.Keys.Where(k => k.Year == month.Year && k.Month == month.Month).ToList())
                    {
                        cache.Remove(day);
                    }
                }
            }
            if (allOk) lastExportTime = now;
            return allOk;
        }

        public string CurrentMonthPath(DateTime now) => exporter.GetPath(now.Year, now.Month);

        private bool ExportMonth(DateTime month, DateTime now)
        {
            var monthEnd = month.AddMonths(1);
            var candidates = new SortedSet<DateTime>(
                tracker.DayVersions.Keys
                    .Concat(tracker.GetInProgressDays(now))
                    .Where(d => d >= month && d < monthEnd && d <= now.Date));

            var regen = new List<DateTime>();
            foreach (var day in candidates)
            {
                CachedSheet c;
                var version = tracker.GetDayVersion(day);
                var sinceLastExport = !lastExportTime.HasValue || day >= lastExportTime.Value.Date;
                if (!cache.TryGetValue(day, out c) || c.Version != version || sinceLastExport)
                {
                    regen.Add(day);
                }
            }

            if (regen.Count > 0)
            {
                var reports = ReportBuilder.Build(tracker, now, regen);
                foreach (var day in regen)
                {
                    var report = reports[day];
                    if (report == null)
                    {
                        cache[day] = new CachedSheet(tracker.GetDayVersion(day), null);
                    }
                    else
                    {
                        cache[day] = new CachedSheet(tracker.GetDayVersion(day), DaySheetRenderer.Render(report, userName, machineName, now));
                    }
                }
            }

            var sheets = candidates
                .Select(d => { CachedSheet c; return cache.TryGetValue(d, out c) ? c.Sheet : null; })
                .Where(s => s != null)
                .ToList();
            if (sheets.Count == 0)
            {
                MarkExported(candidates);
                return true;
            }

            var ok = exporter.Write(exporter.GetPath(month.Year, month.Month), sheets);
            if (ok) MarkExported(candidates);
            return ok;
        }

        private void MarkExported(IEnumerable<DateTime> days)
        {
            foreach (var day in days)
            {
                exported[day] = tracker.GetDayVersion(day);
            }
        }

        private sealed class CachedSheet
        {
            public CachedSheet(int version, XlsxSheet sheet)
            {
                Version = version;
                Sheet = sheet;
            }

            public int Version { get; }

            public XlsxSheet Sheet { get; }
        }
    }
}
