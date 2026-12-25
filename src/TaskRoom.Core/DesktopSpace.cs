namespace TaskRoom.Core;

/// <summary>某个桌面上（或固定到所有桌面）的一个普通窗口。</summary>
public sealed record DesktopWindow(WindowKey Key, string Exe, string Title, bool Minimized, Guid Desktop, bool Pinned);

/// <summary>Core 对 Windows 虚拟桌面的全部要求。真实实现在 App 里，测试里用假的。出错时抛 <see cref="WorkspaceException"/>。</summary>
public interface IDesktopHost
{
    /// <summary>所有桌面，按 Windows 的顺序（任务视图里从左到右）。</summary>
    IReadOnlyList<Guid> Desktops();
    Guid Current();
    /// <summary>新建桌面（排在最后），不切换过去。</summary>
    Guid Create();
    /// <summary>删除桌面，上面的窗口由 Windows 挪到 <paramref name="fallback"/>。</summary>
    void Remove(Guid desktop, Guid fallback);
    void Switch(Guid desktop);
    /// <summary>用户或 TaskRoom 给桌面起的名字；没起过时为空。</summary>
    string GetName(Guid desktop);
    void SetName(Guid desktop, string name);
    /// <summary>所有桌面上可管理的窗口（包括别的桌面上被系统隐身的），按 Z 顺序从上到下。</summary>
    IReadOnlyList<DesktopWindow> ListWindows();
    /// <summary>把窗口挪到某个桌面，返回是否成功。从不隐藏或关闭窗口。</summary>
    bool MoveWindow(WindowKey key, Guid desktop);
    /// <summary>固定到所有桌面或取消，返回是否成功。</summary>
    bool SetPinned(WindowKey key, bool pinned);
}

/// <summary>
/// 虚拟桌面模式：每个项目对应一个 Windows 桌面。窗口在哪个桌面由 Windows 记着，TaskRoom 只记项目名、留言和对应的桌面 ID。
/// 切换项目 = 切换桌面；把窗口归到项目 = 把它挪到那个桌面。窗口从不被隐藏，TaskRoom 退出或崩溃时什么都不用恢复。
/// 用户在任务视图（Win+Tab）里新建、删除、改名桌面，或用 Win+Ctrl+←/→ 切换，TaskRoom 每次操作前都会同步过来。
/// </summary>
public sealed class DesktopSpace : IProjectSpace
{
    private readonly IDesktopHost _host;
    private readonly IProjectStore _store;
    private readonly Func<DateTimeOffset> _now;
    private readonly Lock _gate = new();
    private ProjectsFile _data;
    /// <summary>
    /// 窗口清点要逐个问系统（约 0.3 秒），打开切换框时会连着用好几次，所以短时间内复用。
    /// 自己挪过窗口、改过常显后立刻作废。
    /// </summary>
    private IReadOnlyList<DesktopWindow>? _windowsCache;
    private DateTimeOffset _windowsAt;
    private static readonly TimeSpan WindowsCacheFor = TimeSpan.FromSeconds(1.5);

    // 切换时只改「当前项目」和「最近使用」，丢了也能从 Windows 重新读到，所以不让按键等硬盘：写盘放到后台。
    private readonly Action<Action> _background;
    private readonly Lock _writeGate = new();
    private bool _saveQueued;
    private long _version, _written;
    private DateTimeOffset? _switchedAt;

    /// <param name="background">在后台执行一件事；测试时可以换成马上执行。</param>
    public DesktopSpace(IDesktopHost host, IProjectStore store, Func<DateTimeOffset>? now = null, Action<Action>? background = null)
    {
        _background = background ?? (a => Task.Run(a));
        _host = host;
        _store = store;
        _now = now ?? (() => DateTimeOffset.Now);
        _data = store.Load(out string? problem) ?? new ProjectsFile();
        LoadProblem = problem;
        lock (_gate)
        {
            MigrationNote = Migrate();
            Reconcile();
            Save();
        }
    }

    /// <summary>
    /// 发现桌面变了，而且不是 TaskRoom 切的（Win+Ctrl+←/→、任务视图、点到别的桌面上的窗口……）。
    /// 参数是原来和现在的第几个桌面（从 1 开始；原来的桌面已经被删掉时为 0），以及离 TaskRoom 上一次切换过了多久
    /// （没切过为 null）。在锁里调用，只能做记日志这样的小事。
    /// </summary>
    public Action<int, int, TimeSpan?>? SwitchedOutside { get; set; }

    public bool UsesDesktops => true;
    public string? LoadProblem { get; }

    /// <summary>第一次用桌面模式时，把藏窗口模式的项目变成桌面的结果说明；没有迁移时为 null。</summary>
    public string? MigrationNote { get; }

    public string CurrentProjectId { get { lock (_gate) { ReconcileDesktops(); return _data.CurrentProjectId; } } }
    public string CurrentProjectName { get { lock (_gate) { ReconcileDesktops(); return Current.Name; } } }

    private Project Current => _data.Projects.First(p => p.Id == _data.CurrentProjectId);

    // ---------------- 查询 ----------------

    public IReadOnlyList<ProjectView> ListProjects()
    {
        lock (_gate)
        {
            var windows = Reconcile();
            return ProjectExtras.Listed(_data)
                .OrderByDescending(p => p.Id == _data.CurrentProjectId)
                .ThenByDescending(p => p.LastUsedAt)
                .Select(p => new ProjectView(p.Id, p.Name, p.Note, WindowsOn(windows, DesktopOf(p)).Count(), p.Id == _data.CurrentProjectId, p.LastUsedAt))
                .ToList();
        }
    }

    public IReadOnlyList<string> ProjectNamesInOrder
    {
        get { lock (_gate) { ReconcileDesktops(); return ProjectExtras.Listed(_data).Select(p => p.Name).ToList(); } }
    }

    public string? FindIdByName(string name)
    {
        lock (_gate) { ReconcileDesktops(); return FindByName(name)?.Id; }
    }

    public string? ProjectOf(WindowKey key)
    {
        lock (_gate)
        {
            var w = Reconcile().FirstOrDefault(x => x.Key == key);
            if (w is null || w.Pinned || IsPinnedExe(w.Exe)) return null;
            return _data.Projects.FirstOrDefault(p => DesktopOf(p) == w.Desktop)?.Id;
        }
    }

    public bool IsAlwaysVisible(string exe)
    {
        lock (_gate) return IsPinnedExe(exe);
    }

    public IReadOnlyList<string> AlwaysVisibleExes
    {
        get { lock (_gate) return _data.AlwaysVisibleExes.ToList(); }
    }

    public IReadOnlyList<ManagedWindow> CurrentProjectWindows()
    {
        lock (_gate)
        {
            var windows = Reconcile();
            return WindowsOn(windows, DesktopOf(Current)).Select(w => new ManagedWindow(w.Key, w.Exe, w.Title, w.Minimized)).ToList();
        }
    }

    // ---------------- 切换 ----------------

    // 切换只核对桌面，不清点窗口，按键后马上切过去。（常显程序新开的窗口在下次打开切换框时固定到所有桌面。）
    public SwitchResult SwitchTo(string projectId)
    {
        lock (_gate)
        {
            ReconcileDesktops(names: false);
            return SwitchLocked(ById(projectId));
        }
    }

    public SwitchResult CreateAndSwitch(string name)
    {
        lock (_gate)
        {
            ReconcileDesktops();
            return SwitchLocked(CreateLocked(name));
        }
    }

    public SwitchResult? SwitchAdjacent(int steps)
    {
        lock (_gate)
        {
            ReconcileDesktops(names: false);
            var listed = ProjectExtras.Listed(_data);
            int n = listed.Count;
            if (n < 2) return null;
            int i = listed.FindIndex(p => p.Id == _data.CurrentProjectId);
            int next = ((i + steps) % n + n) % n;
            return SwitchLocked(listed[next]);
        }
    }

    public string? AdjacentProjectId(int direction)
    {
        lock (_gate)
        {
            ReconcileDesktops();
            var listed = ProjectExtras.Listed(_data);
            int n = listed.Count;
            if (n < 2) return null;
            int i = listed.FindIndex(p => p.Id == _data.CurrentProjectId);
            return listed[((i + (direction < 0 ? -1 : 1)) % n + n) % n].Id;
        }
    }

    public SwitchResult? SwitchBack()
    {
        lock (_gate)
        {
            ReconcileDesktops(names: false);
            return ProjectExtras.LastUsedOther(_data) is { } p ? SwitchLocked(p) : null;
        }
    }

    public string? BackProjectId
    {
        get { lock (_gate) { ReconcileDesktops(names: false); return ProjectExtras.LastUsedOther(_data)?.Id; } }
    }

    public SwitchResult? SwitchToNumber(int number)
    {
        lock (_gate)
        {
            ReconcileDesktops(names: false);
            var listed = ProjectExtras.Listed(_data);
            return number >= 1 && number <= listed.Count ? SwitchLocked(listed[number - 1]) : null;
        }
    }

    public ProjectOrder Order()
    {
        lock (_gate) { ReconcileDesktops(); return ProjectExtras.Order(_data); }
    }

    /// <summary>调用前刚核对过桌面（<see cref="ReconcileDesktops"/>），所以「当前项目」就是现在的桌面，不用再问一次系统。</summary>
    private SwitchResult SwitchLocked(Project target)
    {
        if (target.Id != _data.CurrentProjectId) _host.Switch(DesktopOf(target));
        _data.CurrentProjectId = target.Id;
        target.LastUsedAt = _now();
        _switchedAt = target.LastUsedAt;
        SaveSoon();
        return new SwitchResult(target.Name, target.Note, 0, 0, [], []) { Order = ProjectExtras.Order(_data) };
    }

    // ---------------- 项目管理 ----------------

    public string CreateProject(string name)
    {
        lock (_gate)
        {
            ReconcileDesktops();
            return CreateLocked(name).Id;
        }
    }

    public void Rename(string projectId, string newName)
    {
        lock (_gate)
        {
            ReconcileDesktops();
            var p = ById(projectId);
            newName = ValidateName(newName, except: p);
            _host.SetName(DesktopOf(p), newName);
            p.Name = newName;
            Save();
        }
    }

    public void SetNote(string projectId, string note)
    {
        lock (_gate)
        {
            ReconcileDesktops();
            note = note.Trim();
            if (note.Length > 300) throw new WorkspaceException(T("留言最多 300 个字。"));
            ById(projectId).Note = note;
            Save();
        }
    }

    public int Delete(string projectId)
    {
        lock (_gate)
        {
            var windows = Reconcile();
            var p = ById(projectId);
            if (p.Id == _data.CurrentProjectId)
                throw new WorkspaceException(T("不能删除当前桌面。先切到别的桌面，再删除它。"));
            int count = WindowsOn(windows, DesktopOf(p)).Count();
            _host.Remove(DesktopOf(p), DesktopOf(Current)); // Windows 把窗口挪到当前桌面，不会关闭
            Invalidate();
            _data.Projects.Remove(p);
            Save();
            return count;
        }
    }

    // ---------------- 窗口 ----------------

    public bool MoveWindow(WindowKey key, string projectId)
    {
        lock (_gate)
        {
            var windows = Reconcile();
            var target = ById(projectId);
            var w = windows.FirstOrDefault(x => x.Key == key)
                ?? throw new WorkspaceException(T("这个窗口不归 TaskRoom Free 管（例如桌面、任务栏或弹窗）。"));
            if (w.Pinned || IsPinnedExe(w.Exe))
                throw new WorkspaceException(F($"{w.Exe} 设成了在所有桌面都显示，先取消常显再移动它。"));
            var d = DesktopOf(target);
            if (w.Desktop == d) return true;
            Invalidate();
            if (!_host.MoveWindow(key, d))
                throw new WorkspaceException(T("Windows 不允许把这个窗口挪到别的桌面。"));
            return d != DesktopOf(Current);
        }
    }

    public MoveResult MoveWindows(IReadOnlyCollection<WindowKey> keys, string projectId)
    {
        lock (_gate)
        {
            var windows = Reconcile();
            var target = ById(projectId);
            var d = DesktopOf(target);
            bool away = d != DesktopOf(Current);
            var distinct = keys.Distinct().ToList();
            var candidates = distinct
                .Select(k => windows.FirstOrDefault(w => w.Key == k))
                .Where(w => w is not null && !w.Pinned && !IsPinnedExe(w.Exe))
                .Select(w => w!)
                .ToList();
            Invalidate();
            int moved = 0, gone = 0;
            var failed = new List<WindowKey>();
            foreach (var w in candidates)
            {
                if (w.Desktop == d || _host.MoveWindow(w.Key, d))
                {
                    moved++;
                    if (away) gone++;
                }
                else failed.Add(w.Key);
            }
            return new MoveResult(target.Name, moved, gone, distinct.Count - candidates.Count, failed);
        }
    }

    public bool ToggleAlwaysVisible(string exe)
    {
        lock (_gate)
        {
            var windows = Reconcile();
            var list = _data.AlwaysVisibleExes;
            int i = list.FindIndex(e => e.Equals(exe, StringComparison.OrdinalIgnoreCase));
            bool on = i < 0;
            if (on) list.Add(exe);
            else list.RemoveAt(i);
            Invalidate();
            foreach (var w in windows.Where(w => w.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)))
                _host.SetPinned(w.Key, on);
            Save();
            return on;
        }
    }

    // ---------------- 收起窗口 ----------------

    // 收到一个临时的 Windows 桌面上：窗口不被隐藏，TaskRoom 崩溃了也能在任务视图里找到。

    private Project? AsideProject => _data.Projects.FirstOrDefault(p => p.Aside);

    private bool OnAside(DesktopWindow w) => !w.Pinned && AsideProject is { } a && DesktopOf(a) == w.Desktop;

    public bool IsAside(string projectId)
    {
        lock (_gate) return AsideProject?.Id == projectId;
    }

    public IReadOnlyList<SpaceWindow> AllWindows()
    {
        lock (_gate)
        {
            Invalidate();
            var windows = Reconcile();
            var here = DesktopOf(Current);
            return windows.Select(w =>
            {
                bool aside = OnAside(w), everywhere = !aside && (w.Pinned || IsPinnedExe(w.Exe));
                return new SpaceWindow(w.Key, w.Exe, w.Title, everywhere ? null : _data.Projects.FirstOrDefault(p => DesktopOf(p) == w.Desktop)?.Id,
                    everywhere || w.Desktop == here, aside);
            }).ToList();
        }
    }

    public IReadOnlyCollection<WindowKey> PutAside(IReadOnlyCollection<WindowKey> keys)
    {
        lock (_gate)
        {
            // 从下往上挪：最前面的窗口最后走，焦点只需要交接一次。
            var todo = Reconcile().Where(w => keys.Contains(w.Key)).Reverse().ToList();
            if (todo.Count == 0) return [];
            var d = DesktopOf(AsideProject ?? CreateAside());
            Invalidate();
            var moved = new List<WindowKey>();
            foreach (var w in todo)
            {
                if (OnAside(w) || Try(() => (!w.Pinned || _host.SetPinned(w.Key, false)) && _host.MoveWindow(w.Key, d))) moved.Add(w.Key);
                else if (w.Pinned) Try(() => _host.SetPinned(w.Key, true)); // 没挪成，恢复原样
            }
            return moved;
        }
    }

    public IReadOnlyCollection<WindowKey> TakeBack(IReadOnlyCollection<(WindowKey Key, string? ProjectId)> windows)
    {
        lock (_gate)
        {
            Invalidate();
            var there = Reconcile().Where(OnAside).Reverse().ToList();
            Invalidate();
            var moved = new List<WindowKey>();
            foreach (var w in there)
            {
                if (windows.FirstOrDefault(x => x.Key == w.Key) is not { Key.Hwnd: not 0 } from) continue;
                bool everywhere = from.ProjectId is null || IsPinnedExe(w.Exe);
                var home = _data.Projects.FirstOrDefault(p => p.Id == from.ProjectId && !p.Aside) ?? BackTo;
                if (Try(() => _host.MoveWindow(w.Key, DesktopOf(home)) && (!everywhere || _host.SetPinned(w.Key, true)))) moved.Add(w.Key);
            }
            return moved;
        }
    }

    public void CloseAside()
    {
        lock (_gate)
        {
            ReconcileDesktops(names: false);
            if (AsideProject is not { } p) return;
            var back = BackTo;
            if (back == p) // 只剩这一个桌面了，不能删，当成普通桌面
            {
                p.Aside = false;
                Save();
                return;
            }
            // 用户正在那个桌面上看：先带人回去，不然删掉后焦点没有着落。
            if (p.Id == _data.CurrentProjectId) Try(() => { SwitchLocked(back); return true; });
            _host.Remove(DesktopOf(p), DesktopOf(back)); // 上面还有窗口的话，Windows 会挪过去，不会关闭
            Invalidate();
            _data.Projects.Remove(p);
            if (_data.CurrentProjectId == p.Id) _data.CurrentProjectId = back.Id;
            Save();
        }
    }

    /// <summary>不知道该回哪里的窗口去这里：当前桌面；人正在收窗口的那个桌面上时，是上一次用的桌面。</summary>
    private Project BackTo => Current.Aside ? ProjectExtras.LastUsedOther(_data) ?? Current : Current;

    private Project CreateAside()
    {
        var d = _host.Create();
        string name = Unique(T("收起的窗口"), _data.Projects);
        _host.SetName(d, name);
        var p = new Project { Id = Guid.NewGuid().ToString("N")[..8], Name = name, DesktopId = d.ToString(), Aside = true };
        _data.Projects.Add(p);
        Save();
        return p;
    }

    /// <summary>一个窗口挪不动，不耽误其他的。</summary>
    private static bool Try(Func<bool> f)
    {
        try { return f(); }
        catch (WorkspaceException) { return false; }
    }

    /// <summary>桌面模式不藏窗口，没有要放回的。（藏窗口模式留下的记录由 App 在启动和急救时处理。）</summary>
    public int Rescue() => 0;

    // ---------------- 内部 ----------------

    /// <summary>
    /// 第一次用桌面模式：原来的当前项目对应现在的桌面；其他项目各建一个桌面，把还开着的、记得归属的窗口挪过去。
    /// </summary>
    private string? Migrate()
    {
        var legacy = _data.Projects.Where(p => p.DesktopId.Length == 0).ToList();
        if (legacy.Count == 0) return null;

        var cur = _host.Current();
        var used = _data.Projects.Where(p => p.DesktopId.Length > 0).Select(DesktopOf).ToHashSet();
        var owners = _data.Windows.GroupBy(w => w.ProjectId).ToDictionary(g => g.Key, g => g.Select(w => new WindowKey(w.Hwnd, w.Pid, w.ProcessStartTime)).ToHashSet());
        var windows = _host.ListWindows();
        int created = 0, moved = 0;
        foreach (var p in legacy.OrderByDescending(p => p.Id == _data.CurrentProjectId))
        {
            Guid d;
            if (!used.Contains(cur) && (p.Id == _data.CurrentProjectId || legacy.Count == 1)) d = cur;
            else
            {
                d = _host.Create();
                created++;
                _host.SetName(d, p.Name);
            }
            used.Add(d);
            p.DesktopId = d.ToString();
            if (d == cur || !owners.TryGetValue(p.Id, out var mine)) continue;
            foreach (var w in windows.Where(w => mine.Contains(w.Key) && !w.Pinned && !IsPinnedExe(w.Exe)))
                if (_host.MoveWindow(w.Key, d)) moved++;
        }
        _data.Windows.Clear(); // 归属以后由 Windows 记着
        if (created == 0) return null;
        return Say(F($"原来的 {created} 个桌面变成了 Windows 桌面。"), moved > 0 ? F($"{moved} 个窗口挪到了各自的桌面。") : "", T("按 Win+Tab 可以看到全部桌面。"));
    }

    /// <summary>
    /// 和 Windows 同步：用户在系统里删掉的桌面，对应的项目去掉；新出现的桌面成为新项目；在任务视图里改的名字采用过来；
    /// 项目顺序跟桌面顺序一致；当前项目 = 当前桌面。常显程序的新窗口固定到所有桌面。返回所有窗口。
    /// </summary>
    private IReadOnlyList<DesktopWindow> Reconcile()
    {
        ReconcileDesktops();
        var now = _now();
        if (_windowsCache is not null && now - _windowsAt < WindowsCacheFor && now >= _windowsAt) return _windowsCache;
        var windows = _host.ListWindows();
        if (_data.AlwaysVisibleExes.Count > 0)
        {
            var result = new List<DesktopWindow>(windows.Count);
            foreach (var w in windows)
            {
                // 收起来的常显程序不能又固定回所有桌面。
                if (!w.Pinned && IsPinnedExe(w.Exe) && !OnAside(w) && _host.SetPinned(w.Key, true)) result.Add(w with { Pinned = true });
                else result.Add(w);
            }
            windows = result;
        }
        _windowsCache = windows;
        _windowsAt = _now();
        return windows;
    }

    private void Invalidate() => _windowsCache = null;

    /// <summary>只同步桌面（不列窗口），给频繁调用的查询用。</summary>
    /// <param name="names">也采用用户在任务视图里改的名字。要逐个桌面问系统，切换时不需要，跳过。</param>
    private void ReconcileDesktops(bool names = true)
    {
        var desktops = _host.Desktops();
        var cur = _host.Current();
        bool dirty = false;

        dirty |= _data.Projects.RemoveAll(p => !Guid.TryParse(p.DesktopId, out var g) || !desktops.Contains(g)) > 0;

        var ordered = new List<Project>(desktops.Count);
        for (int i = 0; i < desktops.Count; i++)
        {
            var d = desktops[i];
            var p = _data.Projects.FirstOrDefault(x => DesktopOf(x) == d);
            string sysName = names || p is null ? SafeName(_host.GetName(d)) : "";
            if (p is null)
            {
                p = new Project
                {
                    Id = Guid.NewGuid().ToString("N")[..8],
                    Name = Unique(sysName.Length > 0 ? sysName : (i == 0 && _data.Projects.Count == 0 ? Workspace.DefaultProjectName : F($"桌面 {i + 1}")), ordered.Concat(_data.Projects)),
                    LastUsedAt = _now(),
                    DesktopId = d.ToString(),
                };
                dirty = true;
            }
            else if (sysName.Length > 0 && sysName != p.Name && FindByName(sysName) is null && ordered.All(o => o.Name != sysName))
            {
                p.Name = sysName; // 用户在任务视图里改了名
                dirty = true;
            }
            ordered.Add(p);
        }
        if (!ordered.SequenceEqual(_data.Projects)) dirty = true;
        _data.Projects = ordered;

        var curP = ordered.First(p => DesktopOf(p) == cur);
        if (_data.CurrentProjectId != curP.Id)
        {
            int from = ordered.FindIndex(p => p.Id == _data.CurrentProjectId) + 1;
            _data.CurrentProjectId = curP.Id; // 用户用 Win+Ctrl+←/→ 或任务视图切换过
            curP.LastUsedAt = _now();
            SwitchedOutside?.Invoke(from, ordered.IndexOf(curP) + 1, curP.LastUsedAt - _switchedAt);
            if (!dirty) SaveSoon();
        }
        if (dirty) Save();
    }

    private IEnumerable<DesktopWindow> WindowsOn(IReadOnlyList<DesktopWindow> windows, Guid desktop) =>
        windows.Where(w => w.Desktop == desktop && !w.Pinned && !IsPinnedExe(w.Exe));

    private bool IsPinnedExe(string exe) => _data.AlwaysVisibleExes.Contains(exe, StringComparer.OrdinalIgnoreCase);

    private static Guid DesktopOf(Project p) => Guid.TryParse(p.DesktopId, out var g) ? g : Guid.Empty;

    private Project CreateLocked(string name)
    {
        name = ValidateName(name, except: null);
        var d = _host.Create();
        _host.SetName(d, name);
        var p = new Project { Id = Guid.NewGuid().ToString("N")[..8], Name = name, LastUsedAt = _now(), DesktopId = d.ToString() };
        _data.Projects.Add(p); // Windows 把新桌面排在最后，顺序一致
        Save();
        return p;
    }

    private Project ById(string id) =>
        _data.Projects.FirstOrDefault(p => p.Id == id) ?? throw new WorkspaceException(T("这个桌面已经不存在了（可能在任务视图里被关掉了）。"));

    private Project? FindByName(string name) =>
        _data.Projects.FirstOrDefault(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    private string ValidateName(string name, Project? except)
    {
        name = name.Trim();
        if (name.Length == 0) throw new WorkspaceException(T("桌面名不能为空。"));
        if (name.Length > 60) throw new WorkspaceException(T("桌面名太长了，最多 60 个字。"));
        var same = FindByName(name);
        if (same is not null && same != except) throw new WorkspaceException(F($"已经有叫「{same.Name}」的桌面了。"));
        return name;
    }

    private static string SafeName(string? name)
    {
        name = (name ?? "").Trim();
        return name.Length > 60 ? name[..60] : name;
    }

    private static string Unique(string name, IEnumerable<Project> taken)
    {
        string n = name;
        for (int i = 2; taken.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase)); i++) n = $"{name} ({i})";
        return n;
    }

    /// <summary>马上写盘。在 <see cref="_gate"/> 里调用。</summary>
    private void Save() => Write(Copy(_data), ++_version);

    /// <summary>稍后在后台写盘，连着多次只写最后的样子。在 <see cref="_gate"/> 里调用。</summary>
    private void SaveSoon()
    {
        if (_saveQueued) return;
        _saveQueued = true;
        _background(() =>
        {
            ProjectsFile data;
            long version;
            lock (_gate)
            {
                _saveQueued = false;
                data = Copy(_data);
                version = ++_version;
            }
            try
            {
                Write(data, version); // 不占着 _gate，写盘时照样能切换
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // 只少记了一次「最近使用」，下次保存会补上。
            }
        });
    }

    /// <summary>后台那次写得慢时，不能用旧数据盖掉后来写的。</summary>
    private void Write(ProjectsFile data, long version)
    {
        lock (_writeGate)
        {
            if (version < _written) return;
            _store.Save(data);
            _written = version;
        }
    }

    private static ProjectsFile Copy(ProjectsFile data) =>
        System.Text.Json.JsonSerializer.Deserialize<ProjectsFile>(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(data))!;
}
