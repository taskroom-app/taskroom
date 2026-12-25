using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using TaskRoom.Core;
using TaskRoom.Win32;
using Forms = System.Windows.Forms;

namespace TaskRoom.App;

/// <summary>控制通道（taskroomctl）和看护进程。</summary>
internal sealed partial class AppController
{
    // ---------------- 控制通道 ----------------

    private CancellationTokenSource? _controlStop;

    /// <summary>开始接收 taskroomctl 的命令。返回问题说明，没有问题时为 null。</summary>
    public string? StartControlServer()
    {
        string name = ControlPipe.NameFor(_dataDir);
        _controlStop = new CancellationTokenSource();
        var token = _controlStop.Token;
        try
        {
            ControlPipe.CreateServer(name).Dispose(); // 先试一次，权限或名字有问题时马上知道
        }
        catch (Exception e)
        {
            _log.Write($"control: cannot create pipe {e.GetType().Name}: {e.Message}");
            return T("命令行控制（taskroomctl）不可用，快捷键和托盘不受影响。");
        }
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                NamedPipeServerStream server;
                try
                {
                    server = ControlPipe.CreateServer(name);
                    await server.WaitForConnectionAsync(token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception e)
                {
                    _log.Write($"control: accept failed {e.GetType().Name}: {e.Message}");
                    await Task.Delay(1000, CancellationToken.None);
                    continue;
                }
                _ = Task.Run(() => Serve(server), CancellationToken.None);
            }
        }, CancellationToken.None);
        return null;
    }

    private void StopControlServer() => _controlStop?.Cancel();

    private void Serve(NamedPipeServerStream server)
    {
        using (server)
        {
            try
            {
                var req = ControlPipe.ReadRequest(server);
                var (code, text) = Execute(req?.Args ?? []);
                ControlPipe.Write(server, new ControlPipe.Response(code, text));
            }
            catch (Exception e)
            {
                _log.Write($"control: serve failed {e.GetType().Name}: {e.Message}");
            }
        }
    }

    public const string ControlHelp = """
        用法：taskroomctl <命令> [参数]

          status                      当前项目、所有项目和藏起的窗口数
          switch <项目名>             切换到这个项目；不存在就新建（和切换框一样）
          prev / next                 切到上一个/下一个项目（按新建的顺序，首尾相接）
          back                        回到上一次用的项目，再来一次就切回去
          goto <编号>                 切到第几个项目，例如 goto 2
          note <项目名> [留言]        设置留言；不写留言 = 删除留言。项目名写 . 表示当前项目
          rename <项目名> <新名字>
          delete <项目名>             删除项目，它的窗口移到当前项目，不会被关闭
          pin <程序名>                让程序在所有项目都显示，例如 pin Spotify.exe
          unpin <程序名>
          move <窗口句柄> <项目名>    例如 move 0x1A2B3C 写周报
          windows                     列出当前项目里的窗口（句柄、程序、标题）
          group <项目名> <句柄>...    把当前项目里的几个窗口归到这个项目；不存在就新建
          carry prev|next <句柄>      把窗口带到上一个/下一个项目，并跟过去
          send <句柄>                 把窗口挪到上一次用的项目，留在原地
          undo                        撤销上一次挪窗口
          front                       最近跳到最前面的程序
          private [on|off]            不想让别人看到的程序：收起并静音 / 放回来；不写 = 看看有哪些
          private add|remove <程序名>
          share on [句柄]... | off    共享屏幕前清场，只留这几个窗口 / 放回来
          memo <程序名> [文字]        贴在程序上的便签；不写文字 = 看看写了什么
          badge on|off                显示或收起屏幕角标（和长按 Ctrl+Shift 一样）
          keys on|off                 要不要快捷键便签（跟角标一起出现）
          autostart [on|off]          查看、打开或关闭开机自动启动
          rescue                      急救：放回所有藏起的窗口
          open                        打开切换框
          exit                        放回所有窗口后退出 TaskRoom Free

        项目名里有空格时加引号，例如 switch "Q4 预算"。
        """;

    /// <summary>执行一条命令，返回退出码和要打印的文字。0 = 成功，2 = 用法错误，3 = 做不到。</summary>
    internal (int Code, string Text) Execute(string[] args)
    {
        if (_exiting) return (3, "TaskRoom Free 正在退出。");
        if (args.Length == 0 || args[0] is "help" or "-h" or "--help" or "/?") return (0, ControlHelp);
        string cmd = args[0].ToLowerInvariant();
        string Arg(int i, string what) => args.Length > i && args[i].Trim().Length > 0
            ? args[i].Trim()
            : throw new UsageException($"缺少{what}。");
        try
        {
            _log.Write($"control: {cmd}");
            switch (cmd)
            {
                case "status":
                    return (0, StatusText());

                case "switch":
                {
                    string name = string.Join(' ', args.Skip(1)).Trim();
                    if (name.Length == 0) throw new UsageException("缺少项目名。");
                    string? id = _ws.FindIdByName(name);
                    var r = TimedSwitch(() => id is null ? _ws.CreateAndSwitch(name) : _ws.SwitchTo(id));
                    _ui.BeginInvoke(() => SwitchToast(r, id is null));
                    var sb = new StringBuilder();
                    sb.AppendLine(id is null ? $"已新建并切换到「{r.ProjectName}」" : $"已切换到「{r.ProjectName}」");
                    if (r.Note.Length > 0) sb.AppendLine($"留言：{r.Note}");
                    foreach (var d in SwitchDetail(r)) sb.AppendLine(d);
                    return (r.FailedToHide.Count + r.FailedToShow.Count > 0 ? 1 : 0, sb.ToString().TrimEnd());
                }

                case "carry" or "send": // carry prev|next <句柄>：把窗口带到上一个/下一个项目；send <句柄>：挪到上一次用的项目，人不动
                {
                    bool send = cmd == "send";
                    if (send ? args.Length != 2 : args.Length < 3 || args[1] is not ("prev" or "next"))
                        return (2, send ? "用法：send <窗口句柄>" : "用法：carry prev|next <窗口句柄>");
                    string h = args[^1];
                    if (!long.TryParse(h.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? h[2..] : h, NumberStyles.HexNumber, null, out long hwnd))
                        throw new UsageException($"「{h}」不是窗口句柄，例如 0x1A2B3C。");
                    if (!WindowApi.Exists((IntPtr)hwnd)) return (3, $"找不到窗口 {h}。");
                    var snap = WindowApi.Snapshot((IntPtr)hwnd);
                    if (!snap.Process.IsKnown) return (3, $"读不到窗口 {h} 的进程信息，不能管理它。");
                    WindowKey? key = Win32WindowHost.KeyOf(snap);
                    (int code, string title, string body) r;
                    lock (_adjacentGate) r = send ? Send(key) : Carry(key, args[1] == "next" ? +1 : -1);
                    if (send && GuideCovers) _ui.Invoke(() => TellGuideSent(r.code, r.title, r.body));
                    else if (send) RefreshState();
                    return (r.code, r.title + (r.body.Length > 0 ? "\n" + r.body : ""));
                }

                case "undo":
                {
                    (int code, string title, string body) r;
                    lock (_adjacentGate) r = Undo();
                    RefreshState();
                    return (r.code, r.title + (r.body.Length > 0 ? "\n" + r.body : ""));
                }

                case "front":
                {
                    string text = _ui.Invoke(FrontText);
                    return (0, text.Length > 0 ? text : "还没有记录。");
                }

                case "prev" or "next" or "back" or "goto":
                {
                    int number = 0;
                    if (cmd == "goto" && !int.TryParse(Arg(1, "编号"), out number)) throw new UsageException("goto 后面写编号，例如 goto 2。");
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    SwitchResult? r;
                    lock (_adjacentGate) r = cmd switch
                    {
                        "goto" => _ws.SwitchToNumber(number),
                        "back" => _ws.SwitchBack(),
                        _ => _ws.SwitchAdjacent(cmd == "next" ? +1 : -1),
                    };
                    if (r is null) return (3, cmd == "goto" ? $"没有第 {number} 个项目。" : "只有一个项目，先用 switch <项目名> 新建一个。");
                    LogSwitch(r, sw);
                    string strip = ProjectStrip(r);
                    _ui.BeginInvoke(() => SwitchToast(r, created: false, strip));
                    var sb = new StringBuilder();
                    sb.AppendLine($"已切换到「{r.ProjectName}」　{strip}");
                    if (r.Note.Length > 0) sb.AppendLine($"留言：{r.Note}");
                    foreach (var d in SwitchDetail(r)) sb.AppendLine(d);
                    return (r.FailedToHide.Count + r.FailedToShow.Count > 0 ? 1 : 0, sb.ToString().TrimEnd());
                }

                case "note":
                {
                    string id = ProjectId(Arg(1, "项目名"));
                    string note = string.Join(' ', args.Skip(2));
                    _ws.SetNote(id, note);
                    return (0, note.Trim().Length == 0 ? $"已删除「{NameOf(id)}」的留言。" : $"已保存「{NameOf(id)}」的留言。");
                }

                case "rename":
                {
                    string id = ProjectId(Arg(1, "项目名"));
                    string newName = Arg(2, "新名字");
                    _ws.Rename(id, newName);
                    RefreshState();
                    return (0, $"已重命名为「{newName}」。");
                }

                case "delete":
                {
                    string id = ProjectId(Arg(1, "项目名"));
                    string name = NameOf(id);
                    int moved = _ws.Delete(id);
                    RefreshState();
                    return (0, moved == 0 ? $"已删除「{name}」。" : $"已删除「{name}」，{moved} 个窗口移到了当前项目。");
                }

                case "pin" or "unpin":
                {
                    string exe = Arg(1, "程序名（例如 Spotify.exe）");
                    if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
                    bool want = cmd == "pin";
                    if (_ws.IsAlwaysVisible(exe) == want)
                        return (0, want ? $"{exe} 已经在所有项目都显示。" : $"{exe} 本来就不是常显。");
                    _ws.ToggleAlwaysVisible(exe);
                    return (0, want ? $"{exe} 现在在所有项目都显示。" : $"{exe} 不再常显，它的窗口归入当前项目。");
                }

                case "move":
                {
                    string h = Arg(1, "窗口句柄");
                    string id = ProjectId(Arg(2, "项目名"));
                    if (!long.TryParse(h.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? h[2..] : h, NumberStyles.HexNumber, null, out long hwnd))
                        throw new UsageException($"「{h}」不是窗口句柄。句柄可以用 taskroomctl windows 查看，例如 0x1A2B3C。");
                    if (!WindowApi.Exists((IntPtr)hwnd)) return (3, $"找不到窗口 {h}。");
                    var s = WindowApi.Snapshot((IntPtr)hwnd);
                    if (!s.Process.IsKnown) return (3, $"读不到窗口 {h} 的进程信息（可能是管理员程序），不能管理它。");
                    bool hidden = _moves.MoveOne(Win32WindowHost.KeyOf(s), id);
                    return (0, !hidden ? $"已归入「{NameOf(id)}」。"
                        : _ws.UsesDesktops ? $"已挪到「{NameOf(id)}」的桌面。" : $"已移到「{NameOf(id)}」并藏起。");
                }

                case "timing": // 开发用：在进程内计时，不写进帮助
                {
                    var sb = new StringBuilder();
                    void T(string what, Action a)
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        a();
                        sb.AppendLine($"{what,-28} {sw.Elapsed.TotalMilliseconds,7:F1} ms");
                    }
                    T("CurrentProjectName (desktops)", () => _ = _ws.CurrentProjectName);
                    T("ProjectNamesInOrder", () => _ = _ws.ProjectNamesInOrder);
                    System.Threading.Thread.Sleep(1600); // 让窗口清点的缓存过期
                    T("ListProjects (full, cold)", () => _ = _ws.ListProjects());
                    T("ListProjects (cached)", () => _ = _ws.ListProjects());
                    T("CurrentProjectWindows (cached)", () => _ = _ws.CurrentProjectWindows());
                    return (0, sb.ToString().TrimEnd());
                }

                case "windows":
                {
                    var list = _ws.CurrentProjectWindows();
                    if (list.Count == 0) return (0, $"「{_ws.CurrentProjectName}」里没有可见的窗口。");
                    return (0, string.Join("\n", list.Select(w => $"{w.Key}  {w.Exe}  {w.Title}")));
                }

                case "group":
                {
                    string name = Arg(1, "项目名");
                    if (args.Length < 3) throw new UsageException("缺少窗口句柄。用 taskroomctl windows 查看。");
                    var keys = new List<WindowKey>();
                    foreach (string h in args.Skip(2))
                    {
                        if (!long.TryParse(h.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? h[2..] : h, NumberStyles.HexNumber, null, out long hwnd))
                            throw new UsageException($"「{h}」不是窗口句柄，例如 0x1A2B3C。");
                        if (!WindowApi.Exists((IntPtr)hwnd)) return (3, $"找不到窗口 {h}。");
                        var s = WindowApi.Snapshot((IntPtr)hwnd);
                        if (!s.Process.IsKnown) return (3, $"读不到窗口 {h} 的进程信息，不能管理它。");
                        keys.Add(Win32WindowHost.KeyOf(s));
                    }
                    string? err = MoveWindows(keys, null, name, out string message);
                    return err is null ? (0, message) : (3, err);
                }

                case "private":
                {
                    string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "";
                    if (sub is "add" or "remove")
                    {
                        string exe = Arg(2, "程序名（例如 Spotify.exe）");
                        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
                        return _ui.Invoke(() => SetPrivate(exe, sub == "add")) is { } bad ? (3, bad) : (0, sub == "add" ? $"{exe} 已经加上。" : $"{exe} 已经去掉。");
                    }
                    if (sub.Length == 0)
                        return (0, $"{(PrivateOn ? "收着" : "没有收")}，{_aside.Count} 个窗口收着。\n{(_settings.PrivateApps.Count == 0 ? "还没有选程序。" : string.Join("\n", _settings.PrivateApps))}");
                    if (sub is not ("on" or "off")) throw new UsageException("private 后面写 on、off、add 或 remove。");
                    if (sub == "on" && _settings.PrivateApps.Count == 0) return (3, "还没有选程序，先用 private add <程序名>。");
                    if (sub == "on" == PrivateOn) return (0, PrivateOn ? "已经收着了。" : "本来就没有收。");
                    lock (_adjacentGate)
                    {
                        var (title, body) = sub == "on" ? StartPrivate() : EndPrivate();
                        return (0, title + "\n" + body);
                    }
                }

                case "share":
                {
                    string sub = Arg(1, "on 或 off").ToLowerInvariant();
                    if (sub is not ("on" or "off")) throw new UsageException("share 后面写 on 或 off。");
                    if (sub == "on" == ShareOn) return (0, ShareOn ? "已经清场了。" : "本来就没有清场。");
                    var keep = new List<WindowKey>();
                    foreach (string h in args.Skip(2))
                    {
                        if (!long.TryParse(h.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? h[2..] : h, NumberStyles.HexNumber, null, out long hwnd))
                            throw new UsageException($"「{h}」不是窗口句柄，例如 0x1A2B3C。");
                        if (!WindowApi.Exists((IntPtr)hwnd)) return (3, $"找不到窗口 {h}。");
                        keep.Add(Win32WindowHost.KeyOf(WindowApi.Snapshot((IntPtr)hwnd)));
                    }
                    lock (_adjacentGate)
                    {
                        if (sub == "off")
                        {
                            var (t, b) = EndShare();
                            return (0, t + "\n" + b);
                        }
                        var (title, body, _) = StartShare(keep);
                        return (0, title + "\n" + body);
                    }
                }

                case "places": // 仅供测试：马上看一眼窗口的位置
                    LookAtPlaces(TimeSpan.Zero);
                    return (0, WindowPlaces.Arrangement());

                case "memo":
                {
                    string exe = Arg(1, "程序名（例如 EXCEL.EXE）");
                    if (exe is "at" or "read" or "do") // 仅供测试：memo at <句柄>（当作它在最前面）、read、do <动作> [文字]
                        return (0, _ui.Invoke(() =>
                        {
                            if (exe == "at") FollowWithNote((IntPtr)Convert.ToInt64(Arg(2, "句柄"), 16));
                            if (exe == "do") _noteWindow?.Do(Arg(2, "动作"), string.Join(' ', args.Skip(3)));
                            return _noteWindow?.Read() ?? "hidden";
                        }));
                    if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe += ".exe";
                    string text = string.Join(' ', args.Skip(2)).Trim();
                    return (0, _ui.Invoke(() =>
                    {
                        if (text.Length == 0) return _notes.Of(exe)?.Text ?? $"{exe} 上没有便签。";
                        var n = _notes.Of(exe) ?? new AppNote { Exe = exe };
                        n.Text = text;
                        SaveNote(n);
                        return $"已经贴在 {exe} 上，它在最前面时会出现。";
                    }));
                }

                case "badge":
                {
                    string v = Arg(1, "on 或 off").ToLowerInvariant();
                    if (v is "hold" or "back" or "full" or "unfull") // 仅供测试：当作长按了 Ctrl+Shift、长按后又按了别的键、有程序全屏
                    {
                        if (v.EndsWith("full"))
                        {
                            Badge.TestFullScreen = v == "full";
                            return (0, "");
                        }
                        _ui.Invoke(v == "hold" ? OnBadgeHold : OnBadgeHoldTakenBack);
                        return (0, _badge.Shown ? "on" : "off");
                    }
                    if (v is not ("on" or "off")) throw new UsageException("badge 后面写 on 或 off。");
                    _ui.Invoke(() => SetBadge(v == "on"));
                    return (0, v == "on" ? "角标已显示。" : "角标已收起。");
                }

                case "keys":
                {
                    string v = Arg(1, "on 或 off").ToLowerInvariant();
                    if (v is "read" or "close" or "drag") // 仅供测试：read、close（点 ×）、drag <右> <下>
                        return (0, _ui.Invoke(() =>
                        {
                            if (v == "close") CloseKeysCard();
                            if (v == "drag") _keysCard?.Drag(double.Parse(Arg(2, "横向"), CultureInfo.InvariantCulture), double.Parse(Arg(3, "纵向"), CultureInfo.InvariantCulture));
                            return _keysCard?.Read() ?? "hidden";
                        }));
                    if (v is not ("on" or "off")) throw new UsageException("keys 后面写 on 或 off。");
                    if (_ui.Invoke(() => SetKeysCard(v == "on")) is { } bad) return (3, bad);
                    return (0, v == "on" ? "快捷键便签已显示。" : "快捷键便签已关掉。");
                }

                case "autostart":
                {
                    if (args.Length < 2)
                        return (0, Autostart.Get() switch
                        {
                            Autostart.State.On => "开机自动启动：已打开。",
                            Autostart.State.OtherPath => $"开机自动启动：登记的是另一个位置的 TaskRoom Free（{Autostart.Registered()}）。用 autostart on 改成现在这个。",
                            _ => "开机自动启动：没有打开。",
                        });
                    return args[1].ToLowerInvariant() switch
                    {
                        "on" => (0, SetAutostart(true)),
                        "off" => (0, SetAutostart(false)),
                        _ => throw new UsageException("autostart 后面写 on 或 off。"),
                    };
                }

                case "rescue":
                {
                    int n = RescueNow();
                    return (0, n == 0 ? "没有藏起的窗口。" : $"已放回 {n} 个窗口。");
                }

                case "open":
                    _ui.BeginInvoke(OpenSwitcher);
                    return (0, "已打开切换框。");

                case "activate": // 又点了一次 TaskRoom 的图标，不写进帮助
                    _ui.BeginInvoke(ComeForward);
                    return (0, "");

                case "tray": // 仅供测试：tray read | lang <语言>：托盘菜单里的字；点「Languages」里的一项
                    return (0, _ui.Invoke(() =>
                    {
                        if (Arg(1, "操作") == "lang") PickLanguage(args.Length > 2 ? args[2] : "");
                        _languageMenu.Check(_settings.Language);
                        static string Line(Forms.ToolStripItem i) => $"{(i.Font.Bold ? "*" : "")}{i.Text}{(i is Forms.ToolStripMenuItem { Checked: true } ? " [x]" : "")}";
                        return string.Join('\n', _tray.ContextMenuStrip!.Items.Cast<Forms.ToolStripItem>().Select(Line))
                            + "\n> " + string.Join(" | ", _languageMenu.Item.DropDownItems.Cast<Forms.ToolStripItem>().Select(Line));
                    }));

                case "guide": // 仅供测试：guide [open | main | quiet | name <名字> | lang <语言>]，返回现在这一页的字
                    if (Arg(1, "操作") is "open") _ui.Invoke(OpenGuide);
                    else if (args[1] == "lang") _ui.Invoke(() => ((IGuideActions)this).SetLanguage(Arg(2, "语言")));
                    else if (_guide is { } guide) _ui.Invoke(() =>
                    {
                        switch (args[1])
                        {
                            case "main": guide.OnMain(null, null); break;
                            case "quiet": guide.OnQuiet(null, null); break;
                            case "name": guide.TypeName(Arg(2, "名字")); break;
                        }
                    });
                    return (0, _ui.Invoke(() => _guide?.Read() ?? "closed"));

                case "exit":
                    _ui.BeginInvoke(Exit);
                    return (0, "TaskRoom Free 正在放回所有窗口并退出。");

                default:
                    return (2, $"没有「{args[0]}」这个命令。\n\n{ControlHelp}");
            }
        }
        catch (UsageException e)
        {
            return (2, e.Message + "\n\n" + ControlHelp);
        }
        catch (WorkspaceException e)
        {
            return (3, e.Message);
        }
        catch (HiddenStoreUnreadableException)
        {
            return (3, "隐藏记录无法读取，为了不丢窗口，这次什么都没做。");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException)
        {
            return (3, "操作没有完成：" + e.Message);
        }
    }

    private sealed class UsageException(string message) : Exception(message);

    private string ProjectId(string name)
    {
        if (name == ".") return _ws.CurrentProjectId;
        return _ws.FindIdByName(name) ?? throw new WorkspaceException($"没有叫「{name}」的项目。用 taskroomctl status 查看所有项目。");
    }

    private string StatusText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"当前项目：{_ws.CurrentProjectName}");
        sb.AppendLine($"快捷键：切换 {SwitcherKeyText}，急救 {RescueKeyText}，上一个/下一个 {AdjacentKeysText}，带窗口过去 {CarryKeysText}，只挪窗口 {SendKeyText}，撤销挪窗口 {_undoKey?.Text ?? "（没有快捷键）"}");
        sb.AppendLine($"　　　　来回切 {_backKey?.Text ?? "（没有）"}，按编号跳 {(NumberKeysText.Length > 0 ? NumberKeysText : _yieldNumbers ? "（前台程序要用数字键，先让给它）" : "（没有）")}");
        sb.AppendLine((_ws.UsesDesktops ? "方式：每个项目是一个 Windows 桌面" : "方式：藏窗口"));
        sb.AppendLine($"看护进程：{(WatchdogAlive ? "运行中" : "没有运行")}");
        sb.AppendLine($"开机自动启动：{SafeAutostartState() switch { Autostart.State.On => "已打开", Autostart.State.OtherPath => "登记的是另一个位置的 TaskRoom", null => "读不到", _ => "没有打开" }}");
        int hidden;
        try
        {
            hidden = new HiddenWindowStore(_dataDir).Load().Windows.Count(r => r.OwnerHwnd == 0);
        }
        catch (HiddenStoreUnreadableException)
        {
            hidden = -1;
        }
        sb.AppendLine(hidden < 0 ? "藏起的窗口：记录无法读取" : $"藏起的窗口：{hidden} 个");
        var pins = _ws.AlwaysVisibleExes;
        if (pins.Count > 0) sb.AppendLine($"在所有项目都显示：{string.Join("、", pins)}");
        sb.AppendLine();
        sb.AppendLine("项目：");
        foreach (var p in _ws.ListProjects())
        {
            sb.Append(p.IsCurrent ? "  * " : "    ").Append(p.Name).Append($"  （{p.WindowCount} 个窗口）");
            if (p.Note.Length > 0) sb.Append("  留言：").Append(p.Note);
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    // ---------------- 看护进程 ----------------

    private readonly Lock _watchdogGate = new();
    private Process? _watchdog;
    private readonly Queue<DateTime> _watchdogStarts = new();
    private bool _watchdogStopped;

    private bool WatchdogAlive
    {
        get { lock (_watchdogGate) return _watchdog is { HasExited: false }; }
    }

    /// <summary>启动看护进程：TaskRoom 被强行结束或崩溃时，由它放回所有窗口。返回问题说明，没有问题时为 null。</summary>
    public string? StartWatchdog()
    {
        lock (_watchdogGate)
        {
            if (_watchdogStopped) return null;
            string exe = Path.Combine(AppContext.BaseDirectory, "TaskRoom.Watchdog.exe");
            if (!File.Exists(exe))
            {
                _log.Write("watchdog: exe missing");
                return T("找不到看护进程 TaskRoom.Watchdog.exe。TaskRoom Free 照常工作，但如果它被强行结束，要等下次启动才能放回窗口。");
            }

            // 10 分钟内最多重启 5 次，避免反复崩溃时不停地拉起。
            while (_watchdogStarts.Count > 0 && DateTime.UtcNow - _watchdogStarts.Peek() > TimeSpan.FromMinutes(10)) _watchdogStarts.Dequeue();
            if (_watchdogStarts.Count >= 5)
            {
                _log.Write("watchdog: restarted too often, giving up");
                return T("看护进程反复退出，已停止重启它。TaskRoom Free 照常工作，但如果它被强行结束，要等下次启动才能放回窗口。");
            }
            _watchdogStarts.Enqueue(DateTime.UtcNow);

            long start = ProcessInfo.GetStartTime((uint)Environment.ProcessId);
            var psi = new ProcessStartInfo(exe, ["--watch", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), start.ToString(CultureInfo.InvariantCulture)])
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.Environment["TASKROOM_DATA_DIR"] = _dataDir;
            try
            {
                var p = Process.Start(psi)!;
                p.EnableRaisingEvents = true;
                p.Exited += (_, _) => OnWatchdogExited(p);
                _watchdog = p;
                _log.Write($"watchdog: started pid={p.Id}");
                return null;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                _log.Write($"watchdog: start failed {e.Message}");
                return T("看护进程没能启动。TaskRoom Free 照常工作，但如果它被强行结束，要等下次启动才能放回窗口。");
            }
        }
    }

    private void OnWatchdogExited(Process p)
    {
        lock (_watchdogGate)
        {
            if (_watchdogStopped || !ReferenceEquals(p, _watchdog)) return;
        }
        _log.Write($"watchdog: exited unexpectedly code={SafeExitCode(p)}");
        string? problem = StartWatchdog();
        if (problem is not null) _ui.BeginInvoke(() => _toast.Show(T("看护进程停了"), problem, kind: Toast.Kind.Warning, seconds: 10));
    }

    private static string SafeExitCode(Process p)
    {
        try { return p.ExitCode.ToString(CultureInfo.InvariantCulture); }
        catch (InvalidOperationException) { return "?"; }
    }

    /// <summary>
    /// 正常退出时调用：只是不再重启它。看护进程会看到 TaskRoom 退出，
    /// 如果还有没放回的窗口（例如某个程序当时没响应），它会再试一次。
    /// </summary>
    private void StopWatchdog()
    {
        lock (_watchdogGate) _watchdogStopped = true;
    }
}
