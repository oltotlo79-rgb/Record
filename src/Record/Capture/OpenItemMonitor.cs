using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Record.Core;
using Record.Win32;

namespace Record.Capture
{
    /// <summary>
    /// 開いている項目を追跡し、1分ごとに「開いた（Office の文書一覧）」「閉じた」を判定する。
    /// パイプラインのスレッドで使う。
    /// </summary>
    internal sealed class OpenItemMonitor
    {
        private static readonly OfficeApp[] OfficeApps = { OfficeApp.Excel, OfficeApp.Word, OfficeApp.PowerPoint };

        private readonly OfficeProbe office;
        private readonly AppNameResolver appNames;
        private readonly Dictionary<string, Tracked> tracked = new Dictionary<string, Tracked>();
        private readonly Dictionary<OfficeApp, string> officeAppNames = new Dictionary<OfficeApp, string>();

        public OpenItemMonitor(OfficeProbe office, AppNameResolver appNames)
        {
            this.office = office;
            this.appNames = appNames;
        }

        /// <summary>前面になった項目を追跡に加える（または更新する）。</summary>
        public void OnForeground(ResolvedWindow w)
        {
            var key = w.Item.Key;
            Tracked t;
            if (tracked.TryGetValue(key, out t) && t.OfficeApp != OfficeApp.None)
            {
                // Office の文書一覧で追跡中のものはそのまま
                return;
            }
            tracked[key] = new Tracked
            {
                Item = w.Item,
                Hwnd = w.Snapshot.Hwnd,
                Title = w.Snapshot.Title ?? "",
                OfficeApp = w.OfficeDocumentOf,
            };
            if (w.OfficeDocumentOf != OfficeApp.None)
            {
                officeAppNames[w.OfficeDocumentOf] = w.Item.App;
            }
        }

        /// <summary>開閉を確認し、発生したイベントを返す。</summary>
        public List<RecordEvent> Check(DateTime now)
        {
            var events = new List<RecordEvent>();
            var running = RunningOfficeProcesses();

            foreach (var app in OfficeApps)
            {
                List<string> docs;
                int pid;
                if (!running.TryGetValue(app, out pid))
                {
                    docs = new List<string>();
                }
                else
                {
                    docs = office.GetOpenDocuments(app);
                    if (docs == null) continue; // 応答なし: 今回は判定しない
                }

                var openKeys = new HashSet<string>();
                foreach (var fullName in docs)
                {
                    string name, path;
                    WindowResolver.SplitFullName(fullName, out name, out path);
                    if (path.Length == 0) continue; // 未保存の文書は対象外
                    var appName = OfficeAppName(app, pid);
                    var item = ItemInfo.CreateOffice(appName, name, path);
                    openKeys.Add(item.Key);
                    Tracked existing;
                    if (!tracked.TryGetValue(item.Key, out existing))
                    {
                        tracked[item.Key] = new Tracked { Item = item, OfficeApp = app, Title = "" };
                        events.Add(RecordEvent.Open(now, item));
                    }
                    else if (existing.OfficeApp == OfficeApp.None)
                    {
                        // タイトルだけで追跡していた文書のパスが分かった: 以後は文書一覧で開閉を判定する
                        existing.OfficeApp = app;
                        existing.Item = item;
                        events.Add(RecordEvent.Open(now, item));
                    }
                }

                foreach (var kv in tracked.Where(kv => kv.Value.OfficeApp == app && !openKeys.Contains(kv.Key)).ToList())
                {
                    tracked.Remove(kv.Key);
                    events.Add(RecordEvent.Close(now, kv.Key));
                }
            }

            foreach (var kv in tracked.Where(kv => kv.Value.OfficeApp == OfficeApp.None).ToList())
            {
                var t = kv.Value;
                if (!NativeMethods.IsWindow(t.Hwnd) || NativeMethods.GetWindowTitle(t.Hwnd) != t.Title)
                {
                    tracked.Remove(kv.Key);
                    events.Add(RecordEvent.Close(now, kv.Key));
                }
            }
            return events;
        }

        public void Clear()
        {
            tracked.Clear();
        }

        private string OfficeAppName(OfficeApp app, int pid)
        {
            string name;
            if (officeAppNames.TryGetValue(app, out name)) return name;
            name = appNames.ResolveProcess((uint)pid, AppClassifier.ProcessNameOf(app) + ".exe");
            officeAppNames[app] = name;
            return name;
        }

        private static Dictionary<OfficeApp, int> RunningOfficeProcesses()
        {
            var result = new Dictionary<OfficeApp, int>();
            Process[] processes;
            try
            {
                processes = Process.GetProcesses();
            }
            catch (Exception)
            {
                return result;
            }
            foreach (var p in processes)
            {
                try
                {
                    var app = AppClassifier.OfficeAppOf(p.ProcessName);
                    if (app != OfficeApp.None && !result.ContainsKey(app)) result[app] = p.Id;
                }
                catch (InvalidOperationException)
                {
                    // 終了済みのプロセス
                }
                finally
                {
                    p.Dispose();
                }
            }
            return result;
        }

        private sealed class Tracked
        {
            public ItemInfo Item { get; set; }

            public IntPtr Hwnd { get; set; }

            public string Title { get; set; }

            /// <summary>Office の文書一覧で開閉を判定する場合のアプリ。None ならウィンドウで判定。</summary>
            public OfficeApp OfficeApp { get; set; }
        }
    }
}
