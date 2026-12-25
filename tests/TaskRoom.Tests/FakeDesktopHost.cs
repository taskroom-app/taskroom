using TaskRoom.Core;

namespace TaskRoom.Tests;

/// <summary>假的 Windows 虚拟桌面：桌面列表、当前桌面、名字和每个窗口所在的桌面。</summary>
internal sealed class FakeDesktopHost : IDesktopHost
{
    public sealed class Win
    {
        public required WindowKey Key { get; init; }
        public string Exe { get; init; } = "fake.exe";
        public Guid Desktop { get; set; }
        public bool Pinned { get; set; }
        public bool Exists { get; set; } = true;
        public bool RefusesMove { get; set; }
    }

    private long _nextHwnd = 0x2000;

    public List<Guid> DesktopList { get; } = [Guid.NewGuid()];
    public Dictionary<Guid, string> Names { get; } = new();
    public Guid CurrentDesktop { get; set; }
    public List<Win> Windows { get; } = new();
    public int SwitchCalls { get; private set; }

    public FakeDesktopHost() => CurrentDesktop = DesktopList[0];

    public Win Open(string exe = "fake.exe", Guid? desktop = null)
    {
        long h = _nextHwnd++;
        var w = new Win { Key = new WindowKey(h, (uint)(h % 89 + 1), h), Exe = exe, Desktop = desktop ?? CurrentDesktop };
        Windows.Insert(0, w);
        return w;
    }

    /// <summary>模拟用户在任务视图里新建桌面。</summary>
    public Guid UserCreates(string name = "")
    {
        var d = Guid.NewGuid();
        DesktopList.Add(d);
        if (name.Length > 0) Names[d] = name;
        return d;
    }

    public bool VisibleNow(Win w) => w.Exists && (w.Pinned || w.Desktop == CurrentDesktop);

    public IReadOnlyList<Guid> Desktops() => DesktopList.ToList();
    public Guid Current() => CurrentDesktop;

    public Guid Create() => UserCreates();

    public void Remove(Guid desktop, Guid fallback)
    {
        if (!DesktopList.Contains(desktop)) throw new WorkspaceException("没有这个桌面");
        foreach (var w in Windows.Where(w => w.Desktop == desktop)) w.Desktop = fallback;
        DesktopList.Remove(desktop);
        if (CurrentDesktop == desktop) CurrentDesktop = fallback;
    }

    public void Switch(Guid desktop)
    {
        if (!DesktopList.Contains(desktop)) throw new WorkspaceException("没有这个桌面");
        SwitchCalls++;
        CurrentDesktop = desktop;
    }

    public string GetName(Guid desktop) => Names.GetValueOrDefault(desktop, "");
    public void SetName(Guid desktop, string name) => Names[desktop] = name;

    public IReadOnlyList<DesktopWindow> ListWindows() =>
        Windows.Where(w => w.Exists).Select(w => new DesktopWindow(w.Key, w.Exe, "", false, w.Desktop, w.Pinned)).ToList();

    public bool MoveWindow(WindowKey key, Guid desktop)
    {
        var w = Windows.FirstOrDefault(x => x.Key == key && x.Exists);
        if (w is null || w.RefusesMove || !DesktopList.Contains(desktop)) return false;
        w.Desktop = desktop;
        return true;
    }

    public bool SetPinned(WindowKey key, bool pinned)
    {
        var w = Windows.FirstOrDefault(x => x.Key == key && x.Exists);
        if (w is null) return false;
        w.Pinned = pinned;
        return true;
    }
}
