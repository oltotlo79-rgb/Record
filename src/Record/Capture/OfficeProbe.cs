using System;
using System.Collections.Generic;

namespace Record.Capture
{
    /// <summary>Excel / Word / PowerPoint から、アクティブな文書と開いている文書の FullName を取得する。</summary>
    internal sealed class OfficeProbe
    {
        public const int TimeoutMs = 1000;

        private readonly ComExecutor executor;

        public OfficeProbe(ComExecutor executor)
        {
            this.executor = executor;
        }

        /// <summary>アクティブな文書の FullName（パスまたは URL。未保存なら名前のみ）。取得できなければ null。</summary>
        public string GetActiveDocument(OfficeApp app)
        {
            if (app == OfficeApp.None) return null;
            return executor.Run(() => ReadActive(app), TimeoutMs, (string)null);
        }

        /// <summary>開いている文書の FullName の一覧。取得できなければ null（空の一覧とは区別する）。</summary>
        public List<string> GetOpenDocuments(OfficeApp app)
        {
            if (app == OfficeApp.None) return null;
            return executor.Run(() => ReadAll(app), TimeoutMs, (List<string>)null);
        }

        private static string ProgId(OfficeApp app)
        {
            switch (app)
            {
                case OfficeApp.Excel: return "Excel.Application";
                case OfficeApp.Word: return "Word.Application";
                case OfficeApp.PowerPoint: return "PowerPoint.Application";
                default: throw new ArgumentOutOfRangeException(nameof(app));
            }
        }

        private static string ActiveProperty(OfficeApp app)
        {
            switch (app)
            {
                case OfficeApp.Excel: return "ActiveWorkbook";
                case OfficeApp.Word: return "ActiveDocument";
                default: return "ActivePresentation";
            }
        }

        private static string CollectionProperty(OfficeApp app)
        {
            switch (app)
            {
                case OfficeApp.Excel: return "Workbooks";
                case OfficeApp.Word: return "Documents";
                default: return "Presentations";
            }
        }

        private static string ReadActive(OfficeApp app)
        {
            using (var com = new ComScope())
            {
                var application = com.GetActiveObject(ProgId(app));
                if (application == null) return null;
                var doc = com.Get(application, ActiveProperty(app));
                return doc == null ? null : com.GetString(doc, "FullName");
            }
        }

        private static List<string> ReadAll(OfficeApp app)
        {
            using (var com = new ComScope())
            {
                var application = com.GetActiveObject(ProgId(app));
                if (application == null) return null;
                var collection = com.Get(application, CollectionProperty(app));
                if (collection == null) return null;
                var count = Convert.ToInt32(com.Get(collection, "Count"));
                var result = new List<string>(count);
                for (var i = 1; i <= count; i++)
                {
                    var doc = com.Get(collection, "Item", i);
                    var name = com.GetString(doc, "FullName");
                    if (!string.IsNullOrEmpty(name)) result.Add(name);
                }
                return result;
            }
        }
    }
}
