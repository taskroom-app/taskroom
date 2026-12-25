namespace TaskRoom.Core;

/// <summary>屏幕上的一块地方，单位是像素。</summary>
public readonly record struct Place(int Left, int Top, int Right, int Bottom);

public enum PlaceState { Normal, Minimized, Maximized }

/// <summary>一个窗口在哪里、多大。</summary>
/// <param name="Now">现在占的地方。</param>
/// <param name="Restored">从最大化或最小化还原后的地方。</param>
public sealed record WindowPlace(WindowKey Key, PlaceState State, Place Now, Place Restored);

/// <summary><see cref="PlaceKeeper"/> 对系统的要求。</summary>
public interface IPlaceHost
{
    /// <summary>有几个显示器、各自的位置大小和缩放。一样的写法 = 一样的摆法。</summary>
    string Arrangement();
    /// <summary>所有桌面上普通窗口的位置。</summary>
    IReadOnlyList<WindowPlace> Read();
    /// <summary>把窗口放过去，不激活它，也不改变它是不是最小化。返回有没有动它。</summary>
    bool Put(WindowPlace place, WindowPlace now);
}

/// <summary>
/// 记住每种显示器摆法下窗口的位置。显示器拔掉时 Windows 会把上面的窗口挤到剩下的屏幕，插回来后不一定放得回去；
/// 摆法变回以前有过的样子、稳定下来以后，由这里放回去。只在内存里，TaskRoom 退出就忘掉。
/// 不自己计时，由外面定期调用 <see cref="Look"/>。不是线程安全的，要排队调用。
/// </summary>
public sealed class PlaceKeeper(IPlaceHost host, Func<DateTimeOffset>? now = null)
{
    /// <summary>插上显示器后，Windows 会来回变几次，这么久不再变才动手。</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);
    /// <summary>放好以后隔一会儿再查一次：有的程序跨到缩放不同的屏幕时会自己改大小，Windows 也可能晚一步又挪了。</summary>
    public static readonly TimeSpan Again = TimeSpan.FromSeconds(2);
    private const int Keep = 8;

    private readonly Func<DateTimeOffset> _now = now ?? (() => DateTimeOffset.Now);
    /// <summary>摆法 → 窗口位置，最近用过的在最后。</summary>
    private readonly List<(string Arrangement, IReadOnlyList<WindowPlace> Windows)> _known = new();
    private string? _settled;
    private string _seen = "";
    private DateTimeOffset _since;
    private bool _disturbed;
    private DateTimeOffset? _again;

    /// <summary>显示器正在变，或者刚放回去还要再查一次：过一会儿要再调用 <see cref="Look"/>，不能等到下次例行的。</summary>
    public bool Busy => _disturbed || _again is not null;

    /// <summary>系统说显示器变了。哪怕看起来和原来一样（关了一下又开），窗口也可能被挪过。</summary>
    public void Changed()
    {
        _disturbed = true;
        _again = null;
        _since = _now();
    }

    /// <summary>用户自己拖了窗口：刚放回去还想再查一次的，不查了，不和用户抢。</summary>
    public void UserMoved() => _again = null;

    /// <summary>看一眼：没有变化就记下窗口位置；刚变完就放回去。返回放回了几个窗口。</summary>
    public int Look()
    {
        var t = _now();
        string arrangement = host.Arrangement();
        if (arrangement.Length == 0) // 一个显示器都没有（合上盖子、断开远程）
        {
            Changed();
            return 0;
        }
        _settled ??= _seen = arrangement;
        if (arrangement != _seen)
        {
            _seen = arrangement;
            Changed();
            return 0;
        }
        if (_disturbed)
        {
            if (t - _since < Settle) return 0;
            _disturbed = false;
            _settled = arrangement;
            _again = t + Again;
            return PutBack(arrangement);
        }
        if (_again is { } due)
        {
            if (t >= due)
            {
                _again = null;
                PutBack(arrangement);
            }
            return 0; // 还没放稳，不能把现在的位置当成用户摆的
        }

        var windows = host.Read();
        // 记的时候显示器正好变了：窗口可能已经被挤过去，这一次不算。
        if (host.Arrangement() != arrangement)
        {
            Changed();
            return 0;
        }
        _known.RemoveAll(k => k.Arrangement == arrangement);
        _known.Add((arrangement, windows));
        if (_known.Count > Keep) _known.RemoveAt(0);
        return 0;
    }

    private int PutBack(string arrangement)
    {
        if (_known.FirstOrDefault(k => k.Arrangement == arrangement).Windows is not { } saved) return 0; // 第一次见到这种摆法
        var current = host.Read().GroupBy(w => w.Key).ToDictionary(g => g.Key, g => g.First());
        int moved = 0;
        foreach (var w in saved)
        {
            if (!current.TryGetValue(w.Key, out var c) || c == w) continue; // 已经关掉，或者还在原位
            // 是不是最小化由用户决定；最小化着的，只改还原后去哪里。
            if (c.State != PlaceState.Minimized && w.State == PlaceState.Minimized) continue;
            // 也不会把窗口变成最大化，只要还原后的地方对就行。
            if (c.State != w.State && w.State != PlaceState.Normal && c.Restored == w.Restored) continue;
            if (c.State == PlaceState.Minimized && c.Restored == w.Restored) continue;
            if (c.State == PlaceState.Normal && w.State == PlaceState.Normal && c.Now == w.Now) continue;
            if (host.Put(w, c)) moved++;
        }
        return moved;
    }
}
