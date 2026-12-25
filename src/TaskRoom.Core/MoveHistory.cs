namespace TaskRoom.Core;

public enum UndoState
{
    /// <summary>挪回去了。</summary>
    Done,
    /// <summary>没有记着的（刚启动，或者都撤销完了）。</summary>
    Nothing,
    /// <summary>那次挪的窗口已经关掉，或者后来又被挪到了别处。</summary>
    WindowsGone,
    /// <summary>窗口原来所在的项目已经删掉。</summary>
    ProjectGone,
    /// <summary>系统不让挪。</summary>
    Refused,
}

/// <param name="Windows">挪回去的窗口。</param>
/// <param name="ProjectName">挪回了哪个项目。</param>
/// <param name="Here">挪回的项目就是现在的项目，窗口已经在眼前。</param>
public sealed record UndoResult(UndoState State, IReadOnlyList<WindowKey> Windows, string ProjectName = "", bool Here = false);

/// <summary>
/// 挪窗口都经过这里，记住窗口原来在哪个项目，用来撤销。只记最近几次，只在内存里，TaskRoom 退出就忘掉。线程安全。
/// </summary>
public sealed class MoveHistory(IProjectSpace ws)
{
    private const int Keep = 10;

    /// <param name="Followed">挪的时候人也跟过去了，撤销时人也回来。</param>
    private sealed record Step(IReadOnlyList<(WindowKey Key, string From)> Windows, string To, bool Followed);

    private readonly List<Step> _steps = new();
    private readonly Lock _gate = new();

    /// <summary>和 <see cref="IProjectSpace.MoveWindows"/> 一样，另外记下来。</summary>
    public MoveResult Move(IReadOnlyCollection<WindowKey> keys, string projectId, bool follow = false)
    {
        lock (_gate)
        {
            var step = Look(keys, projectId, follow);
            var r = ws.MoveWindows(keys, projectId);
            if (r.Moved > 0) Remember(step);
            return r;
        }
    }

    /// <summary>和 <see cref="IProjectSpace.MoveWindow"/> 一样（挪不了时抛出异常说明原因），另外记下来。</summary>
    public bool MoveOne(WindowKey key, string projectId)
    {
        lock (_gate)
        {
            var step = Look([key], projectId, follow: false);
            bool away = ws.MoveWindow(key, projectId);
            Remember(step);
            return away;
        }
    }

    /// <summary>把上一次挪的窗口挪回原来的项目；再调用一次就再往前撤销一次。窗口后来又被挪过、或已经关掉的，不动。</summary>
    public UndoResult Undo()
    {
        lock (_gate)
        {
            if (_steps.Count == 0) return new UndoResult(UndoState.Nothing, []);
            var step = _steps[^1];
            var order = ws.Order();
            var there = step.Windows.Where(w => ws.ProjectOf(w.Key) == step.To).ToList();
            var back = there.Where(w => order.Projects.Any(p => p.Id == w.From)).ToList();
            var moved = new List<WindowKey>();
            foreach (var g in back.GroupBy(w => w.From, w => w.Key))
            {
                var r = ws.MoveWindows(g.ToList(), g.Key);
                // 桌面方式下 FailedToHide 是没挪成的；藏窗口方式下它们已经归过去了，只是还没藏起来。
                if (r.Moved > 0) moved.AddRange(ws.UsesDesktops ? g.Except(r.FailedToHide) : g);
            }
            _steps.RemoveAt(_steps.Count - 1); // 上面抛出异常时还记着，可以再试

            if (there.Count == 0) return new UndoResult(UndoState.WindowsGone, []);
            if (back.Count == 0) return new UndoResult(UndoState.ProjectGone, []);
            if (moved.Count == 0) return new UndoResult(UndoState.Refused, []);

            string from = back.First(w => moved.Contains(w.Key)).From;
            bool here = from == order.Current.Id;
            if (step.Followed && order.Current.Id == step.To)
            {
                ws.SwitchTo(from);
                here = true;
            }
            else if (here && !ws.UsesDesktops)
            {
                ws.SwitchTo(from); // 藏窗口方式：归回来的窗口还藏着，重新整理一次才会显示
            }
            return new UndoResult(UndoState.Done, moved, order.Projects.First(p => p.Id == from).Name, here);
        }
    }

    private Step Look(IReadOnlyCollection<WindowKey> keys, string projectId, bool follow)
    {
        var from = new List<(WindowKey, string)>();
        foreach (var k in keys.Distinct())
            if (ws.ProjectOf(k) is { } p && p != projectId) from.Add((k, p));
        return new Step(from, projectId, follow);
    }

    private void Remember(Step step)
    {
        if (step.Windows.Count == 0) return;
        _steps.Add(step);
        if (_steps.Count > Keep) _steps.RemoveAt(0);
    }
}
