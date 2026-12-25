using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using TaskRoom.Core;
using TaskRoom.Win32;
using Forms = System.Windows.Forms;

namespace TaskRoom.App;

/// <summary>把托盘、快捷键、切换框和 Workspace 连起来。所有窗口操作在后台线程执行，界面不会卡住。</summary>
internal sealed partial class AppController : ISwitcherActions, IDisposable
{
    private readonly string _dataDir;
    private readonly OperationLog _log;
    private readonly WindowHider _hider;
    private readonly Win32WindowHost _host;
    private readonly IProjectSpace _ws;
    private readonly Dispatcher _ui;
    private readonly Toast _toast = new();
    private readonly SwitcherWindow _switcher = new();
    private readonly HotkeyManager _hotkeys = new();
    private readonly Forms.NotifyIcon _tray = new();
    private readonly Forms.ToolStripMenuItem _currentItem = new() { Enabled = false };
    private readonly Forms.ToolStripMenuItem _switchItem = new();
    private readonly Forms.ToolStripMenuItem _prevItem = new();
    private readonly Forms.ToolStripMenuItem _nextItem = new();
    private readonly Forms.ToolStripMenuItem _backItem = new();
    private readonly Forms.ToolStripMenuItem _undoItem = new();
    private readonly Forms.ToolStripMenuItem _privateItem = new();
    private readonly Forms.ToolStripMenuItem _shareItem = new();
    private readonly Forms.ToolStripMenuItem _badgeItem = new();
    private readonly Forms.ToolStripMenuItem _keysCardItem = new();
    private readonly LanguageMenu _languageMenu;
    private readonly Forms.ToolStripMenuItem _rescueItem = new();
    private readonly Forms.ToolStripMenuItem _autostartItem = new();
    /// <summary>文字固定的菜单项，换语言时一起换。</summary>
    private readonly List<(Forms.ToolStripItem Item, Func<string> Text)> _trayTexts = new();

    private readonly MoveHistory _moves;
    /// <summary>连按上一个/下一个时，按顺序一个个执行，提示也按顺序出现。</summary>
    private readonly object _adjacentGate = new();
    private WindowKey? _foregroundAtOpen;
    private bool _exiting;

    public AppController(string dataDir, OperationLog log, WindowHider hider, Win32WindowHost host, IProjectSpace ws, VirtualDesktopApi? desktops = null)
    {
        DesktopFollow.Api = desktops;
        _dataDir = dataDir;
        _log = log;
        _hider = hider;
        _host = host;
        _ws = ws;
        _moves = new MoveHistory(ws);
        _aside = new AsideKeeper(ws, dataDir);
        _muter = new AppMuter(dataDir, log);
        _notes = new AppNotes(dataDir);
        _ui = Dispatcher.CurrentDispatcher;
        _numbers = new NumberKeys(
            (set, n) => NumberKey(set, n) is var k && KeyboardKeys.Types(k.Modifiers, k.VirtualKey),
            (set, n) => _hotkeys.TryRegister(NumberKey(set, n), () => SwitchToNumber(n)),
            (set, n) => _hotkeys.Unregister(NumberKey(set, n)));
        _badgeHold = new CtrlShiftHold(OnBadgeHold, OnBadgeHoldTakenBack);
        _badge.Refreshed += UpdateKeysCard;
        _toast.Avoid = () => _keysCard?.Area;
        _languageMenu = new LanguageMenu(_currentItem.Font, code => _ui.BeginInvoke(() => PickLanguage(code)));
        // 用来查「刚才怎么突然切走了」：只记按键名和第几个桌面，不记项目名和窗口标题。
        _hotkeys.Pressed = k => _log.Write($"key: {k.Text}");
        if (ws is DesktopSpace ds) ds.SwitchedOutside = (from, to, after) =>
            _log.Write($"desktop: {from} -> {to}, not by TaskRoom" + (after is { TotalSeconds: < 3 } t ? $" ({t.TotalMilliseconds:F0} ms after a TaskRoom switch)" : ""));
        BuildTray();
        foreach (var w in new Window[] { _toast, _switcher, _badge }) UiText.Apply(w);
    }

    public string SwitcherKeyText => _switcherKey?.Label ?? T("（未设置）");
    public string RescueKeyText => _rescueKey?.Label ?? T("托盘菜单里的「急救」");
    public string AdjacentKeysText => _prevKey is null && _nextKey is null
        ? T("（未设置）")
        : $"{_prevKey?.Label ?? T("（未设置）")} / {_nextKey?.Label ?? T("（未设置）")}";
    public string CarryKeysText => _carryPrevKey is null && _carryNextKey is null
        ? T("（没有快捷键）")
        : $"{_carryPrevKey?.Label ?? T("（未设置）")} / {_carryNextKey?.Label ?? T("（未设置）")}";

    public string SendKeyText => _sendKey?.Label ?? T("（没有快捷键）");

    // ---------------- 启动 ----------------

    /// <param name="atLogon">开机自动启动时为 true：没有问题就只简短提示一下。</param>
    public void ShowWelcome(int recovered, List<string> problems, bool atLogon = false)
    {
        // 只说一个键：一次列五六个，一个也记不住。其他的在托盘菜单、设置和切换框的 F1 里都能看到。
        string body = _ws.Order().Projects.Count > 1 && _backKey is { } back ? F($"按 {back.Label} 在两个桌面之间来回切。")
            : _switcherKey is { } k ? F($"按 {k.Label} 新建或切换桌面。") : T("点任务栏右下角的托盘图标切换桌面。");
        var detail = new List<string> { F($"当前桌面：{_ws.CurrentProjectName}") };
        if (!_ws.UsesDesktops) detail.Add(T("方式：藏窗口（切换桌面时藏起别的桌面的窗口）"));
        if (recovered > 0) detail.Insert(0, F($"上次有 {recovered} 个窗口没有放回，已全部恢复。"));
        if (_ws.LoadProblem is not null) detail.Add(F($"桌面数据读取失败，已从空白开始（坏文件已改名保留）。{_ws.LoadProblem}"));
        detail.AddRange(problems);
        bool warn = problems.Count > 0 || _ws.LoadProblem is not null;
        if (GuidePending && !atLogon)
        {
            _ui.BeginInvoke(OpenGuide);
            if (!warn) return; // 引导里都会说到
        }
        _toast.Show(T("TaskRoom Free 已启动"), body, string.Join("\n", detail), warn ? Toast.Kind.Warning : Toast.Kind.Info, warn ? 10 : atLogon ? 3 : 5);
    }

    public const string ResumeArgument = "--resume";

    public bool UsesDesktops => _ws.UsesDesktops;

    /// <summary>重启后回到退出前的项目：等于再切换一次当前项目。</summary>
    public void Resume(int recovered, List<string> problems)
    {
        Run(() =>
        {
            var r = TimedSwitch(() => _ws.SwitchTo(_ws.CurrentProjectId));
            return () =>
            {
                var detail = new List<string>();
                if (recovered > 0) detail.Add(F($"上次有 {recovered} 个窗口没有放回，已全部恢复。"));
                detail.AddRange(SwitchDetail(r));
                detail.AddRange(problems);
                bool warn = problems.Count + r.FailedToHide.Count + r.FailedToShow.Count > 0;
                string body = _ws.UsesDesktops ? F($"当前桌面：「{r.ProjectName}」。") : F($"回到「{r.ProjectName}」，其他桌面的窗口已重新藏起。");
                if (r.Note.Length > 0) body += F($"\n上次停在：{r.Note}");
                _toast.Show(T("TaskRoom Free 已重启"), body, string.Join("\n", detail), warn ? Toast.Kind.Warning : Toast.Kind.Info, warn ? 8 : 3);
                RefreshState();
            };
        });
    }

    // ---------------- 切换框 ----------------

    public void OpenSwitcher()
    {
        if (_exiting) return;
        if (_switcher.IsVisible)
        {
            _switcher.Close(); // 再按一次快捷键 = 关闭
            return;
        }
        _log.Write("switcher: open");
        _foregroundAtOpen = _host.Foreground();
        ForegroundInfo? fgInfo = null;
        if (_foregroundAtOpen is { } fg)
        {
            var s = WindowApi.Snapshot((IntPtr)fg.Hwnd);
            string title = s.Title.Length > 40 ? s.Title[..39] + "…" : s.Title;
            string exeShort = Path.GetFileNameWithoutExtension(s.ExeName);
            bool pinned = _ws.IsAlwaysVisible(s.ExeName);
            string where = pinned ? T("在所有桌面都显示") : F($"在「{(_ws.ProjectOf(fg) is { } pid ? NameOf(pid) : _ws.CurrentProjectName)}」");
            fgInfo = new ForegroundInfo(F($"{title}（{exeShort}，{where}）"), s.ExeName, exeShort, pinned);
        }
        _switcher.Open(this, fgInfo, RescueKeyText, ShortcutsHint);
    }

    /// <summary>切换框按 F1 后列出的：不打开切换框也能用的快捷键。</summary>
    private List<KeyHint> ShortcutsHint
    {
        get
        {
            var keys = new List<KeyHint>();
            if (_backKey is { } b) keys.Add(new(b.Label, T("来回切")));
            if (_prevKey is not null && _nextKey is not null) keys.Add(new(AdjacentKeysText, T("上一个/下一个")));
            if (NumberKeysText.Length > 0) keys.Add(new(NumberKeysText, T("按编号跳")));
            if (_sendKey is { } s) keys.Add(new(s.Label, T("只挪窗口")));
            if (_carryPrevKey is not null && _carryNextKey is not null) keys.Add(new(CarryKeysText, T("带窗口过去")));
            if (_undoKey is { } u) keys.Add(new(u.Label, T("撤销挪窗口")));
            if (KeyOf("private") is { } x) keys.Add(new(x.Label, T("一键收起")));
            if (KeyOf("share") is { } c) keys.Add(new(c.Label, T("清场")));
            if (KeyOf("note") is { } m) keys.Add(new(m.Label, T("便签")));
            if (BadgeByHold) keys.Add(new(T("长按 Ctrl+Shift"), T("角标")));
            return keys;
        }
    }

    public IReadOnlyList<ProjectView> ListProjects() => _ws.ListProjects();

    public int NumberOf(string projectId) => (_order?.Projects.ToList().FindIndex(p => p.Id == projectId) ?? -1) + 1;

    public void Switch(string projectId) => RunSwitch(() => _ws.SwitchTo(projectId));

    public void CreateAndSwitch(string name) => RunSwitch(() => _ws.CreateAndSwitch(name), created: true);

    public void MoveForegroundWindow(string? projectId, string? newProjectName)
    {
        if (_foregroundAtOpen is not { } key) return;
        Run(() =>
        {
            string target = projectId ?? _ws.CreateProject(newProjectName!);
            bool hidden = _moves.MoveOne(key, target);
            string name = NameOf(target);
            return () =>
            {
                if (hidden) _toast.Show(F($"已把窗口移到「{name}」"), Say(T("切到那个桌面时它会出现。"), UndoHint));
                else _toast.Show(F($"窗口已归入「{name}」"), T("但它暂时没能藏起来，下次切换桌面时会再试。"), kind: Toast.Kind.Warning);
                RefreshState();
            };
        });
    }

    public WindowKey? ForegroundAtOpen => _foregroundAtOpen;

    public IReadOnlyList<ManagedWindow> CurrentProjectWindows() => _ws.CurrentProjectWindows();

    /// <summary>切换框里挑好的窗口归到某个项目；projectId 为 null 时按 newName 新建（同名已存在就并进去）。</summary>
    public string? MoveWindows(IReadOnlyList<WindowKey> keys, string? projectId, string? newName, out string message)
    {
        message = "";
        try
        {
            bool created = false;
            string target = projectId ?? _ws.FindIdByName(newName!) ?? Create(newName!, out created);
            var r = _moves.Move(keys, target);
            _log.Write($"move-windows: moved={r.Moved} hidden={r.Hidden} skipped={r.Skipped} failHide={r.FailedToHide.Count}");
            var parts = new List<string> { created ? F($"已把 {r.Moved} 个窗口挪到新桌面「{r.ProjectName}」。") : F($"已把 {r.Moved} 个窗口挪到「{r.ProjectName}」。") };
            if (r.Skipped > 0) parts.Add(F($"{r.Skipped} 个跳过了（已关闭或设成了在所有桌面都显示）。"));
            if (r.FailedToHide.Count > 0) parts.Add(_ws.UsesDesktops
                ? F($"{r.FailedToHide.Count} 个 Windows 不让挪，留在了原来的桌面。")
                : F($"{r.FailedToHide.Count} 个暂时没藏起来，下次切换桌面时会再试。"));
            message = Say(parts);
            RefreshState();
            return null;
        }
        catch (Exception e) when (e is WorkspaceException or HiddenStoreUnreadableException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            _log.Write($"move-windows failed: {e.GetType().Name}");
            return e is HiddenStoreUnreadableException ? T("隐藏记录无法读取，为了不丢窗口，这次没有藏任何窗口。") : e.Message;
        }
    }

    private string Create(string name, out bool created)
    {
        created = true;
        return _ws.CreateProject(name);
    }

    public string? Rename(string projectId, string newName)
    {
        try
        {
            _ws.Rename(projectId, newName);
            RefreshState();
            return null;
        }
        catch (WorkspaceException e)
        {
            return e.Message;
        }
    }

    public string? SetNote(string projectId, string note)
    {
        try
        {
            _ws.SetNote(projectId, note);
            return null;
        }
        catch (WorkspaceException e)
        {
            return e.Message;
        }
    }

    public string ToggleAlwaysVisible(string exe)
    {
        bool on = _ws.ToggleAlwaysVisible(exe);
        _log.Write($"always-visible: {(on ? "on" : "off")}");
        string name = Path.GetFileNameWithoutExtension(exe);
        return on
            ? (_ws.UsesDesktops ? F($"「{name}」现在在所有桌面都显示。再按 Ctrl+P 取消。") : F($"「{name}」现在在所有桌面都显示，切换桌面时不再藏它。再按 Ctrl+P 取消。"))
            : F($"「{name}」不再常显，它的窗口归入当前桌面「{_ws.CurrentProjectName}」。");
    }

    public string? Delete(string projectId, out int movedWindows)
    {
        movedWindows = 0;
        try
        {
            movedWindows = _ws.Delete(projectId);
            RefreshState();
            return null;
        }
        catch (WorkspaceException e)
        {
            return e.Message;
        }
    }

    /// <summary>不打开切换框，按项目顺序切到上一个（-1）或下一个（+1）。可以从任何线程调用。</summary>
    public void SwitchAdjacent(int direction)
    {
        // 电脑卡的时候连按几下，不一个个切过去，合成一次直接到最后的位置。
        Interlocked.Add(ref _pendingSteps, direction < 0 ? -1 : 1);
        int steps = 0;
        QuickSwitch(() => _ws.SwitchAdjacent(steps), skip: () => (steps = Interlocked.Exchange(ref _pendingSteps, 0)) == 0);
    }

    private int _pendingSteps;

    /// <summary>不打开切换框的几种切换共用。action 返回 null = 没有别的项目可切；skip 返回 true = 不用切了。</summary>
    private void QuickSwitch(Func<SwitchResult?> action, Func<bool>? skip = null)
    {
        if (_exiting) return;
        _ui.BeginInvoke(() => { if (_switcher.IsVisible) _switcher.Close(); });
        Run(() =>
        {
            if (skip?.Invoke() == true) return () => { };
            var sw = Stopwatch.StartNew();
            var r = action();
            if (r is null)
                return () => _toast.Show(T("只有一个桌面"), F($"先按 {SwitcherKeyText} 输入名字新建一个桌面，再用快捷键在桌面之间切换。"), seconds: 4);
            LogSwitch(r, sw);
            string strip = ProjectStrip(r); // 连按时每条提示对应自己那一次切换
            return () => SwitchToast(r, created: false, strip);
        }, serial: _adjacentGate);
    }

    /// <summary>把当前窗口挪到上一个/下一个项目，人也跟过去（像拎着窗口换房间）。</summary>
    public void CarryAdjacent(int direction)
    {
        if (_exiting) return;
        var key = _host.Foreground(); // 在按键这一刻取，切换框打开前
        _ui.BeginInvoke(() => { if (_switcher.IsVisible) _switcher.Close(); });
        Run(() =>
        {
            var (code, title, body) = Carry(key, direction);
            if (code != 0) return () => _toast.Show(title, body, kind: code == 3 ? Toast.Kind.Info : Toast.Kind.Warning, seconds: 4);
            return () => { _toast.Show(title, body, seconds: 2); RefreshState(); };
        }, serial: _adjacentGate);
    }

    /// <returns>code：0 成功，2 挪不了，3 没东西可挪 / 只有一个项目。</returns>
    internal (int Code, string Title, string Body) Carry(WindowKey? key, int direction)
    {
        if (key is not { } k) return (3, T("没有可带走的窗口"), T("先点一下要带走的窗口，再按快捷键。"));
        string? target = _ws.AdjacentProjectId(direction);
        if (target is null) return (3, T("只有一个桌面"), F($"先按 {SwitcherKeyText} 输入名字新建一个桌面。"));
        var sw = Stopwatch.StartNew();
        var m = _moves.Move([k], target, follow: true);
        if (m.Moved == 0)
            return (2, T("这个窗口带不走"), m.Skipped > 0 ? T("它设成了在所有桌面都显示（或刚关掉）。") : T("Windows 不让挪它（可能是用管理员身份运行的程序）。"));
        var r = _ws.SwitchTo(target);
        _host.Activate(k);
        LogSwitch(r, sw);
        _log.Write($"carry: {(direction < 0 ? "prev" : "next")}");
        return (0, F($"已把窗口带到「{r.ProjectName}」"), ProjectStrip(r));
    }

    /// <summary>把当前窗口挪到上一次用的项目，人留在原地。在那边再按一次就挪回来。</summary>
    public void SendWindow()
    {
        if (_exiting) return;
        // 上一个窗口还没挪完又按：多半是电脑卡，以为没按上。不理它，不然会把下面那个窗口也挪走。
        if (Interlocked.Exchange(ref _sending, 1) == 1)
        {
            _log.Write("key: ignored, still moving");
            return;
        }
        var key = _host.Foreground(); // 在按键这一刻取
        _ui.BeginInvoke(() => { if (_switcher.IsVisible) _switcher.Close(); });
        Run(() =>
        {
            try
            {
                var (code, title, body) = Send(key);
                if (GuideCovers) return () => TellGuideSent(code, title, body);
                if (code != 0) return () => _toast.Show(title, body, kind: code == 3 ? Toast.Kind.Info : Toast.Kind.Warning, seconds: 4);
                return () => { _toast.Show(title, body, seconds: 3); RefreshState(); };
            }
            finally { Volatile.Write(ref _sending, 0); }
        }, serial: _adjacentGate);
    }

    private int _sending;

    /// <returns>code：0 成功，1 归过去了但暂时没藏起来，2 挪不了，3 没东西可挪 / 只有一个项目。</returns>
    internal (int Code, string Title, string Body) Send(WindowKey? key)
    {
        if (key is not { } k) return (3, T("没有可挪的窗口"), T("先点一下要挪的窗口，再按快捷键。"));
        if (_ws.BackProjectId is not { } target) return (3, T("只有一个桌面"), F($"先按 {SwitcherKeyText} 输入名字新建一个桌面。"));
        string window = ProgramOf(k);
        var sw = Stopwatch.StartNew();
        var m = _moves.Move([k], target);
        _log.Write($"send: {window} moved={m.Moved} skipped={m.Skipped} failed={m.FailedToHide.Count} {sw.ElapsedMilliseconds}ms");
        if (m.Moved == 0)
            return (2, F($"{window}挪不走"), m.Skipped > 0 ? T("它设成了在所有桌面都显示（或刚关掉）。") : T("Windows 不让挪它（可能是用管理员身份运行的程序）。"));
        if (m.FailedToHide.Count > 0) return (1, F($"{window}已归入「{m.ProjectName}」"), T("但它暂时没能藏起来，下次切换桌面时会再试。"));
        return (0, F($"已把{window}挪到「{m.ProjectName}」"), Say(F($"按 {_backKey?.Label ?? SwitcherKeyText} 过去看。"), UndoHint));
    }

    /// <summary>「WINWORD」这样的程序名，读不到时就叫「窗口」。不用窗口标题。</summary>
    private static string ProgramOf(WindowKey k) =>
        Path.GetFileNameWithoutExtension(ProcessInfo.GetImagePath(k.Pid) ?? "") is { Length: > 0 } exe ? F($"「{exe}」") : T("窗口");

    private string UndoHint => _undoKey is { } u ? F($"挪错了按 {u.Label}。") : "";

    /// <summary>把上一次挪的窗口挪回原来的项目。带窗口过去的，人也回来。再按一次再往前撤销一次。</summary>
    public void UndoMove()
    {
        if (_exiting) return;
        _ui.BeginInvoke(() => { if (_switcher.IsVisible) _switcher.Close(); });
        Run(() =>
        {
            var (code, title, body) = Undo();
            return () =>
            {
                _toast.Show(title, body, kind: code == 2 ? Toast.Kind.Warning : Toast.Kind.Info, seconds: code == 0 ? 2.5 : 4);
                RefreshState();
            };
        }, serial: _adjacentGate);
    }

    /// <returns>code：0 成功，2 挪不回去，3 没有可撤销的。</returns>
    internal (int Code, string Title, string Body) Undo()
    {
        var r = _moves.Undo();
        _log.Write($"undo: {r.State} windows={r.Windows.Count}");
        if (r is { State: UndoState.Done, Here: true }) _host.Activate(r.Windows[0]);
        return r.State switch
        {
            UndoState.Done => (0, r.Windows.Count == 1 ? F($"{ProgramOf(r.Windows[0])}挪回了「{r.ProjectName}」") : F($"{r.Windows.Count} 个窗口挪回了「{r.ProjectName}」"),
                r.Here ? "" : F($"按 {SwitcherKeyText} 过去看。")),
            UndoState.WindowsGone => (3, T("没有撤销"), T("上一次挪的窗口已经关掉，或者后来又挪过了。")),
            UndoState.ProjectGone => (3, T("没有撤销"), T("窗口原来所在的桌面已经删掉了。")),
            UndoState.Refused => (2, T("撤销不了"), T("Windows 不让挪那个窗口。")),
            _ => (3, T("没有可撤销的"), T("只能撤销 TaskRoom Free 挪过的窗口，TaskRoom Free 重启后就不记得了。")),
        };
    }

    /// <summary>「默认 ·【测试】· 写作」：当前项目在顺序里的位置。项目太多时只显示附近的。</summary>
    private string ProjectStrip(SwitchResult r)
    {
        var order = r.Order ?? _ws.Order();
        var names = order.Projects.Select(p => p.Name).ToList();
        int i = order.CurrentIndex;
        const int around = 3;
        int from = Math.Max(0, Math.Min(i - around, names.Count - 2 * around - 1));
        int to = Math.Min(names.Count - 1, from + 2 * around);
        var parts = new List<string>();
        if (from > 0) parts.Add("…");
        for (int j = from; j <= to; j++) parts.Add(j == i ? F($"【{names[j]}】") : names[j]);
        if (to < names.Count - 1) parts.Add("…");
        return F($"{string.Join(" · ", parts)}　（{i + 1}/{names.Count}）");
    }

    private void RunSwitch(Func<SwitchResult> action, bool created = false)
    {
        Run(() =>
        {
            var r = TimedSwitch(action);
            return () => SwitchToast(r, created);
        });
    }

    private SwitchResult TimedSwitch(Func<SwitchResult> action)
    {
        var sw = Stopwatch.StartNew();
        var r = action();
        LogSwitch(r, sw);
        return r;
    }

    private void LogSwitch(SwitchResult r, Stopwatch sw)
    {
        _log.Write($"switch: project shown={r.Shown} hidden={r.Hidden} failHide={r.FailedToHide.Count} failShow={r.FailedToShow.Count} {sw.ElapsedMilliseconds}ms");
    }

    private void SwitchToast(SwitchResult r, bool created, string? strip = null)
    {
        string title = created ? F($"已新建「{r.ProjectName}」") : r.ProjectName;
        int number = ((r.Order ?? _order)?.Projects.ToList().FindIndex(p => p.Name == r.ProjectName) ?? -1) + 1;
        string body = r.Note.Length > 0 ? F($"上次停在：{r.Note}") : created ? T("这是个空桌面，现在打开的窗口都会归到这里。") : "";
        if (strip is not null) body = body.Length > 0 ? strip + "\n" + body : strip;
        bool warn = r.FailedToHide.Count + r.FailedToShow.Count > 0;
        if (GuideCovers && !warn)
        {
            RefreshState();
            return;
        }
        // 有留言时多停留几秒，方便读完；连按上一个/下一个时提示短一点。
        double seconds = warn ? 6 : r.Note.Length > 0 ? Math.Clamp(3 + r.Note.Length / 12.0, 4, 10) : strip is not null ? 1.8 : 2.5;
        _toast.Show(title, body, string.Join("\n", SwitchDetail(r)), warn ? Toast.Kind.Warning : Toast.Kind.Info, seconds, number);
        RefreshState();
    }

    private List<string> SwitchDetail(SwitchResult r)
    {
        var detail = new List<string>();
        if (r.Hidden + r.Shown > 0) detail.Add(F($"藏起 {r.Hidden} 个窗口，显示 {r.Shown} 个"));
        if (r.FailedToHide.Count > 0) detail.Add(F($"有 {r.FailedToHide.Count} 个窗口没藏起来（程序可能正忙），暂时留在屏幕上，下次切换会再试。"));
        if (r.FailedToShow.Count > 0) detail.Add(F($"有 {r.FailedToShow.Count} 个窗口没显示出来。找不到时按 {RescueKeyText}。"));
        return detail;
    }

    // ---------------- 急救 / 退出 ----------------

    private int RescueNow()
    {
        int back = PutEverythingBack("rescue");
        int n = back + (_ws.UsesDesktops ? _host.ShowAllHidden() : _ws.Rescue());
        _log.Write($"rescue: shown={n}");
        return n;
    }

    public void Rescue()
    {
        if (_switcher.IsVisible) _switcher.Close();
        Run(() =>
        {
            // 桌面模式不藏窗口；但以前用藏窗口模式时如果有没放回的，照样放回。
            int n = RescueNow();
            if (_ws.UsesDesktops)
                return () => _toast.Show(
                    n == 0 ? T("没有藏起的窗口") : F($"已放回 {n} 个窗口"),
                    T("TaskRoom Free 现在用 Windows 桌面，窗口不会被藏起：它们都在各自桌面的桌面上。按 Win+Tab 可以看到全部桌面和窗口。"), seconds: 6);
            return () => _toast.Show(
                n == 0 ? T("没有藏起的窗口") : F($"已放回 {n} 个窗口"),
                n == 0 ? T("所有窗口都在屏幕上。") : T("它们还记得各自属于哪个桌面，再切换一次桌面就会重新整理。"));
        });
    }

    /// <summary>正常退出：先放回所有窗口，再关闭。</summary>
    public void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        StopWatching();
        PutEverythingBack("exit");
        _muter.Dispose();
        _switcher.Close();
        _pickWindow?.Close();
        _noteWindow?.Commit();
        _noteWindow?.Close();
        _guide?.Close();
        _keysCard?.Close();
        _badge.Close();
        int n = SafeShowAll("exit");
        _log.Write($"exit: shown={n}");
        _hotkeys.Dispose();
        StopControlServer();
        StopWatchdog(); // 窗口已全部放回，看护进程不需要了
        _tray.Visible = false;
        _switcher.AllowRealClose = true;
        System.Windows.Application.Current.Shutdown();
    }

    /// <summary>直接通过 WindowHider 放回全部窗口，不经过 Workspace 的锁，供退出和崩溃时使用。</summary>
    public int SafeShowAll(string reason)
    {
        try
        {
            return _hider.ShowAll().Count(r => r.Success && r.Owner == IntPtr.Zero);
        }
        catch (Exception e)
        {
            _log.Write($"{reason}: show-all failed {e.GetType().Name}: {e.Message}");
            return 0;
        }
    }

    // ---------------- 托盘 ----------------

    private void BuildTray()
    {
        _tray.Icon = TrayIconArt.Create();
        _switchItem.Font = new System.Drawing.Font(_switchItem.Font, System.Drawing.FontStyle.Bold);
        _switchItem.Click += (_, _) => _ui.BeginInvoke(OpenSwitcher);
        _backItem.Click += (_, _) => SwitchBack();
        _badgeItem.Click += (_, _) => _ui.BeginInvoke(() =>
        {
            try { ToggleBadge(); }
            catch (WorkspaceException e) { _toast.Show(T("角标没有改成"), e.Message, kind: Toast.Kind.Warning, seconds: 6); }
        });
        _undoItem.Click += (_, _) => UndoMove();
        _privateItem.Click += (_, _) => TogglePrivate();
        _shareItem.Click += (_, _) => _ui.BeginInvoke(OpenSharePicker);
        _prevItem.Click += (_, _) => SwitchAdjacent(-1);
        _nextItem.Click += (_, _) => SwitchAdjacent(+1);
        _rescueItem.Click += (_, _) => _ui.BeginInvoke(Rescue);

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(_currentItem);
        menu.Items.Add(_switchItem);
        menu.Items.Add(_backItem);
        menu.Items.Add(_prevItem);
        menu.Items.Add(_nextItem);
        menu.Items.Add(_undoItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_privateItem);
        menu.Items.Add(_shareItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add(menu, () => T("刚才哪个程序跳到了最前面…"), ShowFront);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_rescueItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        _autostartItem.Click += (_, _) => _ui.BeginInvoke(ToggleAutostart);
        menu.Items.Add(_autostartItem);
        menu.Items.Add(_badgeItem);
        _keysCardItem.Click += (_, _) => _ui.BeginInvoke(ToggleKeysCard);
        menu.Items.Add(_keysCardItem);
        Add(menu, () => T("设置…"), OpenSettings);
        menu.Items.Add(_languageMenu.Item);
        Add(menu, () => T("上手引导"), OpenGuide);
        Add(menu, () => FullVersion.MenuText, () =>
        {
            if (FullVersion.Open() is { } problem) _toast.Show(T("完整版"), problem, kind: Toast.Kind.Warning, seconds: 10);
        });
        Add(menu, () => T("打开数据文件夹"), () => Process.Start(new ProcessStartInfo(_dataDir) { UseShellExecute = true }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add(menu, () => _ws.UsesDesktops ? T("退出") : T("退出（先放回所有窗口）"), Exit);
        TextTray();
        menu.Opening += (_, _) =>
        {
            RefreshState();
            _autostartItem.Checked = SafeAutostartState() == Autostart.State.On;
            _badgeItem.Checked = _badge.Shown;
            _keysCardItem.Checked = _settings.KeysCard;
            _languageMenu.Check(_settings.Language);
        };
        _tray.ContextMenuStrip = menu;

        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) _ui.BeginInvoke(OpenSwitcher);
        };
        _tray.Visible = true;
    }

    private void Add(Forms.ContextMenuStrip menu, Func<string> text, Action run)
    {
        var item = new Forms.ToolStripMenuItem();
        item.Click += (_, _) => _ui.BeginInvoke(run);
        _trayTexts.Add((item, text));
        menu.Items.Add(item);
    }

    private void TextTray()
    {
        _switchItem.Text = T("切换桌面…");
        _prevItem.Text = T("上一个桌面");
        _nextItem.Text = T("下一个桌面");
        _backItem.Text = T("回到上一次的桌面");
        _undoItem.Text = T("撤销上一次挪窗口");
        _privateItem.Text = T("收起不想让别人看到的程序");
        _shareItem.Text = T("共享屏幕前清场…");
        _badgeItem.Text = BadgeByHold ? T("屏幕角标（长按 Ctrl+Shift）") : T("屏幕角标");
        _keysCardItem.Text = T("快捷键便签（跟角标一起出现）");
        _rescueItem.Text = T("急救：放回所有窗口");
        _autostartItem.Text = T("开机自动启动");
        _languageMenu.Relabel();
        foreach (var (item, text) in _trayTexts) item.Text = text();
    }

    private static Autostart.State? SafeAutostartState()
    {
        try { return Autostart.Get(); }
        catch (Exception e) when (Autostart.IsExpected(e)) { return null; }
    }

    /// <summary>打开或关闭开机自启动，返回给用户看的结果；出错时抛出 WorkspaceException。</summary>
    internal string SetAutostart(bool on)
    {
        try
        {
            var before = Autostart.Get();
            Autostart.Set(on);
            _log.Write($"autostart: {(on ? "on" : "off")}");
            if (!on) return T("已关闭开机自动启动。");
            return before == Autostart.State.OtherPath
                ? T("已打开开机自动启动（原来登记的是另一个位置的 TaskRoom Free，已改成现在这个）。")
                : T("已打开开机自动启动：登录 Windows 后 TaskRoom Free 会自己启动。");
        }
        catch (Exception e) when (Autostart.IsExpected(e))
        {
            throw new WorkspaceException(F($"改不了开机启动设置：{e.Message}"));
        }
    }

    private void ToggleAutostart()
    {
        try
        {
            string msg = SetAutostart(SafeAutostartState() != Autostart.State.On);
            _toast.Show(T("开机自动启动"), msg, seconds: 4);
        }
        catch (WorkspaceException e)
        {
            _toast.Show(T("开机自动启动"), e.Message, kind: Toast.Kind.Warning, seconds: 6);
        }
    }

    private void EditSettings()
    {
        var current = Settings.Load(_dataDir, out string? problem); // 确保文件存在
        if (problem is null) current.Save(_dataDir); // 补上新版本多出来的设置，方便照着改
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{Settings.PathIn(_dataDir)}\"") { UseShellExecute = true });
        _toast.Show(T("设置文件"),
            T("名字以 Hotkey 结尾的都是快捷键。改好后保存，再在设置界面点「重新加载」。"),
            T("写法例如 Ctrl+Alt+Q、Ctrl+Alt+[、Win+Alt+J。可用的键：字母、数字、F1–F24、Space、Enter、[ ] , .、\\（文件里要写两个）、Left/Right/Up/Down、PageUp/PageDown。"), seconds: 10);
    }

    // ---------------- 工具 ----------------

    private string NameOf(string projectId) =>
        _ws.ListProjects().FirstOrDefault(p => p.Id == projectId)?.Name ?? "?";

    /// <summary>在后台线程执行，完成后把返回的界面更新放回界面线程。出错时给出提示，不让程序崩溃。</summary>
    /// <param name="serial">给了就和用同一个对象的其他操作排队执行，界面更新也按顺序。</param>
    private void Run(Func<Action> work, object? serial = null)
    {
        Task.Run(() =>
        {
            if (serial is null) RunNow(work);
            else lock (serial) RunNow(work);
        });
    }

    private void RunNow(Func<Action> work)
    {
        {
            Action ui;
            try
            {
                ui = work();
            }
            catch (WorkspaceException e)
            {
                ui = () => _toast.Show(T("做不到"), e.Message, kind: Toast.Kind.Warning, seconds: 5);
            }
            catch (HiddenStoreUnreadableException e)
            {
                _log.Write($"store unreadable: {e.InnerException?.Message}");
                ui = () => _toast.Show(T("隐藏记录无法读取"), T("为了不丢窗口，这次没有藏任何窗口。"), F($"文件：{Path.Combine(_dataDir, HiddenWindowStore.FileName)}"), Toast.Kind.Error, 10);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException)
            {
                _log.Write($"operation failed: {e.GetType().Name}: {e.Message}");
                ui = () => _toast.Show(T("操作没有完成"), e.Message, F($"已经显示的窗口保持原样。窗口找不到时按 {RescueKeyText}。"), Toast.Kind.Error, 8);
            }
            _ui.BeginInvoke(ui);
        }
    }

    public void Dispose()
    {
        StopControlServer();
        _events?.Dispose();
        _hotkeys.Dispose();
        _tray.Dispose();
    }
}
