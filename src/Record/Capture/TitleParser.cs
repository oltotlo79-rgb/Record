using System;
using System.Text.RegularExpressions;

namespace Record.Capture
{
    /// <summary>ウィンドウタイトルからファイル名（取得できればパス）を取り出す。</summary>
    internal static class TitleParser
    {
        public const string NoTitle = "(タイトルなし)";

        private const string Separator = " - ";

        private const string Statuses = "読み取り専用|互換モード|保護ビュー|Read-Only|Compatibility Mode|Protected View|更新|上書き禁止|共有|Shared|保存済み|保存しました|自動保存済み|Saved|AutoSaved";

        // 例: 「見積.xlsx [読み取り専用]」「a.txt (更新)」
        private static readonly Regex TrailingBracket = new Regex(@"\s*[\[［(（](" + Statuses + @")[\]］)）]\s*$", RegexOptions.IgnoreCase);

        // 例: 「見積.xlsx  -  読み取り専用」「見積 - 保存済み」「見積 • 保存しました」
        private static readonly Regex TrailingStatus = new Regex(@"\s*(-|•|・)\s*(" + Statuses + @")\s*$", RegexOptions.IgnoreCase);

        private static readonly Regex RootedPath = new Regex(@"^([A-Za-z]:\\|\\\\[^\\]+\\)");

        /// <summary>Excel / Word / PowerPoint。例: 「見積.xlsx [読み取り専用] - Excel」→「見積.xlsx」。</summary>
        public static string Office(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return NoTitle;
            var s = AllButLast(title.Trim());
            s = StripDecorations(s);
            return s.Length == 0 ? title.Trim() : s;
        }

        /// <summary>PDFビューア。例: 「資料.pdf - Adobe Acrobat Reader (64-bit)」→「資料.pdf」。</summary>
        public static string Pdf(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return NoTitle;
            var s = StripDecorations(AllButLast(title.Trim()));
            return s.Length == 0 ? title.Trim() : s;
        }

        /// <summary>ブラウザ。PDF を開いている場合はファイル名、それ以外はタイトルそのまま。</summary>
        public static string Browser(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return NoTitle;
            var t = title.Trim();
            var first = First(t);
            if (first.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return first;
            return t;
        }

        /// <summary>テキストエディタ。name はファイル名、path はタイトルにフルパスがあれば設定。</summary>
        public static void Editor(string processName, string title, out string name, out string path)
        {
            path = "";
            if (string.IsNullOrWhiteSpace(title))
            {
                name = NoTitle;
                return;
            }

            var t = title.Trim();
            string s;
            var proc = (processName ?? "").ToLowerInvariant();
            if (proc.StartsWith("code", StringComparison.Ordinal))
            {
                s = First(t);
            }
            else
            {
                s = AllButLast(t);
            }

            s = s.TrimStart('*', '●', ' ', '•');
            s = StripDecorations(s);
            if (s.Length == 0) s = t;

            if (RootedPath.IsMatch(s))
            {
                path = s;
                var fileName = SafeGetFileName(s);
                name = fileName.Length > 0 ? fileName : s;
            }
            else
            {
                name = s;
            }
        }

        /// <summary>エクスプローラー。末尾の「 - エクスプローラー」等を除いたフォルダ名。</summary>
        public static string Explorer(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return NoTitle;
            var t = title.Trim();
            foreach (var suffix in new[] { " - エクスプローラー", " - File Explorer", " - Windows Explorer" })
            {
                if (t.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && t.Length > suffix.Length)
                {
                    return t.Substring(0, t.Length - suffix.Length);
                }
            }
            return t;
        }

        /// <summary>その他のアプリ。タイトルそのまま（空なら「(タイトルなし)」）。</summary>
        public static string Plain(string title)
        {
            return string.IsNullOrWhiteSpace(title) ? NoTitle : title.Trim();
        }

        private static string StripDecorations(string s)
        {
            string prev;
            do
            {
                prev = s;
                s = TrailingBracket.Replace(s, "");
                s = TrailingStatus.Replace(s, "");
                s = s.Trim();
            }
            while (s != prev);
            return s;
        }

        private static string AllButLast(string t)
        {
            var i = t.LastIndexOf(Separator, StringComparison.Ordinal);
            return i > 0 ? t.Substring(0, i) : t;
        }

        private static string First(string t)
        {
            var i = t.IndexOf(Separator, StringComparison.Ordinal);
            return i > 0 ? t.Substring(0, i) : t;
        }

        private static string SafeGetFileName(string path)
        {
            try
            {
                return System.IO.Path.GetFileName(path) ?? "";
            }
            catch (ArgumentException)
            {
                return "";
            }
        }
    }
}
