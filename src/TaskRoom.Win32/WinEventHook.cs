using System.Runtime.InteropServices;

namespace TaskRoom.Win32;

/// <summary>
/// 监听系统的窗口事件：前台窗口换了、有新的顶层窗口显示出来、用户拖完了窗口。只是旁听，不注入别的程序。
/// 要在有消息循环的线程上创建，回调也在那个线程上。
/// </summary>
public sealed class WinEventHook : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_MOVESIZEEND = 0x000B, EVENT_OBJECT_SHOW = 0x8002;
    private const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private const int OBJID_WINDOW = 0;
    private const uint GA_ROOT = 2;

    private readonly WinEventProc _proc; // 留住引用，防止被回收后系统回调到已释放的委托
    private readonly List<IntPtr> _hooks = new();

    public event Action<IntPtr>? ForegroundChanged;
    /// <summary>顶层窗口从隐藏变成显示（新开的窗口，或从托盘里重新打开的窗口）。</summary>
    public event Action<IntPtr>? WindowShown;
    /// <summary>用户拖动或改完了一个窗口的大小。</summary>
    public event Action<IntPtr>? WindowPlaced;

    public WinEventHook()
    {
        _proc = OnEvent;
        foreach (uint ev in new[] { EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MOVESIZEEND, EVENT_OBJECT_SHOW })
        {
            var h = SetWinEventHook(ev, ev, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            if (h != IntPtr.Zero) _hooks.Add(h);
        }
    }

    private void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == IntPtr.Zero) return;
        if (ev == EVENT_SYSTEM_FOREGROUND) ForegroundChanged?.Invoke(hwnd);
        else if (ev == EVENT_SYSTEM_MOVESIZEEND) WindowPlaced?.Invoke(hwnd);
        else if (idObject == OBJID_WINDOW && idChild == 0 && GetAncestor(hwnd, GA_ROOT) == hwnd) WindowShown?.Invoke(hwnd);
    }

    public void Dispose()
    {
        foreach (var h in _hooks) UnhookWinEvent(h);
        _hooks.Clear();
    }

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
}
