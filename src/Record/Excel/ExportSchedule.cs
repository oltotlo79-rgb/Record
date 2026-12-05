using System;

namespace Record.Excel
{
    /// <summary>
    /// 記録中に Excel を書き直すかどうかを決める。
    /// Excel の書き込みのたびに、ウイルス対策の検査・検索の索引づけ・OneDrive の同期が動いて PC の負荷になるため、
    /// 5分ごと、かつ前回の書き込みから操作があった場合だけ書く（離席・ロック中は書かない）。
    /// 記録そのものは内部記録に1分ごとに保存しているので、書き込みを間引いても失われない。
    /// </summary>
    internal static class ExportSchedule
    {
        public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

        /// <param name="now">現在時刻。</param>
        /// <param name="lastWrite">前回 Excel を書き込めた時刻（まだなければ DateTime.MinValue）。</param>
        /// <param name="lastInput">最後にキーボード・マウスの操作があった時刻。</param>
        public static bool ShouldWrite(DateTime now, DateTime lastWrite, DateTime lastInput)
        {
            // 時計が戻された場合は待たずに書く
            if (now < lastWrite) return true;
            if (now - lastWrite < Interval) return false;
            return lastInput > lastWrite;
        }
    }
}
