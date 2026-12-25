namespace TaskRoom.Win32;

public sealed record WindowOpResult(IntPtr Handle, uint Pid, string Exe, bool Success, string Message, IntPtr Owner = default)
{
    public string HandleText => WindowApi.FormatHandle(Handle);
}

/// <summary>
/// 隐藏/显示窗口，并维护隐藏记录。必须守住的规则：
/// 1. 先记录，再隐藏：记录写盘失败就不隐藏。
/// 2. 只显示自己藏过的窗口：显示只从记录里取。
/// 3. 显示前核对进程 ID 和进程启动时间，句柄被复用的记录直接丢弃。
/// 4. 只调用显示/隐藏，绝不关闭或结束任何程序。
/// </summary>
public sealed class WindowHider(HiddenWindowStore store, OperationLog log, TimeSpan timeout)
{
    public TimeSpan Timeout { get; } = timeout;

    /// <summary>
    /// 只用于测试：把隐藏的每一步放慢，好在「记录已写、窗口还没藏」「藏了一半」这些时刻结束程序，
    /// 验证看护进程和启动恢复。正常使用时没有这个环境变量，值为 0。
    /// </summary>
    private static readonly int TestStepDelayMs =
        int.TryParse(Environment.GetEnvironmentVariable("TASKROOM_TEST_STEP_DELAY_MS"), out int d) ? Math.Clamp(d, 0, 5000) : 0;

    private static void TestPause()
    {
        if (TestStepDelayMs > 0) Thread.Sleep(TestStepDelayMs);
    }

    public IReadOnlyList<WindowOpResult> Hide(IEnumerable<IntPtr> requested)
    {
        var results = new List<WindowOpResult>();
        var plan = new List<(WindowSnapshot Snap, IntPtr Owner)>();
        var seen = new HashSet<IntPtr>();

        foreach (var h in requested)
        {
            if (!seen.Add(h)) continue;
            var s = WindowApi.Snapshot(h);
            if (!WindowApi.Exists(h)) { results.Add(Fail(s, "窗口不存在")); continue; }
            if (!s.Visible) { results.Add(Fail(s, "窗口本来就不可见，不处理")); continue; }
            if (s.Process.Pid == ProcessInfo.CurrentPid) { results.Add(Fail(s, "不处理 TaskRoom 自己的窗口")); continue; }
            if (!s.Process.IsKnown) { results.Add(Fail(s, "读不到进程启动时间，之后无法确认身份，不隐藏")); continue; }
            plan.Add((s, IntPtr.Zero));

            // 弹窗和对话框跟随所属窗口：SW_HIDE 不会连带隐藏它们，要一起处理。
            foreach (var o in WindowApi.GetVisibleOwnedWindows(h))
            {
                if (!seen.Add(o)) continue;
                var os = WindowApi.Snapshot(o);
                if (!os.Process.IsKnown) { results.Add(Fail(os, "所属弹窗无法确认身份，保持可见", h)); continue; }
                plan.Add((os, h));
            }
        }
        if (plan.Count == 0) return results;

        using var storeLock = store.Lock();

        // 1. 先记录。读不了或写不了，直接抛出，一个窗口都不隐藏。
        var file = store.Load();
        var now = DateTimeOffset.UtcNow;
        foreach (var (s, owner) in plan)
        {
            file.Windows.RemoveAll(r => r.Hwnd == (long)s.Handle);
            file.Windows.Add(new HiddenWindowRecord
            {
                Hwnd = (long)s.Handle,
                Pid = s.Process.Pid,
                ProcessStartTime = s.Process.StartTime,
                Exe = s.ExeName,
                OwnerHwnd = (long)owner,
                State = HiddenState.Hiding,
                HiddenAtUtc = now,
                WasMinimized = s.Minimized,
                WasMaximized = s.Maximized,
                Rect = s.Rect,
            });
        }
        store.Save(file);
        TestPause();

        // 2. 再隐藏。弹窗先藏，所属窗口后藏。
        foreach (var (s, _) in plan.OrderByDescending(p => p.Owner != IntPtr.Zero))
        {
            WindowApi.RequestHide(s.Handle);
            TestPause();
        }

        var outcome = WindowApi.WaitForVisibility(plan.Select(p => p.Snap.Handle), visible: false, Timeout);

        // 3. 没藏成功的窗口要保持可见：撤回隐藏请求。
        var failed = plan.Where(p => outcome[p.Snap.Handle] == WaitOutcome.TimedOut).Select(p => p.Snap.Handle).ToList();
        foreach (var h in failed) WindowApi.RequestShow(h);
        var revert = failed.Count > 0
            ? WindowApi.WaitForVisibility(failed, visible: true, Timeout)
            : new Dictionary<IntPtr, WaitOutcome>();

        // 4. 更新记录。
        foreach (var (s, owner) in plan)
        {
            var rec = file.Windows.First(r => r.Hwnd == (long)s.Handle);
            switch (outcome[s.Handle])
            {
                case WaitOutcome.Reached:
                    rec.State = HiddenState.Hidden;
                    results.Add(Ok(s, "已隐藏", owner));
                    break;
                case WaitOutcome.Gone:
                    file.Windows.Remove(rec);
                    results.Add(Fail(s, "隐藏过程中窗口被关闭", owner));
                    break;
                default:
                    if (revert.TryGetValue(s.Handle, out var back) && back is WaitOutcome.Reached or WaitOutcome.Gone)
                    {
                        file.Windows.Remove(rec);
                        results.Add(Fail(s, $"{Timeout.TotalMilliseconds:0} ms 内没有藏起来，已保持可见", owner));
                    }
                    else
                    {
                        // 程序没有响应，隐藏请求可能稍后才生效。保留记录，「显示全部」时还能找回来。
                        results.Add(Fail(s, "程序没有响应；保留记录，之后可用 show-all 找回", owner));
                    }
                    break;
            }
        }

        foreach (var r in results) log.Write("hide", r.Handle, r.Pid, r.Exe, (r.Success ? "ok: " : "fail: ") + r.Message);

        try
        {
            store.Save(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // 记录里这些窗口仍是 Hiding 状态，同样会被 show-all 找回，所以这里不需要撤回隐藏。
            log.Write($"hide: 更新记录失败 {e.GetType().Name}");
        }
        return results;
    }

    /// <summary>显示记录中所有被藏的窗口（急救）。</summary>
    public IReadOnlyList<WindowOpResult> ShowAll() => Show(_ => true);

    /// <summary>显示指定窗口；跟随它们一起藏的弹窗也一起显示。</summary>
    public IReadOnlyList<WindowOpResult> Show(IReadOnlyCollection<IntPtr> handles)
    {
        var set = handles.Select(h => (long)h).ToHashSet();
        return Show(r => set.Contains(r.Hwnd) || set.Contains(r.OwnerHwnd));
    }

    public IReadOnlyList<WindowOpResult> Show(Func<HiddenWindowRecord, bool> filter)
    {
        var results = new List<WindowOpResult>();
        using var storeLock = store.Lock();
        var file = store.Load();

        var toShow = new List<HiddenWindowRecord>();
        foreach (var r in file.Windows.Where(filter).ToList())
        {
            if (!WindowApi.Exists(r.Handle))
            {
                file.Windows.Remove(r);
                results.Add(new(r.Handle, r.Pid, r.Exe, true, "窗口已不存在，删除记录", (IntPtr)r.OwnerHwnd));
                continue;
            }
            var now = WindowApi.GetIdentity(r.Handle);
            if (now != r.Identity)
            {
                // 句柄已被别的窗口复用：那不是我们藏的窗口，绝不能去显示它（规则 2、3）。
                file.Windows.Remove(r);
                results.Add(new(r.Handle, r.Pid, r.Exe, true, $"句柄已被其他进程复用（现 pid={now.Pid}），跳过并删除记录", (IntPtr)r.OwnerHwnd));
                continue;
            }
            if (WindowApi.IsVisible(r.Handle))
            {
                file.Windows.Remove(r);
                results.Add(new(r.Handle, r.Pid, r.Exe, true, "已经是可见的，删除记录", (IntPtr)r.OwnerHwnd));
                continue;
            }
            toShow.Add(r);
        }

        // 所属窗口先显示，弹窗后显示，这样弹窗在上面。
        foreach (var r in toShow.OrderBy(r => r.OwnerHwnd != 0))
            WindowApi.RequestShow(r.Handle);

        var outcome = WindowApi.WaitForVisibility(toShow.Select(r => r.Handle), visible: true, Timeout);

        foreach (var r in toShow)
        {
            switch (outcome[r.Handle])
            {
                case WaitOutcome.Reached:
                    bool moved = WindowApi.EnsureOnScreen(r.Handle, r.Rect);
                    file.Windows.Remove(r);
                    results.Add(new(r.Handle, r.Pid, r.Exe, true, moved ? "已显示（原位置在屏幕外，已移回主屏）" : "已显示", (IntPtr)r.OwnerHwnd));
                    break;
                case WaitOutcome.Gone:
                    file.Windows.Remove(r);
                    results.Add(new(r.Handle, r.Pid, r.Exe, true, "显示过程中窗口被关闭，删除记录", (IntPtr)r.OwnerHwnd));
                    break;
                default:
                    results.Add(new(r.Handle, r.Pid, r.Exe, false, $"{Timeout.TotalMilliseconds:0} ms 内没有显示出来，保留记录，可以再试", (IntPtr)r.OwnerHwnd));
                    break;
            }
        }

        foreach (var r in results) log.Write("show", r.Handle, r.Pid, r.Exe, (r.Success ? "ok: " : "fail: ") + r.Message);
        store.Save(file);
        return results;
    }

    private static WindowOpResult Ok(WindowSnapshot s, string msg, IntPtr owner = default) =>
        new(s.Handle, s.Process.Pid, s.ExeName, true, msg, owner);

    private static WindowOpResult Fail(WindowSnapshot s, string msg, IntPtr owner = default) =>
        new(s.Handle, s.Process.Pid, s.ExeName, false, msg, owner);
}
