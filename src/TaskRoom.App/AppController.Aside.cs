using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>把窗口收起来再放回：不想让别人看到的程序（同时静音）、共享屏幕前清场。</summary>
internal sealed partial class AppController
{
    private readonly AsideKeeper _aside;
    private readonly AppMuter _muter;
    /// <summary>现在为什么收着。窗口一出现就要看，所以另外记一份，不去等锁。</summary>
    private volatile AsideFor _asideNow;
    /// <summary>不想让别人看到的程序是清场时顺便收的，清场结束时一起放回。</summary>
    private volatile bool _privateByShare;
    /// <summary>正在给别人看的程序。它就算在「不想让别人看到」的名单里，也不收、不静音。</summary>
    private volatile HashSet<string> _showing = [];
    private int _asideBusy;
    private PickWindow? _pickWindow;

    private bool PrivateOn => (_asideNow & AsideFor.Private) != 0;
    private bool ShareOn => (_asideNow & AsideFor.Share) != 0;

    /// <summary>怎么放回来：有快捷键说快捷键，没有就说托盘菜单。</summary>
    private string HowBack(string id) => KeyOf(id) is { } k ? F($"再按 {k.Label} 放回来。") : T("在托盘菜单里可以放回来。");

    private bool IsPrivate(string exe) => _settings.PrivateApps.Contains(exe, StringComparer.OrdinalIgnoreCase) && !_showing.Contains(exe);

    private bool MustBeQuiet(uint pid) => ProcessInfo.Programs(pid).Any(IsPrivate);

    // ---------------- 不想让别人看到的程序 ----------------

    /// <summary>收起并静音；已经收着时放回来。还没选过程序时先让用户选。</summary>
    public void TogglePrivate()
    {
        if (_exiting) return;
        if (!PrivateOn && _settings.PrivateApps.Count == 0) _ui.BeginInvoke(OpenPrivatePicker);
        else RunAside(() =>
        {
            var (title, body) = PrivateOn ? EndPrivate() : StartPrivate();
            return () => _toast.Show(title, body, seconds: 3);
        });
    }

    /// <summary>提示里不写程序名：旁边可能正好有人。</summary>
    internal (string Title, string Body) StartPrivate()
    {
        var r = HideAndMute();
        string body = r.Moved > 0 ? F($"收起了 {r.Moved} 个窗口，也静音了。") : T("现在没有窗口要收。已经静音，之后打开的窗口也会收起。");
        string failed = r.Failed > 0 ? F($"有 {r.Failed} 个 Windows 不让挪，还在原来的地方。") : "";
        return (T("收起来了"), Say(body, failed, HowBack("private")));
    }

    internal (string Title, string Body) EndPrivate()
    {
        _privateByShare = false;
        int n = _aside.Back(AsideFor.Private);
        AsideChanged();
        _muter.Set(null);
        _log.Write($"private: off, back={n}");
        return (T("放回来了"), ShareOn && _aside.Count > 0
            ? Say(T("声音打开了。"), T("还在共享屏幕，清场结束后窗口再回来。"))
            : Say(n > 0 ? F($"{n} 个窗口回到了原来的桌面。") : "", T("声音打开了。")));
    }

    private AsideResult HideAndMute()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var exes = _settings.PrivateApps.Where(IsPrivate).ToList();
        _asideNow |= AsideFor.Private; // 正在收的时候新开的窗口也要看住
        var mute = Task.Run(() => _muter.Set(MustBeQuiet)); // 和挪窗口同时做，哪个都不用等
        try
        {
            var r = _aside.HidePrivate(exes);
            mute.Wait();
            _log.Write($"private: on, moved={r.Moved} failed={r.Failed} {sw.ElapsedMilliseconds}ms");
            return r;
        }
        catch
        {
            mute.Wait();
            _muter.Set(null);
            throw;
        }
        finally { AsideChanged(); }
    }

    /// <summary>选哪些程序。勾上马上记住；正收着的时候改，也马上收起或放回。</summary>
    public void OpenPrivatePicker() => OpenPicker(new PickSpec(
        () => T("不想让别人看到的程序"),
        () => Say(KeyOf("private") is { } k ? F($"勾上的程序，按 {k.Label} 会把窗口全部收起并静音，再按一次放回来。") : T("勾上的程序，在托盘菜单里可以把窗口全部收起并静音。"),
            T("共享屏幕前清场时，它们也会一起收起。")),
        () => T("没有找到程序。先打开它的窗口，它就会出现在这里。"),
        n => n == 0 ? T("关闭") : PrivateOn ? T("放回来") : T("现在收起"),
        PrivateItems,
        SetPrivate,
        keys => { if (keys.Count > 0) TogglePrivate(); }));

    private IReadOnlyList<PickItem> PrivateItems()
    {
        var open = _ws.AllWindows()
            .Where(w => w.Exe.Length > 0 && !w.Exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            .GroupBy(w => w.Exe, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Exe: g.Key, Path: ProcessInfo.GetImagePath(g.First().Key.Pid), Count: g.Count())).ToList();
        var closed = _settings.PrivateApps.Where(e => !open.Any(o => o.Exe.Equals(e, StringComparison.OrdinalIgnoreCase))).Select(e => (Exe: e, Path: (string?)null, Count: 0));
        return open.Concat(closed)
            .Select(x => new PickItem(x.Exe, x.Path, ProgramLook.Name(x.Path, x.Exe), x.Count > 0 ? F($"{x.Count} 个窗口") : T("现在没有打开"),
                _settings.PrivateApps.Contains(x.Exe, StringComparer.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.On).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    internal string? SetPrivate(string exe, bool on)
    {
        exe = exe.Trim();
        // 商店应用的窗口都属于同一个外框程序，按程序名分不开。
        if (on && exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            return T("应用商店的应用共用一个外框程序，分不清是哪一个，不能单独收起。");
        string? error = Change(s =>
        {
            s.PrivateApps.RemoveAll(e => e.Equals(exe, StringComparison.OrdinalIgnoreCase));
            if (on) s.PrivateApps.Add(exe);
        });
        if (error is not null || !PrivateOn) return error;
        Run(() => // 排队做，连着勾几个也不会漏
        {
            if (on) HideAndMute();
            else
            {
                _aside.BackOnly(exe);
                _muter.Set(MustBeQuiet); // 这个程序的声音打开，其他的继续静音
            }
            return () => { };
        }, serial: _adjacentGate);
        return null;
    }

    /// <summary>收着的时候，名单里的程序又打开了窗口：尽快收走，不等它完全画好。在界面线程上调用。</summary>
    private void CatchPrivate(IntPtr hwnd)
    {
        if (!PrivateOn || ProcessInfo.GetImagePath(WindowApi.GetIdentity(hwnd).Pid) is not { } path || !IsPrivate(Path.GetFileName(path))) return;
        Task.Run(async () =>
        {
            // 窗口刚出现时 Windows 可能还不认得它，多试几次。
            foreach (int wait in new[] { 30, 120, 350, 800 })
            {
                await Task.Delay(wait);
                if (_exiting || !PrivateOn || !WindowApi.IsVisible(hwnd)) return;
                if (WindowApi.IsCloaked(hwnd)) continue; // 还没露出来，或者已经收走了
                var s = WindowApi.Snapshot(hwnd);
                if (!s.Process.IsKnown || !Win32WindowHost.Allowed(s)) return;
                if (WindowApi.ShapeExcludeReason(s) is not null) continue;
                try
                {
                    if (!_aside.Add(Win32WindowHost.KeyOf(s))) continue;
                }
                catch (Exception e) when (e is WorkspaceException or IOException or UnauthorizedAccessException or HiddenStoreUnreadableException or TimeoutException)
                {
                    continue;
                }
                _log.Write("private: new window put away");
                _ = _ui.BeginInvoke(() => _toast.Show(T("收起来了"), Say(T("刚打开的窗口也收起了。"), HowBack("private")), seconds: 3));
                return;
            }
        });
    }

    // ---------------- 共享屏幕前清场 ----------------

    /// <summary>只留当前窗口，其他的收起；已经清场时全部放回。</summary>
    public void ToggleShare()
    {
        if (_exiting) return;
        var front = ShareOn ? null : FrontWindow(); // 在按键这一刻取
        RunAside(() =>
        {
            if (ShareOn)
            {
                var (t, b) = EndShare();
                return () => _toast.Show(t, b, seconds: 3);
            }
            if (front is not { } key)
                return () => _toast.Show(T("要给别人看哪个窗口？"), T("先点一下它，再按快捷键。"), kind: Toast.Kind.Warning, seconds: 4);
            var (title, body, detail) = StartShare([key]);
            return () => _toast.Show(title, body, detail, seconds: 5);
        });
    }

    internal (string Title, string Body, string Detail) StartShare(IReadOnlyCollection<WindowKey> keep)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // TaskRoom 自己的窗口也不留；角标和便签在清场期间不显示。
        _ui.Invoke(() =>
        {
            if (_switcher.IsVisible) _switcher.Close();
            _settingsWindow?.Close();
        });
        _showing = keep.Select(k => Path.GetFileName(ProcessInfo.GetImagePath(k.Pid) ?? "")).Where(e => e.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        AsideResult r;
        try
        {
            r = _aside.HideOthers(keep);
            if (!PrivateOn && _settings.PrivateApps.Any(IsPrivate))
            {
                _privateByShare = true;
                HideAndMute();
            }
        }
        finally { AsideChanged(); }
        _log.Write($"share: on, keep={keep.Count} moved={r.Moved} failed={r.Failed} {sw.ElapsedMilliseconds}ms");
        return (T("清场了"),
            Say(r.Moved > 0 ? F($"收起了 {r.Moved} 个窗口。") : T("这个桌面上没有别的窗口要收。"),
                r.Failed > 0 ? F($"有 {r.Failed} 个 Windows 不让挪，还在原来的地方。") : "",
                HowBack("share")),
            keep.Count == 1 ? T("要留几个窗口：在托盘菜单里选「共享屏幕前清场…」。") : "");
    }

    internal (string Title, string Body) EndShare()
    {
        int n = 0;
        if (_privateByShare)
        {
            n = _aside.Back(AsideFor.Private);
            _muter.Set(null);
            _privateByShare = false;
        }
        n += _aside.Back(AsideFor.Share);
        _showing = [];
        AsideChanged();
        _log.Write($"share: off, back={n}");
        return (T("放回来了"), n > 0 ? F($"{n} 个窗口回到了原来的桌面。") : "");
    }

    /// <summary>选要留下哪几个窗口。</summary>
    public void OpenSharePicker()
    {
        if (ShareOn)
        {
            ToggleShare();
            return;
        }
        var keys = new Dictionary<string, WindowKey>();
        OpenPicker(new PickSpec(
            () => T("共享屏幕前清场"),
            () => Say(T("勾上要给别人看的窗口，其他的先收起来。"), HowBack("share")),
            () => T("这个桌面上没有窗口。"),
            n => n == 0 ? T("全部收起") : F($"只留这 {n} 个"),
            () =>
            {
                var here = _ws.AllWindows().Where(w => w.Here && !w.Aside).ToList();
                lock (keys)
                {
                    foreach (var w in here) keys[w.Key.ToString()] = w.Key;
                }
                return here.Select((w, i) =>
                {
                    string? path = ProcessInfo.GetImagePath(w.Key.Pid);
                    string program = ProgramLook.Name(path, w.Exe);
                    return new PickItem(w.Key.ToString(), path, w.Title.Length > 0 ? w.Title : program, program, On: i == 0); // 先勾上最前面的
                }).ToList();
            },
            Changed: null,
            chosen => RunAside(() =>
            {
                List<WindowKey> keep;
                lock (keys) keep = chosen.Select(k => keys[k]).ToList();
                var (title, body, detail) = StartShare(keep);
                if (keep.Count > 0) _host.Activate(keep[0]);
                return () => _toast.Show(title, body, detail, seconds: 4);
            })));
    }

    /// <summary>用户正在用的窗口；点的是对话框时，是它所属的窗口。</summary>
    private WindowKey? FrontWindow()
    {
        if (!_ws.UsesDesktops) return _host.Foreground();
        var h = WindowApi.Foreground();
        if (h == IntPtr.Zero) return null;
        var s = WindowApi.Snapshot(WindowApi.RootOwner(h));
        return s.Process.IsKnown && WindowApi.ShapeExcludeReason(s) is null && Win32WindowHost.Allowed(s) ? Win32WindowHost.KeyOf(s) : null;
    }

    // ---------------- 共用 ----------------

    private void OpenPicker(PickSpec spec)
    {
        if (_exiting) return;
        if (_switcher.IsVisible) _switcher.Close();
        _pickWindow?.Close();
        var w = _pickWindow = new PickWindow(spec);
        w.Closed += (_, _) => { if (_pickWindow == w) _pickWindow = null; };
        w.Open();
    }

    /// <summary>上一次还没做完又按：多半是电脑卡，以为没按上。不理它，不然会收起来又放回去。</summary>
    private void RunAside(Func<Action> work)
    {
        if (Interlocked.Exchange(ref _asideBusy, 1) == 1)
        {
            _log.Write("key: ignored, still putting windows away");
            return;
        }
        Run(() =>
        {
            try { return work(); }
            finally { Volatile.Write(ref _asideBusy, 0); }
        }, serial: _adjacentGate);
    }

    private void AsideChanged()
    {
        _asideNow = _aside.On;
        _ui.BeginInvoke(() =>
        {
            if (_exiting) return;
            _badge.Quiet = ShareOn;
            FollowWithNote(WindowApi.Foreground());
            _privateItem.Checked = PrivateOn;
            _shareItem.Checked = ShareOn;
        });
        RefreshState();
    }

    /// <summary>崩溃时用：只取消静音，不碰别的。</summary>
    public void Unmute() => _muter.UnmuteAll();

    /// <summary>
    /// 全部放回、取消静音。启动（上次意外退出的）、退出、注销和急救时用。返回放回了几个窗口。
    /// 出错也不抛出：退出时不能因为它停下来，留下的下次启动再放回。
    /// </summary>
    public int PutEverythingBack(string reason)
    {
        int n = 0;
        try
        {
            n = _aside.BackAll(close: _exiting);
            if (n > 0) _log.Write($"{reason}: {n} windows put back");
        }
        catch (Exception e)
        {
            _log.Write($"{reason}: put back failed {e.GetType().Name}: {e.Message}");
        }
        _muter.UnmuteAll();
        _privateByShare = false;
        _showing = [];
        AsideChanged();
        return n;
    }
}
