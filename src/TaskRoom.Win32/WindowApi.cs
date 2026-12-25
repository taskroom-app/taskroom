using System.Diagnostics;
using System.Globalization;
using static TaskRoom.Win32.Interop.NativeMethods;

namespace TaskRoom.Win32;

public enum WaitOutcome
{
    /// <summary>窗口已达到期望的可见状态。</summary>
    Reached,
    /// <summary>超时仍未达到（程序可能卡住，或拒绝了请求）。</summary>
    TimedOut,
    /// <summary>窗口在等待期间被销毁。</summary>
    Gone,
}

/// <summary>对 Win32 窗口接口的薄封装。不做任何记录，记录由 <see cref="WindowHider"/> 负责。</summary>
public static class WindowApi
{
    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
    };

    public static string FormatHandle(IntPtr h) => "0x" + ((long)h).ToString("X", CultureInfo.InvariantCulture);

    public static IntPtr Foreground() => GetForegroundWindow();

    /// <summary>把窗口带到前台。只在用户刚按过 TaskRoom 的快捷键或切换框时调用，系统才会允许。</summary>
    public static bool Activate(IntPtr h) => SetForegroundWindow(h);

    /// <summary>按类名找顶层窗口，例如 Progman（桌面图标）、Shell_TrayWnd（任务栏）。找不到返回 0。</summary>
    public static IntPtr FindTopLevel(string className) => FindWindowW(className, null);

    /// <summary>
    /// 窗口是哪个程序的。商店应用的窗口外面套着 ApplicationFrameHost.exe，这里往里找真正的程序；找不到时（应用正挂起）为 null。
    /// </summary>
    public static string? ProgramPath(IntPtr h)
    {
        uint pid = GetIdentity(h).Pid;
        if (ProcessInfo.GetImagePath(pid) is not { } path) return null;
        if (!Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return path;
        IntPtr inside = FindWindowExW(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
        if (inside == IntPtr.Zero) return null;
        GetWindowThreadProcessId(inside, out uint real);
        return ProcessInfo.GetImagePath(real);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? className, string? title);

    /// <summary>对话框属于哪个窗口：沿所属窗口一直往上；没有所属窗口时是它自己。</summary>
    public static IntPtr RootOwner(IntPtr h)
    {
        for (int depth = 0; depth < 32 && GetWindow(h, GW_OWNER) is var o && o != IntPtr.Zero && IsWindowVisible(o); depth++) h = o;
        return h;
    }

    private static bool IsOnAnyMonitor(IntPtr h)
    {
        if (!GetWindowRect(h, out RECT r)) return true; // 读不到就不动它
        return MonitorFromRect(ref r, MONITOR_DEFAULTTONULL) != IntPtr.Zero;
    }

    public static bool TryParseHandle(string text, out IntPtr handle)
    {
        handle = IntPtr.Zero;
        text = text.Trim();
        long v;
        bool ok = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)
            : long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
        if (!ok || v == 0) return false;
        handle = (IntPtr)v;
        return true;
    }

    public static List<IntPtr> EnumerateTopLevel()
    {
        var list = new List<IntPtr>();
        EnumWindowsProc cb = (h, _) => { list.Add(h); return true; };
        EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return list;
    }

    /// <summary>列出可见的顶层窗口。<paramref name="includeExcluded"/> 为 true 时也返回被排除的（带原因）。</summary>
    public static List<WindowSnapshot> ListTopLevel(bool includeExcluded)
    {
        var result = new List<WindowSnapshot>();
        foreach (var h in EnumerateTopLevel())
        {
            // 不可见窗口数量很多，又不归我们管，直接跳过。
            if (!IsWindowVisible(h)) continue;
            var s = Snapshot(h);
            if (includeExcluded || s.Manageable) result.Add(s);
        }
        return result;
    }

    public static bool Exists(IntPtr h) => IsWindow(h);
    public static bool IsVisible(IntPtr h) => IsWindowVisible(h);

    public static ProcessIdentity GetIdentity(IntPtr h)
    {
        GetWindowThreadProcessId(h, out uint pid);
        return pid == 0 ? default : new ProcessIdentity(pid, ProcessInfo.GetStartTime(pid));
    }

    /// <summary>DWM 隐身原因：1 = 程序自己隐身（例如挂起的商店应用），2 = 系统隐身（在别的虚拟桌面上），4 = 继承自所属窗口。</summary>
    public static int CloakFlags(IntPtr h) =>
        DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 ? cloaked : 0;

    public static bool IsCloaked(IntPtr h) =>
        DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>
    /// 在这段代码里按「每显示器 DPI 感知」读写坐标。否则在缩放不是 100% 的屏幕上，
    /// 不感知 DPI 的宿主进程读到的是系统换算过的坐标，判断「是否在屏幕外」会出错。
    /// </summary>
    private readonly struct DpiScope : IDisposable
    {
        private readonly IntPtr _old;
        private DpiScope(IntPtr old) => _old = old;
        public static DpiScope PerMonitor() => new(SetThreadDpiAwarenessContext(DPI_PER_MONITOR_AWARE_V2));
        public void Dispose()
        {
            if (_old != IntPtr.Zero) SetThreadDpiAwarenessContext(_old);
        }
    }

    public static WindowSnapshot Snapshot(IntPtr h)
    {
        using var dpi = DpiScope.PerMonitor();
        var identity = GetIdentity(h);
        string cls = GetClassName(h);
        long ex = (long)GetWindowLongPtr(h, GWL_EXSTYLE);
        bool visible = IsWindowVisible(h);
        bool cloaked = IsCloaked(h);
        IntPtr owner = GetWindow(h, GW_OWNER);
        GetWindowRect(h, out RECT r);

        string? exePath = identity.Pid == 0 ? null : ProcessInfo.GetImagePath(identity.Pid);
        bool? elevated = identity.Pid == 0 ? null : ProcessInfo.IsElevated(identity.Pid);
        return new WindowSnapshot
        {
            Handle = h,
            Process = identity,
            ExePath = exePath,
            ClassName = cls,
            Title = GetTitle(h),
            Visible = visible,
            Cloaked = cloaked,
            Minimized = IsIconic(h),
            Maximized = IsZoomed(h),
            Hung = IsHungAppWindow(h),
            Elevated = elevated,
            Owner = owner,
            ExStyle = ex,
            Rect = new WindowRect(r.Left, r.Top, r.Right, r.Bottom),
            Placement = GetPlacement(h),
            ExcludeReason = ExcludeReasonFor(h, identity.Pid, cls, ex, visible, cloaked, owner)
                            ?? ManageProblem(exePath, elevated),
        };
    }

    // 「用户能在任务栏看到的普通窗口」的判断，规则与 Alt+Tab 的常见近似一致。
    private static string? ExcludeReasonFor(IntPtr h, uint pid, string cls, long ex, bool visible, bool cloaked, IntPtr owner)
    {
        if (pid == ProcessInfo.CurrentPid) return "self";
        if (!visible) return "invisible";
        if (cloaked) return "cloaked";
        if (h == GetShellWindow() || ShellClasses.Contains(cls)) return "shell";
        bool appWindow = (ex & WS_EX_APPWINDOW) != 0;
        if (!appWindow && (ex & WS_EX_TOOLWINDOW) != 0) return "tool-window";
        if (!appWindow && owner != IntPtr.Zero) return "owned";
        if (!appWindow && (ex & WS_EX_NOACTIVATE) != 0) return "no-activate";
        return null;
    }

    /// <summary>
    /// 只按窗口形态判断（不看是否被隐身、是否管理员程序）。虚拟桌面模式用：别的桌面上的窗口被系统隐身（cloaked），
    /// 但仍是普通窗口；挪桌面由资源管理器执行，不受 UIPI 限制，也不会留下空白任务栏按钮。
    /// </summary>
    public static string? ShapeExcludeReason(WindowSnapshot s) =>
        ExcludeReasonFor(s.Handle, s.Process.Pid, s.ClassName, s.ExStyle, s.Visible, cloaked: false, s.Owner);

    /// <summary>和 <see cref="ShapeExcludeReason"/> 一样的判断，但不打开进程、不读标题，切换桌面时用，要快。</summary>
    public static bool HasOrdinaryShape(IntPtr h)
    {
        GetWindowThreadProcessId(h, out uint pid);
        return ExcludeReasonFor(h, pid, GetClassName(h), (long)GetWindowLongPtr(h, GWL_EXSTYLE), IsWindowVisible(h), cloaked: false, GetWindow(h, GW_OWNER)) is null;
    }

    public static bool IsMinimized(IntPtr h) => IsIconic(h);

    private static readonly bool SelfElevated = ProcessInfo.IsElevated(ProcessInfo.CurrentPid) == true;

    /// <summary>是普通窗口，但 TaskRoom 不应该去藏它的原因。</summary>
    private static string? ManageProblem(string? exePath, bool? elevated)
    {
        // 普通权限的程序发给管理员程序的窗口操作会被系统拦下（UIPI），藏不住。读不到权限的也一样当作管理员程序。
        if (!SelfElevated && elevated != false) return "elevated";
        // 应用商店应用（计算器、设置等）的外框窗口藏起后，任务栏按钮还在，点它会出现空白窗口。
        if (exePath is not null && Path.GetFileName(exePath).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            return "store-app";
        return null;
    }

    /// <summary>当前可见、且最终所属窗口是 <paramref name="owner"/> 的其他顶层窗口（弹窗、对话框）。</summary>
    public static List<IntPtr> GetVisibleOwnedWindows(IntPtr owner)
    {
        var result = new List<IntPtr>();
        foreach (var h in EnumerateTopLevel())
        {
            if (h == owner || !IsWindowVisible(h)) continue;
            if (IsOwnedBy(h, owner)) result.Add(h);
        }
        return result;
    }

    // 不用 GetAncestor(GA_ROOTOWNER)：它沿 GetParent 往上走，而 GetParent 只对 WS_POPUP 窗口返回所属窗口，
    // 没有 WS_POPUP 的对话框（例如 WinForms 的 Form.Show(owner)）会被漏掉。这里直接沿 GW_OWNER 链走。
    private static bool IsOwnedBy(IntPtr h, IntPtr owner)
    {
        IntPtr cur = GetWindow(h, GW_OWNER);
        for (int depth = 0; cur != IntPtr.Zero && depth < 32; depth++)
        {
            if (cur == owner) return true;
            cur = GetWindow(cur, GW_OWNER);
        }
        return false;
    }

    public static string GetTitle(IntPtr h)
    {
        int len = GetWindowTextLengthW(h);
        if (len <= 0) return "";
        var buf = new char[len + 1];
        int n = GetWindowTextW(h, buf, buf.Length);
        return n > 0 ? new string(buf, 0, n) : "";
    }

    public static string GetClassName(IntPtr h)
    {
        var buf = new char[256];
        int n = GetClassNameW(h, buf, buf.Length);
        return n > 0 ? new string(buf, 0, n) : "";
    }

    public static WindowPlacementInfo? GetPlacement(IntPtr h)
    {
        using var dpi = DpiScope.PerMonitor();
        var wp = new WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(h, ref wp)) return null;
        var n = wp.rcNormalPosition;
        return new WindowPlacementInfo(wp.showCmd, new WindowRect(n.Left, n.Top, n.Right, n.Bottom));
    }

    /// <summary>异步请求隐藏。用 Async 版本，卡死的程序不会拖住我们。</summary>
    public static void RequestHide(IntPtr h) => ShowWindowAsync(h, SW_HIDE);

    /// <summary>异步请求显示，保持原来的最大化/最小化状态，不抢焦点。</summary>
    public static void RequestShow(IntPtr h) => ShowWindowAsync(h, SW_SHOWNA);

    /// <summary>
    /// ShowWindowAsync 返回时窗口未必已经变化，这里轮询 IsWindowVisible 直到达到期望状态或超时。
    /// </summary>
    public static Dictionary<IntPtr, WaitOutcome> WaitForVisibility(IEnumerable<IntPtr> handles, bool visible, TimeSpan timeout)
    {
        var result = new Dictionary<IntPtr, WaitOutcome>();
        var pending = new HashSet<IntPtr>(handles);
        foreach (var h in pending) result[h] = WaitOutcome.TimedOut;

        var sw = Stopwatch.StartNew();
        while (pending.Count > 0)
        {
            foreach (var h in pending.ToArray())
            {
                if (!IsWindow(h))
                {
                    result[h] = WaitOutcome.Gone;
                    pending.Remove(h);
                }
                else if (IsWindowVisible(h) == visible)
                {
                    result[h] = WaitOutcome.Reached;
                    pending.Remove(h);
                }
            }
            if (pending.Count == 0 || sw.Elapsed >= timeout) break;
            Thread.Sleep(15);
        }
        return result;
    }

    /// <summary>
    /// 如果窗口不在任何显示器上（例如隐藏期间拔掉了显示器），把它移到主屏工作区左上角。返回 true 表示做了移动。
    /// 判断从严：<paramref name="rectWhenHidden"/> 当时就在屏幕外的不动（那是程序自己的选择）；
    /// 刚显示时位置可能还在变化，隔一会儿再查一次，两次都在屏幕外才移动。
    /// </summary>
    public static bool EnsureOnScreen(IntPtr h, WindowRect? rectWhenHidden)
    {
        using var dpi = DpiScope.PerMonitor();
        if (IsIconic(h) || IsZoomed(h)) return false;
        if (rectWhenHidden is { } before)
        {
            var b = new RECT { Left = before.Left, Top = before.Top, Right = before.Right, Bottom = before.Bottom };
            if (MonitorFromRect(ref b, MONITOR_DEFAULTTONULL) == IntPtr.Zero) return false;
        }
        if (IsOnAnyMonitor(h)) return false;
        Thread.Sleep(200);
        if (!IsWindow(h) || IsIconic(h) || IsOnAnyMonitor(h)) return false;

        var work = new RECT();
        if (!SystemParametersInfoW(SPI_GETWORKAREA, 0, ref work, 0)) return false;
        return SetWindowPos(h, IntPtr.Zero, work.Left + 40, work.Top + 40, 0, 0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_ASYNCWINDOWPOS);
    }
}
