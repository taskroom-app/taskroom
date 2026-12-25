using TaskRoom.Core;

namespace TaskRoom.App;

/// <summary>第一次打开时的上手引导，和换语言。</summary>
internal sealed partial class AppController : IGuideActions
{
    private GuideWindow? _guide;

    /// <summary>引导正在带着用户做，用不着再弹提示。</summary>
    private bool GuideCovers => _guide is { Covers: true };

    /// <summary>新用户第一次打开（或者上次没走完就退出了）时为 true。</summary>
    public bool GuidePending => _settings.GuidePending;

    public void OpenGuide()
    {
        if (_exiting) return;
        if (_switcher.IsVisible) _switcher.Close();
        if (_guide is { } open)
        {
            open.BringUp();
            return;
        }
        _guide = new GuideWindow(this, _order?.Current.Name ?? _ws.CurrentProjectName);
        _log.Write("guide: open");
        _guide.Open();
    }

    /// <summary>引导开着时挪了窗口：结果写在卡片上，不弹提示。</summary>
    private void TellGuideSent(int code, string title, string body)
    {
        _guide?.OnSent(code is 0 or 1, title, code == 0 ? F($"按 {_backKey?.Label ?? SwitcherKeyText} 过去就能看到它。") : body);
        RefreshState();
    }

    /// <summary>TaskRoom 已经在运行时又点了它的图标：正在引导就把引导拿到前面，否则列出全部桌面。</summary>
    private void ComeForward()
    {
        if (_exiting) return;
        if (_guide is { } g) g.BringUp();
        else if (!_switcher.IsVisible) OpenSwitcher();
    }

    Hotkey? IGuideActions.BackKey => _backKey;
    Hotkey? IGuideActions.SendKey => _sendKey;
    Hotkey? IGuideActions.SwitcherKey => _switcherKey;
    string IGuideActions.NumberSet => NumberSet;
    string IGuideActions.BadgeMode => _badge.Shown ? "always" : BadgeByHold ? "hold" : "off";
    bool IGuideActions.AutostartOn => SafeAutostartState() == Autostart.State.On;
    string? IGuideActions.SetAutostart(bool on) => ((ISettingsActions)this).SetAutostart(on);
    void IGuideActions.Back() => SwitchBack();

    void IGuideActions.Create(string name, Action<string?, string> done) => Task.Run(() =>
    {
        string? error = null;
        string made = name;
        try
        {
            made = TimedSwitch(() => _ws.FindIdByName(name) is { } id ? _ws.SwitchTo(id) : _ws.CreateAndSwitch(name)).ProjectName;
        }
        catch (Exception e) when (e is WorkspaceException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            _log.Write($"guide: create failed {e.GetType().Name}");
            error = e.Message;
        }
        _ui.BeginInvoke(() =>
        {
            done(error, made);
            RefreshState();
        });
    });

    void IGuideActions.Undo(Action<bool, string, string> done) => Run(() =>
    {
        var (code, title, body) = Undo();
        return () =>
        {
            done(code == 0, title, body);
            RefreshState();
        };
    }, serial: _adjacentGate);

    void IGuideActions.GuideClosed()
    {
        _guide = null;
        _log.Write("guide: closed");
        if (_exiting || !_settings.GuidePending) return;
        Change(s => s.GuidePending = false);
    }

    void IGuideActions.SetLanguage(string code)
    {
        if (Change(s => s.Language = code) is { } problem) _toast.Show(T("做不到"), problem, kind: Toast.Kind.Warning, seconds: 6);
    }

    // ---------------- 语言 ----------------

    /// <summary>在托盘菜单里选了语言；空 = 跟着 Windows。</summary>
    private void PickLanguage(string code) => ((IGuideActions)this).SetLanguage(code);

    /// <summary>语言变了：把已经显示的文字全部换掉。</summary>
    private void ApplyLanguage()
    {
        if (!Use(_settings.Language)) return;
        _keyActions = BuildKeyActions();
        TextTray();
        foreach (var w in new System.Windows.Window[] { _toast, _switcher, _badge }) UiText.Apply(w);
        _guide?.Relabel();
        _settingsWindow?.Relabel();
        _pickWindow?.Relabel();
        if (_noteWindow is { } note) UiText.Apply(note);
        if (_keysCard is { } card) UiText.Apply(card);
        _log.Write($"language: {Current}");
    }
}
