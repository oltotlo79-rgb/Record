using System;

namespace Record.Win32
{
    /// <summary>
    /// 蓋の開閉通知から、記録すべき変化だけを取り出す。
    /// Windows は通知の登録直後に現在の状態を1回送ってくることがあるが、送ってこない機種もある。
    /// 登録から一定時間内に届いた最初の通知だけを「現在の状態の報告」とみなし、
    /// それ以外は状態が実際に変わったときだけ記録する。
    /// </summary>
    internal sealed class LidStateFilter
    {
        public static readonly TimeSpan InitialReportWindow = TimeSpan.FromSeconds(3);

        private DateTime registeredAt;
        private bool? lastOpen;

        /// <summary>通知の登録時に呼ぶ（状態を忘れる）。</summary>
        public void Reset(DateTime now)
        {
            registeredAt = now;
            lastOpen = null;
        }

        /// <summary>通知を受けたときに呼ぶ。記録すべき変化なら true（open の値を記録する）。</summary>
        public bool ShouldReport(bool open, DateTime now)
        {
            if (lastOpen == null)
            {
                lastOpen = open;
                // 登録直後に届いた最初の通知は現在の状態の報告なので記録しない
                return now - registeredAt > InitialReportWindow;
            }
            if (lastOpen.Value == open)
            {
                return false; // 同じ状態の重複通知（復帰時の再送など）
            }
            lastOpen = open;
            return true;
        }
    }
}
