using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Record.Core;

namespace Record.Storage
{
    /// <summary>
    /// 内部記録（ジャーナル）。イベントを書き込んだ日付ごとのファイル（yyyy-MM-dd.log）に1行ずつ追記する。
    /// 単一スレッドから使う前提。
    /// </summary>
    internal sealed class JournalStore : IDisposable
    {
        private const string Extension = ".log";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        private readonly string directory;
        private StreamWriter writer;
        private DateTime writerDate;

        public JournalStore(string directory)
        {
            this.directory = directory;
            System.IO.Directory.CreateDirectory(directory);
        }

        public string DirectoryPath => directory;

        /// <summary>fromDate 以降のファイルのイベントを、ファイルの日付順・行順に読む。壊れた行は飛ばす。</summary>
        public IEnumerable<RecordEvent> ReadFrom(DateTime fromDate)
        {
            foreach (var file in ListFiles().Where(f => f.Date >= fromDate.Date).OrderBy(f => f.Date))
            {
                List<string> lines;
                try
                {
                    lines = ReadAllLinesShared(file.Path);
                }
                catch (IOException)
                {
                    continue;
                }
                foreach (var line in lines)
                {
                    var e = JournalCodec.Decode(line);
                    if (e != null) yield return e;
                }
            }
        }

        /// <summary>追記する。writeTime の日付のファイルに書く（再生順＝適用順を保つため）。</summary>
        public void Append(RecordEvent e, DateTime writeTime)
        {
            EnsureWriter(writeTime.Date);
            writer.Write(JournalCodec.Encode(e));
            writer.Write('\n');
            writer.Flush();
        }

        /// <summary>OS のキャッシュも含めてディスクへ書き出す（電源断対策）。</summary>
        public void FlushToDisk()
        {
            if (writer == null) return;
            writer.Flush();
            var fs = writer.BaseStream as FileStream;
            fs?.Flush(true);
        }

        /// <summary>cutoffDate より前の日付のファイルを削除する。</summary>
        public void DeleteOlderThan(DateTime cutoffDate)
        {
            foreach (var file in ListFiles().Where(f => f.Date < cutoffDate.Date))
            {
                try
                {
                    File.Delete(file.Path);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // 次回起動時に再試行
                }
            }
        }

        public void Dispose()
        {
            CloseWriter();
        }

        private void EnsureWriter(DateTime date)
        {
            if (writer != null && writerDate == date) return;
            CloseWriter();
            var path = Path.Combine(directory, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + Extension);
            var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            writer = new StreamWriter(fs, Utf8);
            writerDate = date;
        }

        private void CloseWriter()
        {
            if (writer == null) return;
            try
            {
                FlushToDisk();
            }
            catch (IOException)
            {
                // 閉じるときの失敗は無視（追記済みの内容は OS に渡っている）
            }
            writer.Dispose();
            writer = null;
        }

        private IEnumerable<JournalFile> ListFiles()
        {
            if (!System.IO.Directory.Exists(directory)) yield break;
            foreach (var path in System.IO.Directory.GetFiles(directory, "*" + Extension))
            {
                DateTime date;
                var name = Path.GetFileNameWithoutExtension(path);
                if (DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                {
                    yield return new JournalFile(path, date);
                }
            }
        }

        private static List<string> ReadAllLinesShared(string path)
        {
            var lines = new List<string>();
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(fs, Utf8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    lines.Add(line);
                }
            }
            return lines;
        }

        private struct JournalFile
        {
            public JournalFile(string path, DateTime date)
            {
                Path = path;
                Date = date;
            }

            public string Path { get; }

            public DateTime Date { get; }
        }
    }
}
