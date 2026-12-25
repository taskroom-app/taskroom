namespace TaskRoom.Core;

/// <summary>
/// 一个窗口的身份：句柄 + 进程 ID + 进程启动时间。句柄和进程 ID 都会被系统重复使用，
/// 三者一起才能确认「还是原来那个窗口」。
/// </summary>
public readonly record struct WindowKey(long Hwnd, uint Pid, long ProcessStartTime)
{
    public override string ToString() => $"0x{Hwnd:X}";
}

/// <summary>当前可见、归 TaskRoom 管的一个窗口。</summary>
public sealed record ManagedWindow(WindowKey Key, string Exe, string Title, bool Minimized);

/// <summary>
/// Core 对窗口系统的全部要求。真实实现在 App 里（基于 TaskRoom.Win32），测试里用假的实现。
/// 实现方必须保证：
/// - <see cref="Hide"/> 先写隐藏记录再隐藏，弹窗跟随所属窗口。
/// - <see cref="Show"/> 和 <see cref="ShowAllHidden"/> 只显示自己藏过的窗口。
/// - 从不关闭任何窗口。
/// </summary>
public interface IWindowHost
{
    /// <summary>当前可见、可管理的窗口，按 Z 顺序从上到下。</summary>
    IReadOnlyList<ManagedWindow> ListVisible();

    /// <summary>窗口还在，并且身份没变。</summary>
    bool Exists(WindowKey key);

    bool IsVisible(WindowKey key);

    /// <summary>隐藏这些窗口，返回确认已隐藏的。没藏成功的保持可见。</summary>
    IReadOnlyCollection<WindowKey> Hide(IReadOnlyCollection<WindowKey> keys);

    /// <summary>显示这些窗口中自己藏过的，返回确认已可见的。</summary>
    IReadOnlyCollection<WindowKey> Show(IReadOnlyCollection<WindowKey> keys);

    /// <summary>急救：显示隐藏记录里的所有窗口，返回显示的数量。</summary>
    int ShowAllHidden();

    /// <summary>当前前台窗口；不是可管理的窗口时返回 null。</summary>
    WindowKey? Foreground();

    void Activate(WindowKey key);
}
