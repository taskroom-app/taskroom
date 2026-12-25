namespace TaskRoom.Core;

public sealed record SwitchResult(
    string ProjectName,
    string Note,
    int Shown,
    int Hidden,
    IReadOnlyList<WindowKey> FailedToHide,
    IReadOnlyList<WindowKey> FailedToShow)
{
    /// <summary>切完那一刻的项目顺序和位置，给提示用，不用再查一遍。藏窗口模式下为 null。</summary>
    public ProjectOrder? Order { get; init; }
}

/// <summary>批量归类的结果。<paramref name="Skipped"/>：已经关掉、常显或不归 TaskRoom 管的窗口。</summary>
public sealed record MoveResult(string ProjectName, int Moved, int Hidden, int Skipped, IReadOnlyList<WindowKey> FailedToHide);

public sealed record ProjectView(string Id, string Name, string Note, int WindowCount, bool IsCurrent, DateTimeOffset LastUsedAt);

public sealed class WorkspaceException(string message) : Exception(message);

/// <summary>
/// 藏窗口方式：项目和窗口归属的全部逻辑。程序里没有用到（见 <see cref="IProjectSpace"/>），单元测试用它核对两种方式的行为一致。
/// 线程安全：所有公开方法串行执行（切换锁）。
/// 窗口归属会保存：TaskRoom 重启后，还开着的窗口（句柄、进程 ID、启动时间都对得上）回到原来的项目；
/// 对不上的窗口归入当前项目。
/// </summary>
public sealed class Workspace : IProjectSpace
{
    public bool UsesDesktops => false;

    public static string DefaultProjectName => T("默认");

    private readonly IWindowHost _host;
    private readonly IProjectStore _store;
    private readonly Func<DateTimeOffset> _now;
    private readonly Lock _gate = new();
    private readonly ProjectsFile _data;
    private readonly Dictionary<WindowKey, string> _owner = new();
    private readonly Dictionary<string, WindowKey> _lastActive = new();
    private readonly Dictionary<WindowKey, string> _exeOf = new();
    /// <summary>切换项目时成功藏起的窗口。它们如果自己又出现了（例如再次启动 Windows Terminal 会把新标签页加进被藏的窗口），说明用户在当前项目里用到了它。</summary>
    private readonly HashSet<WindowKey> _hiddenByUs = new();

    public Workspace(IWindowHost host, IProjectStore store, Func<DateTimeOffset>? now = null)
    {
        _host = host;
        _store = store;
        _now = now ?? (() => DateTimeOffset.Now);
        _data = store.Load(out string? problem) ?? new ProjectsFile();
        LoadProblem = problem;

        if (_data.Projects.Count == 0)
            _data.Projects.Add(NewProject(DefaultProjectName));
        if (_data.Projects.All(p => p.Id != _data.CurrentProjectId))
            _data.CurrentProjectId = _data.Projects.OrderByDescending(p => p.LastUsedAt).First().Id;
        foreach (var w in _data.Windows)
        {
            var key = new WindowKey(w.Hwnd, w.Pid, w.ProcessStartTime);
            if (_data.Projects.Any(p => p.Id == w.ProjectId) && _host.Exists(key))
                _owner[key] = w.ProjectId;
        }
        Save();
    }

    /// <summary>projects.json 读取失败时的说明；为 null 表示正常。</summary>
    public string? LoadProblem { get; }

    public string CurrentProjectId { get { lock (_gate) return _data.CurrentProjectId; } }
    public string CurrentProjectName { get { lock (_gate) return Current.Name; } }

    private Project Current => _data.Projects.First(p => p.Id == _data.CurrentProjectId);

    // ---------------- 查询 ----------------

    /// <summary>所有项目，最近用过的在前。</summary>
    public IReadOnlyList<ProjectView> ListProjects()
    {
        lock (_gate)
        {
            Sync();
            return _data.Projects
                .OrderByDescending(p => p.Id == _data.CurrentProjectId)
                .ThenByDescending(p => p.LastUsedAt)
                .Select(View)
                .ToList();
        }
    }

    /// <summary>按名字搜索：名字开头匹配的在前，其次是包含；同类里最近用过的在前。</summary>
    public static IReadOnlyList<ProjectView> Filter(IReadOnlyList<ProjectView> all, string query)
    {
        query = query.Trim();
        if (query.Length == 0) return all;
        return all
            .Select(p => (p, rank: p.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0
                : p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ? 1 : 2))
            .Where(x => x.rank < 2)
            .OrderBy(x => x.rank)
            .ThenByDescending(x => x.p.LastUsedAt)
            .Select(x => x.p)
            .ToList();
    }

    public string? FindIdByName(string name)
    {
        lock (_gate) return FindByName(name)?.Id;
    }

    /// <summary>某个窗口属于哪个项目；不归 TaskRoom 管时返回 null。</summary>
    public bool IsAlwaysVisible(string exe)
    {
        lock (_gate) return _data.AlwaysVisibleExes.Contains(exe, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> AlwaysVisibleExes
    {
        get { lock (_gate) return _data.AlwaysVisibleExes.ToList(); }
    }

    public string? ProjectOf(WindowKey key)
    {
        lock (_gate)
        {
            Sync();
            return _owner.TryGetValue(key, out var id) ? id : null;
        }
    }

    // ---------------- 切换 ----------------

    /// <summary>
    /// 切换到目标项目。顺序：先显示目标项目的窗口，再隐藏其他窗口。
    /// 这样中途出错时，屏幕上的窗口只会偏多，不会偏少。
    /// </summary>
    public SwitchResult SwitchTo(string projectId)
    {
        lock (_gate) return SwitchToLocked(projectId);
    }

    public SwitchResult CreateAndSwitch(string name)
    {
        lock (_gate) return SwitchToLocked(Create(name).Id);
    }

    private SwitchResult SwitchToLocked(string projectId)
    {
        {
            var target = ById(projectId);
            var visible = Sync();

            // 记下离开的项目里最后用的窗口，切回来时激活它。
            if (_host.Foreground() is { } fg && _owner.TryGetValue(fg, out var fgOwner))
                _lastActive[fgOwner] = fg;

            var toShow = _owner.Where(kv => kv.Value == target.Id && !_host.IsVisible(kv.Key)).Select(kv => kv.Key).ToList();
            // 隐藏所有可见、但不属于目标项目的窗口（包括上次没藏成功的）。
            // 「所有项目都显示」的程序不在 _owner 里，不会被藏。
            var toHide = visible.Where(w => _owner.TryGetValue(w.Key, out var o) && o != target.Id).Select(w => w.Key).ToList();

            var shown = toShow.Count > 0 ? _host.Show(toShow) : [];
            var hidden = toHide.Count > 0 ? _host.Hide(toHide) : [];
            _hiddenByUs.ExceptWith(shown);
            _hiddenByUs.UnionWith(hidden);

            _data.CurrentProjectId = target.Id;
            target.LastUsedAt = _now();
            Save();

            ActivateBest(target.Id);

            return new SwitchResult(
                target.Name, target.Note, shown.Count, hidden.Count,
                toHide.Except(hidden).ToList(),
                toShow.Except(shown).ToList());
        }
    }

    /// <summary>
    /// 按项目的固定顺序（新建的排在最后，像 Windows 的多个桌面）往前（负）或往后（正）切几个，首尾相接。
    /// 只有一个项目时返回 null。
    /// </summary>
    public SwitchResult? SwitchAdjacent(int steps)
    {
        lock (_gate)
        {
            if (_data.Projects.Count < 2) return null;
            int i = _data.Projects.FindIndex(p => p.Id == _data.CurrentProjectId);
            int n = _data.Projects.Count;
            int next = ((i + steps) % n + n) % n;
            return SwitchToLocked(_data.Projects[next].Id);
        }
    }

    public string? AdjacentProjectId(int direction)
    {
        lock (_gate)
        {
            int n = _data.Projects.Count;
            if (n < 2) return null;
            int i = _data.Projects.FindIndex(p => p.Id == _data.CurrentProjectId);
            return _data.Projects[((i + (direction < 0 ? -1 : 1)) % n + n) % n].Id;
        }
    }

    public SwitchResult? SwitchBack()
    {
        lock (_gate) return ProjectExtras.LastUsedOther(_data) is { } p ? SwitchToLocked(p.Id) : null;
    }

    public string? BackProjectId
    {
        get { lock (_gate) return ProjectExtras.LastUsedOther(_data)?.Id; }
    }

    public SwitchResult? SwitchToNumber(int number)
    {
        lock (_gate) return number >= 1 && number <= _data.Projects.Count ? SwitchToLocked(_data.Projects[number - 1].Id) : null;
    }

    public ProjectOrder Order()
    {
        lock (_gate) return ProjectExtras.Order(_data);
    }

    /// <summary>项目的固定顺序（上一个/下一个快捷键按这个顺序走）。</summary>
    public IReadOnlyList<string> ProjectNamesInOrder
    {
        get { lock (_gate) return _data.Projects.Select(p => p.Name).ToList(); }
    }

    // ---------------- 项目管理 ----------------

    public string CreateProject(string name)
    {
        lock (_gate) return Create(name).Id;
    }

    public void Rename(string projectId, string newName)
    {
        lock (_gate)
        {
            var p = ById(projectId);
            newName = ValidateName(newName, except: p);
            p.Name = newName;
            Save();
        }
    }

    public void SetNote(string projectId, string note)
    {
        lock (_gate)
        {
            note = note.Trim();
            if (note.Length > 300) throw new WorkspaceException(T("留言最多 300 个字。"));
            ById(projectId).Note = note;
            Save();
        }
    }

    /// <summary>
    /// 删除项目。它的窗口先全部显示出来，再归入当前项目，绝不关闭窗口。不能删除当前项目。
    /// 返回移入当前项目的窗口数。
    /// </summary>
    public int Delete(string projectId)
    {
        lock (_gate)
        {
            var p = ById(projectId);
            if (p.Id == _data.CurrentProjectId)
                throw new WorkspaceException(T("不能删除当前桌面。先切到别的桌面，再删除它。"));
            Sync();
            var windows = _owner.Where(kv => kv.Value == p.Id).Select(kv => kv.Key).ToList();
            var hiddenOnes = windows.Where(k => !_host.IsVisible(k)).ToList();
            if (hiddenOnes.Count > 0) _hiddenByUs.ExceptWith(_host.Show(hiddenOnes));
            foreach (var k in windows) _owner[k] = _data.CurrentProjectId;
            _lastActive.Remove(p.Id);
            _data.Projects.Remove(p);
            Save();
            return windows.Count;
        }
    }

    /// <summary>
    /// 把窗口移到另一个项目。目标不是当前项目时，窗口随即藏起。
    /// 返回 false 表示窗口没藏成功，它仍然可见（归属已经改了，下次切换时会再藏）。
    /// </summary>
    public bool MoveWindow(WindowKey key, string projectId)
    {
        lock (_gate)
        {
            var target = ById(projectId);
            Sync();
            if (_exeOf.TryGetValue(key, out var exe) && _data.AlwaysVisibleExes.Contains(exe, StringComparer.OrdinalIgnoreCase))
                throw new WorkspaceException(F($"{exe} 设成了在所有桌面都显示，先取消常显再移动它。"));
            if (!_owner.ContainsKey(key))
                throw new WorkspaceException(T("这个窗口不归 TaskRoom Free 管（例如桌面、任务栏或弹窗）。"));
            _owner[key] = target.Id;
            if (target.Id == _data.CurrentProjectId) return true;
            if (_lastActive.TryGetValue(_data.CurrentProjectId, out var la) && la == key)
                _lastActive.Remove(_data.CurrentProjectId);
            _lastActive[target.Id] = key;
            bool ok = _host.Hide([key]).Contains(key);
            if (ok) _hiddenByUs.Add(key);
            return ok;
        }
    }

    /// <summary>当前项目里现在可见的窗口，按 Z 顺序从上到下。用来挑选窗口归到别的项目。</summary>
    public IReadOnlyList<ManagedWindow> CurrentProjectWindows()
    {
        lock (_gate)
        {
            var visible = Sync();
            return visible.Where(w => _owner.TryGetValue(w.Key, out var o) && o == _data.CurrentProjectId).ToList();
        }
    }

    /// <summary>
    /// 把一批窗口归到某个项目（例如从「默认」里挑出几个组成新项目）。
    /// 先改归属并保存，再一次性藏起（目标不是当前项目时）；没藏成功的保持可见，下次切换再试。
    /// </summary>
    public MoveResult MoveWindows(IReadOnlyCollection<WindowKey> keys, string projectId)
    {
        lock (_gate)
        {
            var target = ById(projectId);
            Sync();
            var moving = keys.Distinct()
                .Where(k => _owner.ContainsKey(k) && _host.Exists(k))
                .Where(k => !(_exeOf.TryGetValue(k, out var exe) && _data.AlwaysVisibleExes.Contains(exe, StringComparer.OrdinalIgnoreCase)))
                .ToList();
            foreach (var k in moving) _owner[k] = target.Id;
            Save();

            var hidden = new List<WindowKey>();
            var toHide = new List<WindowKey>();
            if (target.Id != _data.CurrentProjectId && moving.Count > 0)
            {
                if (_lastActive.TryGetValue(_data.CurrentProjectId, out var la) && moving.Contains(la))
                    _lastActive.Remove(_data.CurrentProjectId);
                _lastActive[target.Id] = moving[0];
                toHide = moving.Where(_host.IsVisible).ToList();
                if (toHide.Count > 0) hidden = _host.Hide(toHide).ToList();
                _hiddenByUs.UnionWith(hidden);
            }
            return new MoveResult(target.Name, moving.Count, hidden.Count, keys.Distinct().Count() - moving.Count, toHide.Except(hidden).ToList());
        }
    }

    /// <summary>
    /// 切换某个程序是否「在所有项目都显示」。设为常显时，它被藏起的窗口会显示出来，以后切换项目都不再藏它。
    /// 取消常显时，它的窗口归入当前项目。返回切换后的状态。
    /// </summary>
    public bool ToggleAlwaysVisible(string exe)
    {
        lock (_gate)
        {
            Sync();
            var list = _data.AlwaysVisibleExes;
            int i = list.FindIndex(e => e.Equals(exe, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                list.RemoveAt(i);
                Save();
                Sync(); // 它的窗口现在归入当前项目
                return false;
            }
            list.Add(exe);
            var mine = _exeOf.Where(kv => kv.Value.Equals(exe, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList();
            var hidden = mine.Where(k => _owner.ContainsKey(k) && !_host.IsVisible(k)).ToList();
            if (hidden.Count > 0) _hiddenByUs.ExceptWith(_host.Show(hidden));
            foreach (var k in mine) _owner.Remove(k);
            Save();
            return true;
        }
    }

    // ---------------- 收起窗口 ----------------

    /// <summary>收起来的窗口归在这个名下。它不是项目，所以切到哪里都不会显示它们。</summary>
    private const string AsideOwner = "aside";

    public bool IsAside(string projectId) => projectId == AsideOwner;

    public IReadOnlyList<SpaceWindow> AllWindows()
    {
        lock (_gate)
        {
            var visible = Sync();
            var all = visible.Select(w => (w.Key, w.Exe, w.Title))
                .Concat(_owner.Keys.Except(visible.Select(w => w.Key)).Select(k => (Key: k, Exe: _exeOf.GetValueOrDefault(k, ""), Title: "")));
            return all.Select(w =>
            {
                string? owner = _owner.GetValueOrDefault(w.Key);
                bool aside = owner == AsideOwner;
                return new SpaceWindow(w.Key, w.Exe, w.Title, owner, !aside && (owner is null || owner == _data.CurrentProjectId), aside);
            }).ToList();
        }
    }

    public IReadOnlyCollection<WindowKey> PutAside(IReadOnlyCollection<WindowKey> keys)
    {
        lock (_gate)
        {
            var visible = Sync().Select(w => w.Key).ToHashSet();
            var todo = keys.Where(k => visible.Contains(k) || _owner.ContainsKey(k)).ToList();
            var before = todo.ToDictionary(k => k, k => _owner.GetValueOrDefault(k));
            foreach (var k in todo) _owner[k] = AsideOwner;
            var toHide = todo.Where(visible.Contains).ToList();
            var hidden = toHide.Count > 0 ? _host.Hide(toHide) : [];
            _hiddenByUs.UnionWith(hidden);
            var failed = toHide.Except(hidden).ToList();
            foreach (var k in failed) // 没藏起来的还在屏幕上，算原来的
            {
                if (before[k] is { } o) _owner[k] = o;
                else _owner.Remove(k);
            }
            foreach (var (pid, k) in _lastActive.ToList())
                if (_owner.GetValueOrDefault(k) == AsideOwner) _lastActive.Remove(pid);
            Save();
            return todo.Except(failed).ToList();
        }
    }

    public IReadOnlyCollection<WindowKey> TakeBack(IReadOnlyCollection<(WindowKey Key, string? ProjectId)> windows)
    {
        lock (_gate)
        {
            // 刚启动时窗口都已经放回屏幕上、还没有归属，也按原来的桌面归回去。
            var back = windows.Where(w => _host.Exists(w.Key) && _owner.GetValueOrDefault(w.Key, AsideOwner) == AsideOwner).ToList();
            var show = new List<WindowKey>();
            foreach (var (k, project) in back)
            {
                if (project is null) _owner.Remove(k);
                else _owner[k] = _data.Projects.Any(p => p.Id == project) ? project : _data.CurrentProjectId;
                if ((project is null || _owner[k] == _data.CurrentProjectId) && !_host.IsVisible(k)) show.Add(k);
            }
            if (show.Count > 0) _hiddenByUs.ExceptWith(_host.Show(show));
            Save();
            return back.Select(w => w.Key).ToList();
        }
    }

    public void CloseAside()
    {
        lock (_gate)
        {
            // 没有记下原来在哪里的，归到当前项目。
            var left = _owner.Where(kv => kv.Value == AsideOwner).Select(kv => (kv.Key, (string?)_data.CurrentProjectId)).ToList();
            if (left.Count > 0) TakeBack(left);
        }
    }

    // ---------------- 安全 ----------------

    /// <summary>
    /// 急救：显示所有被藏的窗口。窗口归属保留不变，所以下次切换项目时会自动重新整理。
    /// </summary>
    public int Rescue()
    {
        lock (_gate)
        {
            _hiddenByUs.Clear(); // 急救放回的窗口保留原来的归属
            return _host.ShowAllHidden();
        }
    }

    // ---------------- 内部 ----------------

    /// <summary>
    /// 整理窗口归属：新出现的窗口归入当前项目；已经关掉（或句柄被复用）的窗口删除归属。
    /// 返回当前可见的可管理窗口。
    /// </summary>
    private IReadOnlyList<ManagedWindow> Sync()
    {
        var visible = _host.ListVisible();
        foreach (var w in visible)
        {
            _exeOf[w.Key] = w.Exe;
            bool reappeared = _hiddenByUs.Remove(w.Key);
            if (_data.AlwaysVisibleExes.Contains(w.Exe, StringComparer.OrdinalIgnoreCase)) continue;
            if (reappeared) _owner[w.Key] = _data.CurrentProjectId; // 程序自己把它显示出来了：归入当前项目
            else _owner.TryAdd(w.Key, _data.CurrentProjectId);
        }

        var visibleKeys = visible.Select(w => w.Key).ToHashSet();
        foreach (var k in _owner.Keys.Where(k => !visibleKeys.Contains(k) && !_host.Exists(k)).ToList())
            _owner.Remove(k);
        _hiddenByUs.RemoveWhere(k => !_owner.ContainsKey(k));
        foreach (var k in _exeOf.Keys.Where(k => !_owner.ContainsKey(k) && !visibleKeys.Contains(k)).ToList())
            _exeOf.Remove(k);
        foreach (var (pid, k) in _lastActive.ToList())
            if (!_owner.ContainsKey(k)) _lastActive.Remove(pid);
        return visible;
    }

    private void ActivateBest(string projectId)
    {
        if (_lastActive.TryGetValue(projectId, out var last) && _host.IsVisible(last))
        {
            var w = _host.ListVisible().FirstOrDefault(v => v.Key == last);
            if (w is not null && !w.Minimized)
            {
                _host.Activate(last);
                return;
            }
        }
        // 否则激活该项目最上层的非最小化窗口。
        var top = _host.ListVisible().FirstOrDefault(v => !v.Minimized && _owner.GetValueOrDefault(v.Key) == projectId);
        if (top is not null) _host.Activate(top.Key);
    }

    private ProjectView View(Project p) =>
        new(p.Id, p.Name, p.Note, _owner.Count(kv => kv.Value == p.Id), p.Id == _data.CurrentProjectId, p.LastUsedAt);

    private Project ById(string id) =>
        _data.Projects.FirstOrDefault(p => p.Id == id) ?? throw new WorkspaceException(T("这个桌面已经不存在了。"));

    private Project? FindByName(string name) =>
        _data.Projects.FirstOrDefault(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    private Project Create(string name)
    {
        var p = NewProject(ValidateName(name, except: null));
        _data.Projects.Add(p);
        Save();
        return p;
    }

    private Project NewProject(string name) =>
        new() { Id = Guid.NewGuid().ToString("N")[..8], Name = name, LastUsedAt = _now() };

    private string ValidateName(string name, Project? except)
    {
        name = name.Trim();
        if (name.Length == 0) throw new WorkspaceException(T("桌面名不能为空。"));
        if (name.Length > 60) throw new WorkspaceException(T("桌面名太长了，最多 60 个字。"));
        var same = FindByName(name);
        if (same is not null && same != except) throw new WorkspaceException(F($"已经有叫「{same.Name}」的桌面了。"));
        return name;
    }

    private void Save()
    {
        _data.Windows = _owner.Select(kv => new WindowOwnership(kv.Key.Hwnd, kv.Key.Pid, kv.Key.ProcessStartTime, kv.Value)).ToList();
        _store.Save(_data);
    }
}
