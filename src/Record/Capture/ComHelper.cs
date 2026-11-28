using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Record.Capture
{
    /// <summary>
    /// 遅延バインディングで COM オブジェクトのプロパティを読み、使ったオブジェクトを確実に解放する。
    /// 解放し忘れると、ユーザーが Office を閉じてもプロセスが残ってしまうため。
    /// </summary>
    internal sealed class ComScope : IDisposable
    {
        private readonly List<object> objects = new List<object>();

        /// <summary>このスコープで解放する対象に加える。</summary>
        public object Track(object o)
        {
            if (o != null && Marshal.IsComObject(o)) objects.Add(o);
            return o;
        }

        public object Get(object target, string property, params object[] args)
        {
            if (target == null) return null;
            var value = target.GetType().InvokeMember(property, BindingFlags.GetProperty, null, target, args);
            return Track(value);
        }

        public string GetString(object target, string property)
        {
            return Get(target, property) as string;
        }

        public void Dispose()
        {
            for (var i = objects.Count - 1; i >= 0; i--)
            {
                try
                {
                    Marshal.ReleaseComObject(objects[i]);
                }
                catch (Exception)
                {
                    // 解放の失敗は無視
                }
            }
            objects.Clear();
        }

        /// <summary>起動中のアプリの COM オブジェクトを取得する。起動していなければ null。</summary>
        public object GetActiveObject(string progId)
        {
            try
            {
                return Track(Marshal.GetActiveObject(progId));
            }
            catch (COMException)
            {
                return null;
            }
        }
    }
}
