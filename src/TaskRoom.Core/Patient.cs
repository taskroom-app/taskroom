namespace TaskRoom.Core;

public static class Patient
{
    /// <summary>
    /// 反复尝试，直到成功或等够了 <paramref name="patience"/>。等够以后把最后一次的异常抛出去。
    /// 只有 <paramref name="notReady"/> 认可的异常才等，其他异常马上抛出。
    /// </summary>
    /// <param name="waiting">第一次失败、准备开始等的时候调用一次。</param>
    public static T Get<T>(Func<T> attempt, Func<Exception, bool> notReady, TimeSpan patience, TimeSpan pause, Action<Exception>? waiting = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (bool first = true; ; first = false)
        {
            try
            {
                return attempt();
            }
            catch (Exception e) when (clock.Elapsed < patience && notReady(e))
            {
                if (first) waiting?.Invoke(e);
            }
            Thread.Sleep(pause);
        }
    }
}
