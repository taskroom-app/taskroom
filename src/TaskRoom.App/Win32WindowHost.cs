using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>把 Core 的窗口接口接到真实的 Win32 实现上。隐藏/显示都经过 WindowHider，从而守住记录和身份核对的规则。</summary>
internal sealed class Win32WindowHost(WindowHider hider) : IWindowHost
{
    /// <summary>
    /// 仅供测试：环境变量 TASKROOM_TEST_ONLY_EXE=a.exe,b.exe 时只管理这些程序的窗口，
    /// 这样自动测试不会把开发者正在用的窗口藏起来。正常使用时不设置。
    /// </summary>
    private static readonly HashSet<string>? OnlyExe =
        Environment.GetEnvironmentVariable("TASKROOM_TEST_ONLY_EXE") is { Length: > 0 } v
            ? v.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : null;

    internal static bool Allowed(WindowSnapshot s) => OnlyExe is null || OnlyExe.Contains(s.ExeName);

    public IReadOnlyList<ManagedWindow> ListVisible() =>
        WindowApi.ListTopLevel(includeExcluded: false)
            .Where(s => s.Process.IsKnown && Allowed(s))
            .Select(s => new ManagedWindow(KeyOf(s), s.ExeName, s.Title, s.Minimized))
            .ToList();

    public bool Exists(WindowKey key) => WindowApi.Exists(H(key)) && SameIdentity(key);

    public bool IsVisible(WindowKey key) => Exists(key) && WindowApi.IsVisible(H(key));

    public IReadOnlyCollection<WindowKey> Hide(IReadOnlyCollection<WindowKey> keys)
    {
        // 身份对不上的（窗口已关闭、句柄被复用）一律不碰。
        var ok = keys.Where(SameIdentity).ToList();
        if (ok.Count == 0) return [];
        var results = hider.Hide(ok.Select(H));
        var hidden = results.Where(r => r.Success && r.Owner == IntPtr.Zero).Select(r => (long)r.Handle).ToHashSet();
        return ok.Where(k => hidden.Contains(k.Hwnd)).ToList();
    }

    public IReadOnlyCollection<WindowKey> Show(IReadOnlyCollection<WindowKey> keys)
    {
        if (keys.Count == 0) return [];
        hider.Show(keys.Select(H).ToList()); // 只会显示隐藏记录里有的窗口
        return keys.Where(IsVisible).ToList();
    }

    public int ShowAllHidden() =>
        hider.ShowAll().Count(r => r.Success && r.Owner == IntPtr.Zero && WindowApi.IsVisible(r.Handle));

    public WindowKey? Foreground()
    {
        var h = WindowApi.Foreground();
        if (h == IntPtr.Zero) return null;
        var s = WindowApi.Snapshot(h);
        return s.Manageable && s.Process.IsKnown && Allowed(s) ? KeyOf(s) : null;
    }

    public void Activate(WindowKey key)
    {
        if (TestQuiet) return;
        WindowApi.Activate(H(key));
    }

    /// <summary>
    /// 仅供测试：TASKROOM_TEST_QUIET=1 时切换后不激活窗口、不弹提示，后台测试不打扰正在用电脑的人。
    /// </summary>
    public static bool TestQuiet { get; } = Environment.GetEnvironmentVariable("TASKROOM_TEST_QUIET") == "1";

    public static WindowKey KeyOf(WindowSnapshot s) => new((long)s.Handle, s.Process.Pid, s.Process.StartTime);

    private static IntPtr H(WindowKey k) => (IntPtr)k.Hwnd;

    internal static bool SameIdentity(WindowKey k)
    {
        var id = WindowApi.GetIdentity(H(k));
        return id.Pid == k.Pid && id.StartTime == k.ProcessStartTime;
    }
}
