using System.Runtime.InteropServices;
using static TaskRoom.Win32.Interop.NativeMethods;

namespace TaskRoom.Win32;

/// <summary>
/// 跟着别的程序的一个窗口：它移动、改大小时通知。只旁听那一个线程的事件，不注入它，也不和它绑在一起（它卡死不影响我们）。
/// 要在有消息循环的线程上用，通知也在那个线程上来。
/// </summary>
public sealed class WindowFollower : IDisposable
{
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private readonly WinEventProc _proc;
    private IntPtr _hook;

    public IntPtr Target { get; private set; }
    public event Action? Moved;

    public WindowFollower() => _proc = OnEvent;

    /// <summary>换成跟着这个窗口；0 = 不跟了。</summary>
    public void Follow(IntPtr target)
    {
        if (target == Target) return;
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        Target = target;
        if (target == IntPtr.Zero) return;
        uint thread = GetWindowThreadProcessId(target, out uint pid);
        if (thread != 0) _hook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc, pid, thread, 0);
    }

    private void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (hwnd == Target && idObject == 0 && idChild == 0) Moved?.Invoke();
    }

    /// <summary>
    /// 窗口现在占的地方（实际像素，不含看不见的边框）和它所在屏幕的范围、缩放。窗口没了、最小化或全屏（看视频、演示）时为 null。
    /// </summary>
    public static (WindowRect Window, WindowRect Screen, double Scale)? Spot(IntPtr h)
    {
        if (!IsWindowVisible(h) || IsIconic(h)) return null;
        IntPtr old = SetThreadDpiAwarenessContext(DPI_PER_MONITOR_AWARE_V2);
        try
        {
            if (DwmGetWindowAttribute(h, 9 /* 看得见的边界 */, out RECT r, Marshal.SizeOf<RECT>()) != 0 && !GetWindowRect(h, out r)) return null;
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfoW(MonitorFromWindow(h, 2 /* 最近的 */), ref info)) return null;
            var m = info.rcMonitor;
            bool covers = r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
            // 任务栏自动隐藏时，最大化的窗口也占满整个屏幕，但它还有标题栏，不算全屏。
            const long WS_CAPTION = 0x00C00000;
            if (covers && !(IsZoomed(h) && ((long)GetWindowLongPtr(h, GWL_STYLE) & WS_CAPTION) == WS_CAPTION)) return null;
            return (new WindowRect(r.Left, r.Top, r.Right, r.Bottom), new WindowRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Right, info.rcMonitor.Bottom),
                Math.Max(96, GetDpiForWindow(h)) / 96.0);
        }
        finally
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
        }
    }

    /// <summary>把自己的窗口放到这里（实际像素），不激活。</summary>
    public static void PlaceOwn(IntPtr own, int left, int top) =>
        SetWindowPos(own, new IntPtr(-1) /* 最上层 */, left, top, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);

    /// <summary>
    /// 自己的窗口改大小之前，趁系统还没动手换掉位置，这样不会先在旧位置闪一下。
    /// <paramref name="lParam"/> 是 WM_WINDOWPOSCHANGING 带来的；<paramref name="place"/> 按新的宽高给出左上角。
    /// </summary>
    public static void OnSizing(IntPtr lParam, Func<int, int, (int Left, int Top)?> place)
    {
        var p = Marshal.PtrToStructure<WINDOWPOS>(lParam);
        if ((p.flags & SWP_NOSIZE) != 0 || place(p.cx, p.cy) is not var (left, top)) return;
        (p.x, p.y) = (left, top);
        p.flags &= ~SWP_NOMOVE;
        Marshal.StructureToPtr(p, lParam, false);
    }

    public const int WM_WINDOWPOSCHANGING = 0x0046;
    private const uint SWP_NOMOVE = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd, after;
        public int x, y, cx, cy;
        public uint flags;
    }

    /// <summary>自己的窗口占的地方（实际像素）。</summary>
    public static WindowRect? OwnRect(IntPtr own) => GetWindowRect(own, out RECT r) ? new WindowRect(r.Left, r.Top, r.Right, r.Bottom) : null;

    /// <summary>自己的窗口不出现在 Alt+Tab 和任务栏里，也不属于某一个虚拟桌面。</summary>
    /// <param name="activates">false = 点它也不会变成当前窗口。</param>
    public static void MakeToolWindow(IntPtr own, bool activates = true) =>
        SetWindowLongPtr(own, GWL_EXSTYLE, new IntPtr(((long)GetWindowLongPtr(own, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | (activates ? 0 : WS_EX_NOACTIVATE)) & ~WS_EX_APPWINDOW));

    /// <summary>「点了这里，要不要激活窗口」；回答 <see cref="MA_NOACTIVATE"/> = 不要，但点击照常收到。</summary>
    public const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    private const long WS_EX_NOACTIVATE = 0x08000000;

    public void Dispose() => Follow(IntPtr.Zero);

    private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr h);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out RECT value, int size);
}
