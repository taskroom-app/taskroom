using TaskRoom.Core;

namespace TaskRoom.App;

/// <summary>一个可以改的全局快捷键。</summary>
/// <param name="What">名字，用在提示和日志里。</param>
/// <param name="Detail">设置界面里的说明。</param>
/// <param name="Instead">键都被占用时，告诉用户还能怎么做。</param>
/// <param name="Required">不能去掉。</param>
internal sealed record KeyAction(string Id, string What, string Detail, string Instead, string[] Defaults,
    Func<Settings, string> Get, Action<Settings, string> Set, Action Run, bool Required = false);

/// <summary>全局快捷键的登记和修改，以及设置界面要做的事。</summary>
internal sealed partial class AppController : ISettingsActions
{
    private KeyAction[] _keyActions = [];
    /// <summary>每个动作实际用上的键。整个换掉，不在原来的上面改：后台线程也会读。</summary>
    private volatile IReadOnlyDictionary<string, Hotkey> _keys = new Dictionary<string, Hotkey>();
    /// <summary>设置界面正在等用户按新的快捷键，先全部让开，不然按下去会被当成快捷键执行。</summary>
    private bool _keysPaused;

    private Hotkey? KeyOf(string id) => _keys.TryGetValue(id, out var k) ? k : null;
    private Hotkey? _switcherKey => KeyOf("switcher");
    private Hotkey? _rescueKey => KeyOf("rescue");
    private Hotkey? _prevKey => KeyOf("previous");
    private Hotkey? _nextKey => KeyOf("next");
    private Hotkey? _carryPrevKey => KeyOf("carryPrevious");
    private Hotkey? _carryNextKey => KeyOf("carryNext");
    private Hotkey? _backKey => KeyOf("back");
    private Hotkey? _sendKey => KeyOf("send");
    private Hotkey? _undoKey => KeyOf("undo");

    private KeyAction[] BuildKeyActions() =>
    [
        new("switcher", T("切换框"), T("输入名字切换或新建桌面"), T("请点托盘图标打开切换框，或在设置里换一个"), Settings.DefaultSwitcher,
            s => s.SwitcherHotkey, (s, k) => s.SwitcherHotkey = k, () => _ui.BeginInvoke(OpenSwitcher), Required: true),
        new("back", T("来回切"), T("回到上一次用的桌面，再按一次切回来"), T("请打开切换框直接按 Enter"), Settings.DefaultBack,
            s => s.BackHotkey, (s, k) => s.BackHotkey = k, SwitchBack),
        new("previous", T("上一个桌面"), T("按顺序往前切一个"), T("请用托盘菜单"), Settings.DefaultPrevious,
            s => s.PreviousProjectHotkey, (s, k) => s.PreviousProjectHotkey = k, () => SwitchAdjacent(-1)),
        new("next", T("下一个桌面"), T("按顺序往后切一个"), T("请用托盘菜单"), Settings.DefaultNext,
            s => s.NextProjectHotkey, (s, k) => s.NextProjectHotkey = k, () => SwitchAdjacent(+1)),
        new("send", T("只挪窗口"), T("把当前窗口挪到上一次用的桌面，你留在原地"), T("请用切换框里的 Shift+Enter"), Settings.DefaultSend,
            s => s.SendHotkey, (s, k) => s.SendHotkey = k, SendWindow),
        new("carryPrevious", T("带窗口到上一个桌面"), T("把当前窗口带过去，你也跟过去"), T("请用切换框里的 Shift+Enter"), Settings.DefaultCarryPrevious,
            s => s.CarryPreviousHotkey, (s, k) => s.CarryPreviousHotkey = k, () => CarryAdjacent(-1)),
        new("carryNext", T("带窗口到下一个桌面"), T("把当前窗口带过去，你也跟过去"), T("请用切换框里的 Shift+Enter"), Settings.DefaultCarryNext,
            s => s.CarryNextHotkey, (s, k) => s.CarryNextHotkey = k, () => CarryAdjacent(+1)),
        new("undo", T("撤销挪窗口"), T("挪错了就按它，窗口回到原来的桌面"), T("请用托盘菜单里的「撤销上一次挪窗口」"), Settings.DefaultUndo,
            s => s.UndoMoveHotkey, (s, k) => s.UndoMoveHotkey = k, UndoMove),
        new("private", T("一键收起"), T("不想让别人看到的程序，窗口收起、声音关掉，再按一次放回来"), T("请用托盘菜单"), Settings.DefaultPrivate,
            s => s.PrivateHotkey, (s, k) => s.PrivateHotkey = k, TogglePrivate),
        new("share", T("共享屏幕前清场"), T("只留当前窗口，其他的收起，再按一次放回来"), T("请用托盘菜单"), Settings.DefaultShare,
            s => s.ShareHotkey, (s, k) => s.ShareHotkey = k, ToggleShare),
        new("note", T("便签"), T("给当前窗口的程序贴一张便签，以后打开它就出现"), T("请在设置里换一个"), Settings.DefaultNote,
            s => s.NoteHotkey, (s, k) => s.NoteHotkey = k, WriteNote),
        new("rescue", T("急救"), T("放回所有藏起的窗口"), T("请用托盘菜单里的「急救」"), Settings.DefaultRescue,
            s => s.RescueHotkey, (s, k) => s.RescueHotkey = k, () => _ui.BeginInvoke(Rescue)),
    ];

    /// <summary>重新读设置，注册快捷键，返回要提示给用户的问题（没有问题时为空）。</summary>
    public List<string> RegisterHotkeys()
    {
        _numbers.Forget(); // 重新选：键盘、设置、别的程序都可能变了
        _hotkeys.UnregisterAll();
        _keysPaused = false;
        var problems = new List<string>();
        var settings = _settings = Settings.Load(_dataDir, out string? settingsProblem);
        ApplyLanguage();
        if (_keyActions.Length == 0) _keyActions = BuildKeyActions();
        ApplyBadge();
        if (settingsProblem is not null) problems.Add(settingsProblem);

        var keys = new Dictionary<string, Hotkey>();
        foreach (var a in _keyActions)
        {
            string wanted = a.Get(settings).Trim();
            if (wanted.Length == 0 && !a.Required) continue; // 用户不要这个快捷键
            var key = _hotkeys.RegisterFirstAvailable(wanted.Length == 0 ? a.Defaults : a.Defaults.Prepend(wanted), a.Run, out var skipped);
            // 换成了备用键不打扰用户（实际用的键会显示在启动提示、托盘菜单和设置里），只记日志；全部被占用时才提示。
            if (key is { } k)
            {
                keys[a.Id] = k;
                if (skipped.Count > 0) _log.Write($"hotkey: {a.Id} uses {k.Text}; taken: {string.Join(", ", skipped)}");
            }
            else problems.Add(F($"「{a.What}」的快捷键都被其他程序占用了（{string.Join(T("、"), skipped)}），{a.Instead}。"));
        }
        _keys = keys;
        UpdateNumberKeys();

        foreach (var p in problems) _log.Write("hotkey: " + p);
        foreach (var (item, key) in new[]
        {
            (_switchItem, _switcherKey), (_rescueItem, _rescueKey), (_prevItem, _prevKey), (_nextItem, _nextKey),
            (_backItem, _backKey), (_undoItem, _undoKey), (_privateItem, KeyOf("private")), (_shareItem, KeyOf("share")),
        })
        {
            item.ShortcutKeyDisplayString = key?.Label ?? "";
        }
        RefreshState();
        return problems;
    }

    // ---------------- 设置界面 ----------------

    private SettingsWindow? _settingsWindow;

    public void OpenSettings()
    {
        if (_exiting) return;
        if (_switcher.IsVisible) _switcher.Close();
        if (_settingsWindow is { } open)
        {
            DesktopFollow.Bring(open);
            open.BringUp();
            return;
        }
        var w = _settingsWindow = new SettingsWindow(this);
        w.Closed += (_, _) => _settingsWindow = null;
        w.Open();
    }

    Settings ISettingsActions.Current => _settings;

    IReadOnlyList<KeyRow> ISettingsActions.Keys() =>
        _keyActions.Select(a => new KeyRow(a.Id, a.What, a.Detail, a.Get(_settings).Trim(), KeyOf(a.Id)?.Text ?? "", a.Required)).ToList();

    string ISettingsActions.NumberSet => NumberSet;

    void ISettingsActions.PauseKeys()
    {
        _keysPaused = true;
        _hotkeys.UnregisterAll();
        _numbers.Released();
        _badgeHold.Set(null); // 按 Ctrl+Shift+… 时不要叫出角标
    }

    void ISettingsActions.ResumeKeys()
    {
        if (_keysPaused) RegisterHotkeys();
    }

    string? ISettingsActions.SetKey(string id, Hotkey? key)
    {
        var action = _keyActions.First(a => a.Id == id);
        if (key is not { } k)
            return action.Required ? T("打开切换框的快捷键不能去掉，可以换一个。") : Change(s => action.Set(s, ""));
        if (k.Problem is { } bad) return bad;
        foreach (var other in _keyActions.Where(a => a.Id != id))
        {
            bool wants = Hotkey.TryParse(other.Get(_settings), out var wanted) && wanted.SameAs(k);
            bool uses = KeyOf(other.Id) is { } actual && actual.SameAs(k);
            if (wants || uses) return F($"「{other.What}」已经在用 {k.Label}，换一个。");
        }
        if (k.VirtualKey is >= '1' and <= '9' && NumberSets(_settings.NumberHotkeys) is { Count: > 0 } sets
            && (NumberKey(sets[0], (int)k.VirtualKey - '0').SameAs(k) || NumberKey(NumberSet, (int)k.VirtualKey - '0').SameAs(k)))
            return F($"「按编号跳」已经在用 {k.Label}，换一个。");
        if (KeyboardKeys.Types(k.Modifiers, k.VirtualKey)) return F($"在你的键盘上，{k.Label} 是用来打字的，换一个。");
        if (!_hotkeys.CanRegister(k)) return F($"{k.Label} 被别的程序占用了，换一个。");
        return Change(s => action.Set(s, k.Text));
    }

    string? ISettingsActions.ResetKeys() => Change(s =>
    {
        foreach (var a in _keyActions) a.Set(s, a.Defaults[0]);
    });

    string? ISettingsActions.Change(Action<Settings> change) => Change(change);

    /// <summary>改 settings.json 并马上生效。每次都从文件重新读，不覆盖用户用记事本改过的。</summary>
    private string? Change(Action<Settings> change)
    {
        var s = Settings.Load(_dataDir, out string? problem);
        if (problem is not null) return T("settings.json 现在的内容有错。先点「打开设置文件」改好它，再来改设置。"); // 不覆盖用户正在改、暂时写错的文件
        change(s);
        if (!s.Save(_dataDir)) return T("settings.json 写不进去，这次没有改成。");
        _log.Write("settings: changed");
        RegisterHotkeys();
        return null;
    }

    bool ISettingsActions.AutostartOn => SafeAutostartState() == Autostart.State.On;

    string? ISettingsActions.SetAutostart(bool on)
    {
        try
        {
            SetAutostart(on);
            return null;
        }
        catch (WorkspaceException e)
        {
            return e.Message;
        }
    }

    void ISettingsActions.PreviewBadge()
    {
        _keysCardClosed = false;
        _badge.Preview(TimeSpan.FromSeconds(3));
        UpdateKeysCard(); // 角标本来就显示着时，上面那句什么都不做
    }

    IReadOnlyList<string> ISettingsActions.Reload() => RegisterHotkeys();

    void ISettingsActions.OpenFile() => EditSettings();

    string? ISettingsActions.OpenFullVersion() => FullVersion.Open();
}
