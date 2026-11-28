using System;
using System.IO;
using Record.Core;

namespace Record.Capture
{
    /// <summary>ウィンドウを記録対象の項目として確定させた結果。</summary>
    internal sealed class ResolvedWindow
    {
        public ItemInfo Item { get; set; }

        public WindowSnapshot Snapshot { get; set; }

        /// <summary>Office の文書で、パスを Office 連携で取得できた場合のアプリ。それ以外は None。</summary>
        public OfficeApp OfficeDocumentOf { get; set; }
    }

    /// <summary>ウィンドウの分類に応じて、アプリ名・ファイル名・パスを決める。パイプラインのスレッドで使う。</summary>
    internal sealed class WindowResolver
    {
        private readonly OfficeProbe office;
        private readonly ExplorerProbe explorer;
        private readonly AppNameResolver appNames;

        public WindowResolver(OfficeProbe office, ExplorerProbe explorer, AppNameResolver appNames)
        {
            this.office = office;
            this.explorer = explorer;
            this.appNames = appNames;
        }

        /// <param name="w">ウィンドウの情報。</param>
        /// <param name="foreground">
        /// 前面のウィンドウか。前面でない Office のウィンドウは、Office 連携のアクティブ文書と一致しないため
        /// タイトルから名前を取る（パスは Office の文書一覧の確認で補われる）。
        /// </param>
        public ResolvedWindow Resolve(WindowSnapshot w, bool foreground = true)
        {
            var app = appNames.Resolve(w);
            var title = w.Title ?? "";
            var name = TitleParser.Plain(title);
            var path = "";
            var officeDoc = OfficeApp.None;
            var category = AppClassifier.Classify(w.ProcessName);

            switch (category)
            {
                case AppCategory.Office:
                {
                    var officeApp = AppClassifier.OfficeAppOf(w.ProcessName);
                    var fullName = foreground ? office.GetActiveDocument(officeApp) : null;
                    if (!string.IsNullOrEmpty(fullName) && TitleMatches(fullName, title))
                    {
                        SplitFullName(fullName, out name, out path);
                        if (path.Length > 0) officeDoc = officeApp;
                    }
                    else
                    {
                        name = TitleParser.Office(title);
                    }
                    break;
                }

                case AppCategory.Explorer:
                    if (w.ClassName == "CabinetWClass")
                    {
                        name = TitleParser.Explorer(title);
                        path = explorer.GetFolderPath(w.Hwnd, title) ?? "";
                    }
                    else if (w.ClassName == "Progman" || w.ClassName == "WorkerW")
                    {
                        name = "デスクトップ";
                    }
                    else if (w.ClassName == "Shell_TrayWnd" || w.ClassName == "Shell_SecondaryTrayWnd")
                    {
                        name = "タスクバー";
                    }
                    break;

                case AppCategory.Pdf:
                    name = TitleParser.Pdf(title);
                    break;

                case AppCategory.Editor:
                    TitleParser.Editor(w.ProcessName, title, out name, out path);
                    break;

                case AppCategory.Browser:
                    name = TitleParser.Browser(title);
                    break;
            }

            return new ResolvedWindow
            {
                Item = category == AppCategory.Office ? ItemInfo.CreateOffice(app, name, path) : ItemInfo.Create(app, name, path),
                Snapshot = w,
                OfficeDocumentOf = officeDoc,
            };
        }

        /// <summary>Office の FullName を名前とパスに分ける。</summary>
        public static void SplitFullName(string fullName, out string name, out string path)
        {
            if (fullName.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                path = fullName;
                var slash = fullName.TrimEnd('/').LastIndexOf('/');
                var last = slash >= 0 ? fullName.Substring(slash + 1) : fullName;
                try
                {
                    name = Uri.UnescapeDataString(last);
                }
                catch (UriFormatException)
                {
                    name = last;
                }
                return;
            }
            if (fullName.IndexOf('\\') >= 0)
            {
                path = fullName;
                try
                {
                    name = Path.GetFileName(fullName);
                }
                catch (ArgumentException)
                {
                    name = fullName;
                }
                return;
            }
            path = "";
            name = fullName;
        }

        /// <summary>
        /// Office 連携で得た文書が、前面ウィンドウの文書と同じか（複数インスタンスの取り違え防止）。
        /// タイトルに文書名（拡張子なしを含む）が含まれていれば同じとみなす。
        /// </summary>
        private static bool TitleMatches(string fullName, string title)
        {
            if (string.IsNullOrEmpty(title)) return true;
            string name, path;
            SplitFullName(fullName, out name, out path);
            if (title.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            var withoutExt = Path.GetFileNameWithoutExtension(name);
            return withoutExt.Length > 0 && title.IndexOf(withoutExt, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
