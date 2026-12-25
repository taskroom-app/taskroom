using System.Diagnostics;
using System.Runtime.InteropServices;
using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>把 Core 的桌面接口接到真实的 Windows 虚拟桌面上。系统接口的错误都换成 <see cref="WorkspaceException"/>，界面能直接提示。</summary>
internal sealed class Win32DesktopHost(VirtualDesktopApi api) : IDesktopHost
{
    /// <summary>切换桌面超过这个时间就记下每一步用了多久，用来查「为什么卡」。</summary>
    private const int SlowMs = 150;

    public VirtualDesktopApi Api => api;
    public Action<string>? Log { get; set; }

    public IReadOnlyList<Guid> Desktops() => Wrap(api.Desktops);
    public Guid Current() => Wrap(api.Current);
    public Guid Create() => Wrap(api.Create);
    public void Remove(Guid desktop, Guid fallback) => Wrap(() => { api.Remove(desktop, fallback); return 0; });

    public void Switch(Guid desktop)
    {
        // 后台测试不能切换正在用电脑的人的桌面。
        if (Win32WindowHost.TestQuiet) throw new WorkspaceException(T("测试模式下不切换桌面。"));
        Wrap(() =>
        {
            // 先把焦点交给任务栏再切。否则焦点留在旧桌面的窗口上：新桌面的桌面图标点不动，任务栏图标会闪。
            var sw = Stopwatch.StartNew();
            var tray = WindowApi.FindTopLevel("Shell_TrayWnd");
            if (tray != IntPtr.Zero) WindowApi.Activate(tray);
            long t1 = sw.ElapsedMilliseconds;
            api.Switch(desktop);
            long t2 = sw.ElapsedMilliseconds;
            FocusOn(desktop);
            long t3 = sw.ElapsedMilliseconds;
            if (t3 > SlowMs) Log?.Invoke($"switch: slow, taskbar={t1} desktop={t2 - t1} focus={t3 - t2} ms");
            if (api.Current() != desktop) Log?.Invoke("switch: Windows is on another desktop right after switching");
            return 0;
        });
    }

    /// <summary>切过去以后把焦点给新桌面最上面的窗口；桌面上没有窗口时给桌面本身，桌面图标才能直接点。</summary>
    private void FocusOn(Guid desktop)
    {
        var hidden = new List<IntPtr>();
        foreach (var h in WindowApi.EnumerateTopLevel()) // 从上往下
        {
            if (!WindowApi.IsVisible(h)) continue;
            var cloak = WindowApi.CloakFlags(h);
            if ((cloak & 1) != 0) continue;
            // 别的桌面上的窗口被系统隐身，先跳过：逐个问系统它在哪个桌面很慢。
            if (cloak != 0) { hidden.Add(h); continue; }
            if (ActivateIfOn(h, desktop)) return;
        }
        // 系统忙的时候，刚切过去的桌面上的窗口可能还没显示出来，再从隐身的里面找一遍。
        foreach (var h in hidden)
            if (ActivateIfOn(h, desktop)) return;
        var desk = WindowApi.FindTopLevel("Progman");
        if (desk != IntPtr.Zero) WindowApi.Activate(desk);
    }

    private bool ActivateIfOn(IntPtr h, Guid desktop)
    {
        if (WindowApi.IsMinimized(h) || !WindowApi.HasOrdinaryShape(h) || api.DesktopOf(h) != desktop) return false;
        WindowApi.Activate(h);
        return true;
    }

    public string GetName(Guid desktop) => Wrap(() => api.GetName(desktop));
    public void SetName(Guid desktop, string name) => Wrap(() => { api.SetName(desktop, name); return 0; });

    public IReadOnlyList<DesktopWindow> ListWindows() => Wrap(() =>
    {
        var result = new List<DesktopWindow>();
        foreach (var h in WindowApi.EnumerateTopLevel())
        {
            if (!WindowApi.IsVisible(h)) continue;
            var s = WindowApi.Snapshot(h);
            // 别的桌面上的窗口被系统隐身（cloaked），所以只按窗口形态判断。
            if (!s.Process.IsKnown || WindowApi.ShapeExcludeReason(s) is not null || !Win32WindowHost.Allowed(s)) continue;
            // 程序自己隐身的窗口（例如挂起的商店应用）用户看不到，不算。只因为在别的桌面而被系统隐身的照常算。
            if ((WindowApi.CloakFlags(h) & 1) != 0) continue;
            if (api.DesktopOf(h) is not { } d) continue; // 不属于任何桌面（系统界面等）
            bool pinned = api.IsPinned(h);
            result.Add(new DesktopWindow(Win32WindowHost.KeyOf(s), s.ExeName, s.Title, s.Minimized, d, pinned));
        }
        return result;
    });

    public bool MoveWindow(WindowKey key, Guid desktop) => Wrap(() =>
    {
        var h = (IntPtr)key.Hwnd;
        if (!Win32WindowHost.SameIdentity(key)) return false;
        bool wasFront = WindowApi.Foreground() == h;
        if (!api.MoveWindow(h, desktop)) return false;
        // 正在用的窗口被挪走后，焦点不能留在看不见的窗口上（和切换桌面是同一个问题）。
        if (wasFront && !Win32WindowHost.TestQuiet && WindowApi.Foreground() == h && api.Current() is var cur && cur != desktop) FocusOn(cur);
        return true;
    });

    public bool SetPinned(WindowKey key, bool pinned) => Wrap(() =>
        Win32WindowHost.SameIdentity(key) && api.SetPinned((IntPtr)key.Hwnd, pinned));

    private static T Wrap<T>(Func<T> f)
    {
        try
        {
            return f();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or TimeoutException or InvalidCastException)
        {
            throw new WorkspaceException(F($"Windows 桌面操作没有成功：{e.Message}"));
        }
    }
}
