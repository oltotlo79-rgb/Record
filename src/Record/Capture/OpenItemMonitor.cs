using System;
using System.Collections.Generic;
using System.Linq;
using Record.Core;
using Record.Win32;

namespace Record.Capture
{
    /// <summary>
    /// 開いている項目を追跡し、1分ごとに「開いた」「閉じた」を判定する。パイプラインのスレッドで使う。
    /// 「開いた」は、Office の文書一覧と、全モニターのウィンドウ一覧（前面でないもの・最小化・別の仮想デスクトップを含む）で検知する。
    /// </summary>
    internal sealed class OpenItemMonitor
    {
        private static readonly OfficeApp[] OfficeApps = { OfficeApp.Excel, OfficeApp.Word, OfficeApp.PowerPoint };

        private readonly OfficeProbe office;
        private readonly AppNameResolver appNames;
        private readonly WindowResolver resolver;
        private readonly Dictionary<string, Tracked> tracked = new Dictionary<string, Tracked>();
        private readonly Dictionary<OfficeApp, string> officeAppNames = new Dictionary<OfficeApp, string>();

        // 一度調べたウィンドウ（同じタイトルのままなら調べ直さない）
        private readonly Dictionary<IntPtr, KnownWindow> knownWindows = new Dictionary<IntPtr, KnownWindow>();

        public OpenItemMonitor(OfficeProbe office, AppNameResolver appNames, WindowResolver resolver)
        {
            this.office = office;
            this.appNames = appNames;
            this.resolver = resolver;
        }

        /// <summary>前面になった項目を追跡に加える（または更新する）。</summary>
        public void OnForeground(ResolvedWindow w)
        {
            var key = w.Item.Key;
            Tracked existing;
            var had = tracked.TryGetValue(key, out existing);
            if (had && existing.OfficeApp != OfficeApp.None)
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
                Confirmed = (had && existing.Confirmed) || w.OfficeDocumentOf != OfficeApp.None,
            };
            knownWindows[w.Snapshot.Hwnd] = new KnownWindow(w.Snapshot.Title ?? "", key);
            if (w.OfficeDocumentOf != OfficeApp.None)
            {
                officeAppNames[w.OfficeDocumentOf] = w.Item.App;
            }
        }

        /// <summary>開閉を確認し、発生したイベントを返す。</summary>
        public List<RecordEvent> Check(DateTime now)
        {
            var events = new List<RecordEvent>();
            CheckOfficeDocuments(now, events);
            CloseVanishedWindows(now, events);
            OpenAllAppWindows(now, events);
            return events;
        }

        public void Clear()
        {
            tracked.Clear();
            knownWindows.Clear();
        }

        // ---- Office の文書一覧 ----

        private void CheckOfficeDocuments(DateTime now, List<RecordEvent> events)
        {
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
                    if (docs == null) continue; // 応答なし・まだ COM に登録されていない: 今回は判定しない
                }

                var openKeys = new HashSet<string>();
                foreach (var fullName in docs)
                {
                    string name, path;
                    WindowResolver.SplitFullName(fullName, out name, out path);
                    if (path.Length == 0) continue; // 未保存の文書は対象外
                    var item = ItemInfo.CreateOffice(OfficeAppName(app, pid), name, path);
                    openKeys.Add(item.Key);
                    Tracked existing;
                    if (!tracked.TryGetValue(item.Key, out existing))
                    {
                        tracked[item.Key] = new Tracked { Item = item, OfficeApp = app, Title = "", Confirmed = true };
                        events.Add(RecordEvent.Open(now, item));
                    }
                    else if (existing.OfficeApp == OfficeApp.None)
                    {
                        // タイトルだけで追跡していた文書のパスが分かった: 以後は文書一覧で開閉を判定する
                        existing.OfficeApp = app;
                        existing.Item = item;
                        existing.Confirmed = true;
                        events.Add(RecordEvent.Open(now, item));
                    }
                }

                foreach (var kv in tracked.Where(kv => kv.Value.OfficeApp == app && !openKeys.Contains(kv.Key)).ToList())
                {
                    tracked.Remove(kv.Key);
                    events.Add(RecordEvent.Close(now, kv.Key));
                }
            }
        }

        // ---- ウィンドウ ----

        /// <summary>ウィンドウで追跡している項目のうち、ウィンドウが消えた・タイトルが変わったものを閉じる。</summary>
        private void CloseVanishedWindows(DateTime now, List<RecordEvent> events)
        {
            foreach (var kv in tracked.Where(kv => kv.Value.OfficeApp == OfficeApp.None).ToList())
            {
                var t = kv.Value;
                if (!NativeMethods.IsWindow(t.Hwnd) || NativeMethods.GetWindowTitle(t.Hwnd) != t.Title)
                {
                    tracked.Remove(kv.Key);
                    events.Add(RecordEvent.Close(now, kv.Key));
                }
            }
        }

        /// <summary>全モニターのアプリのウィンドウを「開いている」として追跡する（前面になったことがないものも含む）。</summary>
        private void OpenAllAppWindows(DateTime now, List<RecordEvent> events)
        {
            var windows = WindowEnumerator.GetAppWindows();
            var alive = new HashSet<IntPtr>(windows);
            foreach (var stale in knownWindows.Keys.Where(h => !alive.Contains(h)).ToList())
            {
                knownWindows.Remove(stale);
            }

            foreach (var hwnd in windows)
            {
                var title = NativeMethods.GetWindowTitle(hwnd);
                if (string.IsNullOrWhiteSpace(title)) continue;

                KnownWindow known;
                string key;
                ItemInfo item = null;
                if (knownWindows.TryGetValue(hwnd, out known) && known.Title == title)
                {
                    key = known.Key;
                }
                else
                {
                    var snapshot = WindowSnapshot.Capture(hwnd, now);
                    var resolved = resolver.Resolve(snapshot, false);
                    item = resolved.Item;
                    key = item.Key;
                    knownWindows[hwnd] = new KnownWindow(title, key);
                }

                Tracked existing;
                if (tracked.TryGetValue(key, out existing))
                {
                    if (!existing.Confirmed)
                    {
                        // 前面になっただけだった項目を、開いていると確認できた
                        existing.Confirmed = true;
                        events.Add(RecordEvent.Open(now, existing.Item));
                    }
                    continue;
                }

                if (item == null)
                {
                    // 調べたことのあるウィンドウだが追跡が外れていた（同じ名前の別ウィンドウが閉じた等）
                    var resolved = resolver.Resolve(WindowSnapshot.Capture(hwnd, now), false);
                    item = resolved.Item;
                    if (item.Key != key) knownWindows[hwnd] = new KnownWindow(title, item.Key);
                    key = item.Key;
                    if (tracked.ContainsKey(key)) continue;
                }

                tracked[key] = new Tracked { Item = item, Hwnd = hwnd, Title = title, OfficeApp = OfficeApp.None, Confirmed = true };
                events.Add(RecordEvent.Open(now, item));
            }
        }

        private string OfficeAppName(OfficeApp app, int pid)
        {
            string name;
            if (officeAppNames.TryGetValue(app, out name)) return name;
            name = appNames.ResolveProcess((uint)pid, AppClassifier.ProcessNameOf(app) + ".exe");
            officeAppNames[app] = name;
            return name;
        }

        /// <summary>
        /// 起動している Office アプリとそのプロセス ID。メインウィンドウのクラス名で探す
        /// （全プロセスの一覧を毎分取得するより軽い。非表示のウィンドウも見つかる）。
        /// </summary>
        private static Dictionary<OfficeApp, int> RunningOfficeProcesses()
        {
            var result = new Dictionary<OfficeApp, int>();
            foreach (var kv in OfficeMainWindowClasses)
            {
                var hwnd = NativeMethods.FindWindow(kv.Value, null);
                if (hwnd == IntPtr.Zero) continue;
                var pid = NativeMethods.GetWindowProcessId(hwnd);
                if (pid != 0) result[kv.Key] = (int)pid;
            }
            return result;
        }

        private static readonly KeyValuePair<OfficeApp, string>[] OfficeMainWindowClasses =
        {
            new KeyValuePair<OfficeApp, string>(OfficeApp.Excel, "XLMAIN"),
            new KeyValuePair<OfficeApp, string>(OfficeApp.Word, "OpusApp"),
            new KeyValuePair<OfficeApp, string>(OfficeApp.PowerPoint, "PPTFrameClass"),
        };

        private sealed class Tracked
        {
            public ItemInfo Item { get; set; }

            public IntPtr Hwnd { get; set; }

            public string Title { get; set; }

            /// <summary>Office の文書一覧で開閉を判定する場合のアプリ。None ならウィンドウで判定。</summary>
            public OfficeApp OfficeApp { get; set; }

            /// <summary>開いていることを確認済みか（確認済みの通知を Tracker に送ったか）。</summary>
            public bool Confirmed { get; set; }
        }

        private struct KnownWindow
        {
            public KnownWindow(string title, string key)
            {
                Title = title;
                Key = key;
            }

            public string Title { get; }

            public string Key { get; }
        }
    }
}
