using System.Runtime.InteropServices;
using static TaskRoom.Win32.Interop.NativeMethods;

namespace TaskRoom.Win32;

/// <summary>窗口的位置：<paramref name="ShowCmd"/> 1 正常、2 最小化、3 最大化。坐标是实际像素，不受缩放影响。</summary>
public readonly record struct WindowSpot(IntPtr Handle, ProcessIdentity Process, int ShowCmd, WindowRect Now, WindowRect Restored);

/// <summary>读显示器的摆法和窗口的位置，再放回去。都用异步的方式，没有响应的程序不会拖住我们。</summary>
public static class WindowPlaces
{
    /// <summary>
    /// 显示器的位置、大小和缩放。不看显示器的名字：换个接口插同一台显示器，名字会变，窗口的位置照样有效。没有显示器时为空。
    /// </summary>
    public static string Arrangement()
    {
        IntPtr old = SetThreadDpiAwarenessContext(DPI_PER_MONITOR_AWARE_V2);
        try
        {
            var all = new List<string>();
            MonitorProc each = (monitor, _, _, _) =>
            {
                var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (!GetMonitorInfoW(monitor, ref info)) return true;
                _ = GetDpiForMonitor(monitor, 0, out uint dpi, out uint _);
                var r = info.rcMonitor;
                all.Add($"{r.Left},{r.Top},{r.Right},{r.Bottom}@{dpi}{((info.dwFlags & 1) != 0 ? "*" : "")}");
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, each, IntPtr.Zero);
            GC.KeepAlive(each);
            all.Sort(StringComparer.Ordinal);
            return string.Join(" ", all);
        }
        finally
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
        }
    }

    /// <summary>普通窗口的位置，包括别的虚拟桌面上的。读不到进程的（管理员程序有时会这样）不要。</summary>
    public static IReadOnlyList<WindowSpot> Read(Func<IntPtr, bool>? wanted = null)
    {
        IntPtr old = SetThreadDpiAwarenessContext(DPI_PER_MONITOR_AWARE_V2);
        try
        {
            var result = new List<WindowSpot>();
            foreach (var h in WindowApi.EnumerateTopLevel())
            {
                if (!IsWindowVisible(h) || !WindowApi.HasOrdinaryShape(h) || (WindowApi.CloakFlags(h) & 1) != 0) continue;
                if (wanted is not null && !wanted(h)) continue;
                var id = WindowApi.GetIdentity(h);
                if (!id.IsKnown || WindowApi.GetPlacement(h) is not { } p || !GetWindowRect(h, out RECT r)) continue;
                int state = IsIconic(h) ? 2 : IsZoomed(h) ? 3 : 1;
                result.Add(new WindowSpot(h, id, state, new WindowRect(r.Left, r.Top, r.Right, r.Bottom), p.NormalRect));
            }
            return result;
        }
        finally
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
        }
    }

    /// <summary>
    /// 放回 <paramref name="spot"/> 的位置。不激活，不改前后顺序。最小化着的仍然最小化，只改还原后去哪里；
    /// 也不会去最大化：那要激活窗口，窗口在别的虚拟桌面上时可能把人带过去。
    /// </summary>
    public static bool Put(WindowSpot spot, int currentShowCmd)
    {
        var h = spot.Handle;
        if (WindowApi.GetIdentity(h) != spot.Process || IsHungAppWindow(h)) return false;
        IntPtr old = SetThreadDpiAwarenessContext(DPI_PER_MONITOR_AWARE_V2);
        try
        {
            if (currentShowCmd == 2) return Place(h, SW_SHOWMINNOACTIVE, spot.Restored);
            if (spot.ShowCmd == 3)
            {
                bool ok = Place(h, SW_SHOWNA, spot.Restored); // 最大化着的不会动，只改还原后去哪里
                return currentShowCmd == 3 ? Move(h, spot.Now) && ok : ok;
            }
            if (currentShowCmd == 3) Place(h, SW_SHOWNOACTIVATE, spot.Restored);
            // 贴边半屏的窗口，占的地方和「还原后的地方」不一样，所以最后按占的地方放。
            return Move(h, spot.Now);
        }
        finally
        {
            if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old);
        }
    }

    private static bool Move(IntPtr h, WindowRect r) =>
        SetWindowPos(h, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS | SWP_NOOWNERZORDER);

    private static bool Place(IntPtr h, int show, WindowRect restored)
    {
        var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(h, ref wp)) return false;
        wp.flags = (wp.flags & WPF_RESTORETOMAXIMIZED) | WPF_ASYNCWINDOWPLACEMENT;
        wp.showCmd = show;
        wp.rcNormalPosition = new RECT { Left = restored.Left, Top = restored.Top, Right = restored.Right, Bottom = restored.Bottom };
        return SetWindowPlacement(h, ref wp);
    }

    private const int SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7;
    private const int WPF_RESTORETOMAXIMIZED = 2, WPF_ASYNCWINDOWPLACEMENT = 4;
    private const uint SWP_NOOWNERZORDER = 0x0200;

    private delegate bool MonitorProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(IntPtr monitor, ref MONITORINFO info);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT placement);
}
