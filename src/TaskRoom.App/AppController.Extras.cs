using System.Windows.Threading;
using Microsoft.Win32;
using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>来回切、数字直跳、角标，以及旁听系统里的变化。</summary>
internal sealed partial class AppController
{
    private readonly Badge _badge = new();
    private readonly CtrlShiftHold _badgeHold;
    private WinEventHook? _events;
    private RegistryWatcher? _desktopWatcher;
    private DispatcherTimer? _tick;
    private Settings _settings = new();

    private readonly NumberKeys _numbers;
    private bool _yieldNumbers;
    private int _projectCount;

    /// <summary>启动后开始旁听系统：窗口、桌面、显示器。</summary>
    public void StartWatching()
    {
        _events = new WinEventHook();
        _events.ForegroundChanged += OnForegroundChanged;
        _events.WindowShown += OnWindowShown;
        _events.WindowPlaced += _ => OnUserPlaced();
        OnForegroundChanged(WindowApi.Foreground());

        if (_ws.UsesDesktops)
        {
            _desktopWatcher = RegistryWatcher.TryStart(RegistryWatcher.VirtualDesktopsKey, RefreshStateNow);
            if (_desktopWatcher is null) _log.Write("watch: virtual desktop registry key not available");
        }
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _tick.Tick += (_, _) =>
        {
            // 完整版后来才打开的：让给它，不然两个会抢快捷键。正收着窗口时先不退，免得把不想让人看到的窗口突然放出来。
            if (!PrivateOn && !ShareOn && AppInstance.StoreVersionRunning(Program.PackagesFolder))
            {
                _log.Write("exit: the full version is running");
                Exit();
                return;
            }
            RefreshState();
            LookAtPlaces(TimeSpan.Zero);
        };
        _tick.Start();
        LookAtPlaces(TimeSpan.Zero);
        RefreshState();
    }

    private void StopWatching()
    {
        _tick?.Stop();
        _badgeHold.Set(null);
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        _events?.Dispose();
        _desktopWatcher?.Dispose();
    }

    // ---------------- 当前状态 → 托盘、角标、数字键 ----------------

    private readonly Lock _stateGate = new();
    private ProjectOrder? _order;
    private bool _stateFailing;

    /// <summary>当前项目可能变了：在后台取一次最新状态，再更新界面。可以从任何线程调用。</summary>
    private void RefreshState() => Task.Run(RefreshStateNow);

    private void RefreshStateNow()
    {
        lock (_stateGate) // 排队执行，界面更新的顺序和取状态的顺序一致
        {
            if (_exiting) return;
            ProjectOrder order;
            try
            {
                order = _ws.Order();
                _stateFailing = false;
            }
            catch (Exception e) when (e is WorkspaceException or IOException or UnauthorizedAccessException)
            {
                // 例如资源管理器正在重启。保持原来的显示，过一会儿再取。
                if (!_stateFailing) _log.Write($"state: {e.Message}");
                _stateFailing = true;
                return;
            }
            _order = order;
            _ui.BeginInvoke(() => ShowState(order));
        }
    }

    private void ShowState(ProjectOrder order)
    {
        if (_exiting) return;
        string name = order.Current.Name;
        _currentItem.Text = F($"当前桌面：{name}");
        string text = F($"TaskRoom Free · 当前：{name}") + "\n" + (_switcherKey is { } k ? F($"{k.Label} 切换桌面") : T("点击切换桌面"));
        _tray.Text = text.Length > 127 ? text[..127] : text;
        _badge.SetProject(order.CurrentIndex + 1, name);
        _guide?.OnDesktop(name);
        _projectCount = order.Projects.Count;
        UpdateNumberKeys();
    }

    // ---------------- 来回切、数字直跳 ----------------

    /// <summary>回到上一次用的项目；再按一次就切回来。</summary>
    public void SwitchBack()
    {
        // 上一次还没切完又按：多半是电脑卡，以为没按上。不理它，不然会切过去又切回来。
        if (Interlocked.Exchange(ref _switchingBack, 1) == 1)
        {
            _log.Write("key: ignored, still switching");
            return;
        }
        QuickSwitch(() =>
        {
            try { return _ws.SwitchBack(); }
            finally { Volatile.Write(ref _switchingBack, 0); }
        });
    }

    private int _switchingBack;

    public void SwitchToNumber(int number) => QuickSwitch(() => _ws.SwitchToNumber(number));

    public string NumberKeysText => _numbers switch
    {
        { Set: not null, Count: 1 } => $"{_numbers.Set}+1",
        { Set: not null, Count: > 1 } => $"{_numbers.Set}+1–{_numbers.Count}",
        _ => "",
    };

    private void OnForegroundChanged(IntPtr hwnd)
    {
        string? path = hwnd == IntPtr.Zero ? null : ProcessInfo.GetImagePath(WindowApi.GetIdentity(hwnd).Pid);
        string exe = path is null ? "" : Path.GetFileName(path);
        NoteFront(exe);
        FollowWithNote(hwnd);
        bool yield = _settings.NumberHotkeysYieldTo.Contains(exe, StringComparer.OrdinalIgnoreCase);
        if (yield == _yieldNumbers) return;
        _yieldNumbers = yield;
        UpdateNumberKeys();
    }

    // ---------------- 哪个程序跳到了最前面 ----------------

    /// <summary>离上次按键或动鼠标这么久以后才换的窗口，多半是程序自己跳出来的。</summary>
    private static readonly TimeSpan ByItself = TimeSpan.FromSeconds(3);
    private readonly List<(DateTime At, string Exe, string Before, TimeSpan Idle)> _fronts = new();
    private string _front = "";

    /// <summary>用来查「窗口怎么突然跳出来了」。只记程序名，不记窗口标题。只在界面线程上调用。</summary>
    private void NoteFront(string exe)
    {
        if (exe.Length == 0) exe = "?";
        if (!_settings.LogForeground || exe.Equals(_front, StringComparison.OrdinalIgnoreCase)) return;
        string before = _front;
        _front = exe;
        if (before.Length == 0) return; // 刚启动，还不知道是从哪个换过来的
        var idle = UserPresence.IdleTime();
        _log.Write($"front: {before} -> {exe}, last input {idle.TotalSeconds:F1} s ago");
        _fronts.Add((DateTime.Now, exe, before, idle));
        if (_fronts.Count > 10) _fronts.RemoveAt(0);
    }

    internal string FrontText() => string.Join("\n", _fronts.AsEnumerable().Reverse().Select(f =>
        F($"{f.At:HH:mm:ss}　{Path.GetFileNameWithoutExtension(f.Exe)}（之前是 {Path.GetFileNameWithoutExtension(f.Before)}）")
        + (f.Idle >= ByItself ? F($"　← 你 {f.Idle.TotalSeconds:F0} 秒没碰键盘鼠标，多半是它自己跳出来的") : "")));

    private void ShowFront()
    {
        if (!_settings.LogForeground)
        {
            _toast.Show(T("没有记录"), T("在「设置…」里打开「记下哪个程序跳到最前面」，以后就能查。"), seconds: 5);
            return;
        }
        string text = FrontText();
        _toast.Show(T("最近跳到最前面的程序"), text.Length > 0 ? text : T("还没有记录。"),
            T("你正在打字或动鼠标时换的窗口，分不清是你点的还是它自己跳的。更早的记录在数据文件夹的 taskroom.log 里，找 front: 开头的行。"), seconds: 15);
    }

    /// <summary>有几个项目就占用几个数字键（最多 9 个），不多占。只在界面线程上调用。</summary>
    private void UpdateNumberKeys()
    {
        if (_keysPaused) return;
        var sets = NumberSets(_settings.NumberHotkeys);
        int want = _yieldNumbers || _projectCount < 2 || sets.Count == 0 ? 0 : Math.Min(_projectCount, NumberKeys.Max);
        _numbers.Update(sets, want);
        string log = want == 0 ? "" : _numbers.Count == want && _numbers.Set == sets[0] ? "ok"
            : $"hotkey: numbers use {_numbers.Set ?? "nothing"}, {_numbers.Count} of {want}; first choice {sets[0]}";
        if (log.Length == 0 || log == _numbersLogged) return;
        if (log != "ok") _log.Write(log);
        _numbersLogged = log;
    }

    private string _numbersLogged = "";

    /// <summary>数字键可以用的修饰键：设置里写的，再加上备用的。设置里是空的 = 不用数字键。</summary>
    private static List<string> NumberSets(string wanted) => wanted.Trim().Length == 0 ? [] :
        Settings.DefaultNumbers.Prepend(wanted)
            .Select(s => Hotkey.TryParse($"{s}+1", out var k) ? k.Text[..k.Text.LastIndexOf('+')] : null)
            .OfType<string>().Distinct().ToList();

    private static Hotkey NumberKey(string set, int number) =>
        Hotkey.TryParse($"{set}+{number}", out var k) ? k : throw new ArgumentException(set);

    /// <summary>数字键实际用的修饰键；还没登记（只有一个桌面，或者没有打开）时，是到时候会用的。</summary>
    private string NumberSet =>
        _numbers.Set ?? _numbers.Suited(NumberSets(_settings.NumberHotkeys.Trim().Length > 0 ? _settings.NumberHotkeys : Settings.DefaultNumbers[0]))!;

    private void OnWindowShown(IntPtr hwnd)
    {
        if (!_exiting) CatchPrivate(hwnd);
    }

    // ---------------- 角标 ----------------

    private bool BadgeUsable => Badge.Corners.Contains(_settings.Badge, StringComparer.OrdinalIgnoreCase);

    private bool BadgeByHold => _settings.BadgeHoldSeconds > 0 && BadgeUsable;

    /// <summary>按设置放好角标，决定要不要看长按。启动时角标是收起的，长按才出来；不用长按时一直显示。</summary>
    private void ApplyBadge()
    {
        double seconds = _settings.BadgeHoldSeconds;
        bool hold = BadgeByHold;
        _badge.SetCorner(_settings.Badge);
        if (seconds <= 0) _badge.Shown = true;
        _badgeHold.Set(hold ? TimeSpan.FromSeconds(Math.Clamp(seconds, 0.3, 5)) : null);
        _badgeItem.Text = hold ? T("屏幕角标（长按 Ctrl+Shift）") : T("屏幕角标");
    }

    /// <summary>长按 Ctrl+Shift：叫出角标，再长按一次收起。</summary>
    private void OnBadgeHold()
    {
        // 全屏时角标本来就不显示；游戏里也常按住 Ctrl+Shift，不当作要开关角标。
        _badgeToggledByHold = false;
        if (_exiting || Badge.FullScreen) return;
        _keysCardClosed &= _badge.Shown; // 重新叫出来时，上次点 × 关掉的便签也一起出来
        _badge.Shown = !_badge.Shown;
        _badgeToggledByHold = true;
        _log.Write($"badge: hold {(_badge.Shown ? "show" : "hide")}");
    }

    private bool _badgeToggledByHold;

    /// <summary>先按住 Ctrl+Shift 想了一会儿，再按 Alt+Z 这样的键：不是要开关角标，恢复原样。</summary>
    private void OnBadgeHoldTakenBack()
    {
        if (_exiting || !_badgeToggledByHold) return;
        _badgeToggledByHold = false;
        _badge.Shown = !_badge.Shown;
        _log.Write($"badge: hold taken back, {(_badge.Shown ? "show" : "hide")}");
    }

    private void ToggleBadge() => SetBadge(!_badge.Shown);

    internal void SetBadge(bool on)
    {
        if (on && !BadgeUsable)
        {
            // 设置里写着 off：用户现在又要用了，改回默认位置。
            var s = Settings.Load(_dataDir, out string? problem);
            if (problem is not null) throw new WorkspaceException(problem); // 不覆盖用户正在改、暂时写错的文件
            s.Badge = Settings.DefaultBadge;
            if (!s.Save(_dataDir)) throw new WorkspaceException(T("settings.json 写不进去。"));
            _settings = s;
            ApplyBadge();
        }
        if (on) _keysCardClosed = false;
        _badge.Shown = on;
    }
}
