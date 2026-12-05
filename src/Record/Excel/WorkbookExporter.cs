using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Record.Excel
{
    /// <summary>
    /// 月ごとの記録 Excel をデスクトップへ書き込む。
    /// 一時ファイルに書いてから置き換え、読み取り専用属性は書き込みの間だけ外す。
    /// </summary>
    internal sealed class WorkbookExporter
    {
        private readonly string directory;
        private readonly string userName;

        public WorkbookExporter(string directory, string userName)
        {
            this.directory = directory;
            this.userName = userName;
        }

        /// <summary>直近の失敗の原因（成功時は null）。</summary>
        public Exception LastError { get; private set; }

        public string GetPath(int year, int month)
        {
            var name = string.Format(CultureInfo.InvariantCulture, "操作記録_{0}_{1:0000}-{2:00}.xlsx", SanitizeFileName(userName), year, month);
            return Path.Combine(directory, name);
        }

        public static string SanitizeFileName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "user";
            var invalid = Path.GetInvalidFileNameChars();
            var chars = s.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray();
            return new string(chars);
        }

        /// <summary>書き込む。ファイルがロックされているなどで書けなければ false（元のファイルは壊さない）。</summary>
        public bool Write(string path, IList<XlsxSheet> sheets)
        {
            LastError = null;
            byte[] bytes;
            try
            {
                bytes = XlsxWriter.ToBytes(sheets);
            }
            catch (Exception ex)
            {
                LastError = ex;
                return false;
            }
            return WriteBytes(path, bytes);
        }

        public bool WriteBytes(string path, byte[] bytes)
        {
            LastError = null;
            var dir = Path.GetDirectoryName(path);
            var tmp = Path.Combine(dir, "~" + Path.GetFileNameWithoutExtension(path) + ".tmp");
            var restoreReadOnly = false;
            try
            {
                if (!Directory.Exists(dir))
                {
                    LastError = new DirectoryNotFoundException(dir);
                    return false;
                }

                DeleteQuietly(tmp);
                File.WriteAllBytes(tmp, bytes);
                File.SetAttributes(tmp, FileAttributes.Hidden | FileAttributes.NotContentIndexed);

                if (File.Exists(path))
                {
                    var attrs = File.GetAttributes(path);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                        restoreReadOnly = true;
                    }

                    if (!TryReplace(tmp, path) && !TryOverwriteInPlace(path, bytes))
                    {
                        return false;
                    }
                }
                else
                {
                    File.Move(tmp, path);
                }

                MakeReadOnlyVisible(path);
                restoreReadOnly = false;
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex;
                return false;
            }
            finally
            {
                DeleteQuietly(tmp);
                if (restoreReadOnly)
                {
                    try
                    {
                        if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                    }
                    catch (Exception)
                    {
                        // 次回の書き込みで付け直す
                    }
                }
            }
        }

        private bool TryReplace(string tmp, string path)
        {
            try
            {
                File.Replace(tmp, path, null, true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                LastError = ex;
                return false;
            }
        }

        private bool TryOverwriteInPlace(string path, byte[] bytes)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    fs.SetLength(0);
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(true);
                }
                LastError = null;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                LastError = ex;
                return false;
            }
        }

        /// <summary>
        /// 読み取り専用・表示状態にする。あわせて Windows Search の「内容のインデックス」の対象から外す
        /// （書き込みのたびに検索の索引づけが Excel の中身を読み直して CPU を使うため。ファイル名での検索はできる）。
        /// </summary>
        private static void MakeReadOnlyVisible(string path)
        {
            var attrs = File.GetAttributes(path);
            attrs &= ~(FileAttributes.Hidden | FileAttributes.Temporary);
            attrs |= FileAttributes.ReadOnly | FileAttributes.NotContentIndexed;
            File.SetAttributes(path, attrs);
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // 次回に再試行
            }
        }
    }
}
