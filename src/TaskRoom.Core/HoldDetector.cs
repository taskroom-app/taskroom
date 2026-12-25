namespace TaskRoom.Core;

public enum HoldEvent
{
    None,
    /// <summary>刚好按够了时间。</summary>
    Held,
    /// <summary>按够以后还没松手，又按了别的键：其实是在按更长的组合键（例如 Ctrl+Alt+Shift+Z），刚才那次不算。</summary>
    TakenBack,
}

/// <summary>
/// 判断「长按一组键」：这组键按住够久、期间没碰别的键，才算一次。
/// 按过别的键（例如 Ctrl+Shift+T）或已经算过一次，都要先松手才能重新开始。
/// </summary>
public sealed class HoldDetector(TimeSpan hold)
{
    /// <summary>两次查看隔得太久，中间可能松过手，重新计时。</summary>
    private static readonly TimeSpan MaxGap = TimeSpan.FromMilliseconds(400);

    private TimeSpan? _since;
    private TimeSpan _last;
    private bool _spent;
    private bool _held;

    /// <summary>定时调用。每次按住最多返回一次 Held，之后最多一次 TakenBack。</summary>
    public HoldEvent Update(TimeSpan now, bool down, bool otherKey)
    {
        bool gap = now - _last > MaxGap;
        _last = now;
        if (!down)
        {
            _since = null;
            _spent = _held = false;
            return HoldEvent.None;
        }
        if (_spent)
        {
            if (!_held || !otherKey) return HoldEvent.None;
            _held = false;
            return HoldEvent.TakenBack;
        }
        if (otherKey)
        {
            _spent = true;
            return HoldEvent.None;
        }
        if (_since is null || gap) _since = now;
        if (now - _since < hold) return HoldEvent.None;
        _spent = _held = true;
        return HoldEvent.Held;
    }
}
