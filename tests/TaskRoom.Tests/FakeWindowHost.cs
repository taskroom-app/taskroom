using TaskRoom.Core;

namespace TaskRoom.Tests;

/// <summary>假的窗口系统：在内存里模拟窗口的可见状态、隐藏记录和前台窗口。</summary>
internal sealed class FakeWindowHost : IWindowHost
{
    public sealed class Win
    {
        public required WindowKey Key { get; init; }
        public string Exe { get; init; } = "fake.exe";
        public bool Visible { get; set; } = true;
        public bool HiddenByUs { get; set; }
        public bool Minimized { get; set; }
        public bool Exists { get; set; } = true;
        /// <summary>模拟卡死或拒绝隐藏的程序。</summary>
        public bool RefusesHide { get; set; }
    }

    private long _nextHwnd = 0x1000;
    private long _clock = 1;

    /// <summary>Z 顺序，下标 0 在最上面。</summary>
    public List<Win> Windows { get; } = new();
    public WindowKey? ForegroundKey { get; set; }
    public int HideCalls { get; private set; }

    public Win Open(string exe = "fake.exe")
    {
        long hwnd = _nextHwnd++;
        var w = new Win { Key = new WindowKey(hwnd, (uint)(hwnd % 97 + 1), _clock++), Exe = exe };
        Windows.Insert(0, w);
        ForegroundKey = w.Key;
        return w;
    }

    /// <summary>模拟句柄复用：旧窗口关闭，系统把同一个句柄给了另一个进程的新窗口。</summary>
    public Win ReuseHandle(Win old)
    {
        old.Exists = false;
        var w = new Win { Key = new WindowKey(old.Key.Hwnd, old.Key.Pid + 1000, _clock++) };
        Windows.Insert(0, w);
        return w;
    }

    public Win Get(WindowKey k) => Windows.First(w => w.Key == k && w.Exists);

    public IReadOnlyList<ManagedWindow> ListVisible() =>
        Windows.Where(w => w.Exists && w.Visible).Select(w => new ManagedWindow(w.Key, w.Exe, "", w.Minimized)).ToList();

    public bool Exists(WindowKey key) => Windows.Any(w => w.Key == key && w.Exists);

    public bool IsVisible(WindowKey key) => Windows.Any(w => w.Key == key && w.Exists && w.Visible);

    public IReadOnlyCollection<WindowKey> Hide(IReadOnlyCollection<WindowKey> keys)
    {
        HideCalls++;
        var done = new List<WindowKey>();
        foreach (var k in keys)
        {
            var w = Windows.FirstOrDefault(x => x.Key == k && x.Exists && x.Visible);
            if (w is null || w.RefusesHide) continue;
            w.Visible = false;
            w.HiddenByUs = true;
            done.Add(k);
        }
        return done;
    }

    public IReadOnlyCollection<WindowKey> Show(IReadOnlyCollection<WindowKey> keys)
    {
        var done = new List<WindowKey>();
        foreach (var k in keys)
        {
            var w = Windows.FirstOrDefault(x => x.Key == k && x.Exists);
            if (w is null || !w.HiddenByUs) continue; // 只显示自己藏过的
            w.Visible = true;
            w.HiddenByUs = false;
            done.Add(k);
        }
        return done;
    }

    public int ShowAllHidden()
    {
        int n = 0;
        foreach (var w in Windows.Where(w => w.Exists && w.HiddenByUs))
        {
            w.Visible = true;
            w.HiddenByUs = false;
            n++;
        }
        return n;
    }

    public WindowKey? Foreground() => ForegroundKey is { } k && IsVisible(k) ? k : null;

    public void Activate(WindowKey key)
    {
        ForegroundKey = key;
        var w = Get(key);
        Windows.Remove(w);
        Windows.Insert(0, w);
    }
}

internal sealed class MemoryProjectStore : IProjectStore
{
    public ProjectsFile? Saved { get; private set; }
    public int SaveCount { get; private set; }

    public ProjectsFile? Load(out string? problem)
    {
        problem = null;
        return Saved is null ? null : Clone(Saved);
    }

    public void Save(ProjectsFile file)
    {
        Saved = Clone(file);
        SaveCount++;
    }

    private static ProjectsFile Clone(ProjectsFile f) =>
        System.Text.Json.JsonSerializer.Deserialize<ProjectsFile>(System.Text.Json.JsonSerializer.Serialize(f))!;
}
