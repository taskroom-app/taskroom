using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.Tests;

/// <summary>来回切、按编号跳、挪窗口和撤销、长按等。两种管理方式都测。</summary>
public static class ExtrasTests
{
    private static (FakeDesktopHost host, MemoryProjectStore store, DesktopSpace ds) Desktops(MemoryProjectStore? store = null, FakeDesktopHost? host = null)
    {
        host ??= new FakeDesktopHost();
        store ??= new MemoryProjectStore();
        long t = 0;
        return (host, store, new DesktopSpace(host, store, () => DateTimeOffset.UnixEpoch.AddMinutes(++t)));
    }

    private static (FakeWindowHost host, MemoryProjectStore store, Workspace ws) Hide()
    {
        var host = new FakeWindowHost();
        var store = new MemoryProjectStore();
        long t = 0;
        return (host, store, new Workspace(host, store, () => DateTimeOffset.UnixEpoch.AddMinutes(++t)));
    }

    public static void 完整版在运行时看得出来_退出后也看得出来()
    {
        string packages = Path.Combine(Path.GetTempPath(), "TaskRoomTests-" + Guid.NewGuid().ToString("N"));
        string data = Path.Combine(packages, "HenriWang.TaskRoom_test", "LocalState");
        try
        {
            Assert.True(!AppInstance.StoreVersionRunning(packages), "没有这个文件夹");
            Directory.CreateDirectory(data);
            Assert.True(!AppInstance.StoreVersionRunning(packages), "装了，没有运行");
            using (var ready = new ManualResetEventSlim())
            using (var done = new ManualResetEventSlim())
            {
                // 互斥体按线程占有，所以要在另一个线程上假装完整版。
                var other = new Thread(() =>
                {
                    using var mutex = new Mutex(true, AppInstance.MutexName(data));
                    ready.Set();
                    done.Wait();
                    mutex.ReleaseMutex();
                });
                other.Start();
                ready.Wait();
                Assert.True(AppInstance.StoreVersionRunning(packages), "正在运行");
                done.Set();
                other.Join();
            }
            Assert.True(!AppInstance.StoreVersionRunning(packages), "退出以后");
        }
        finally
        {
            if (Directory.Exists(packages)) Directory.Delete(packages, recursive: true);
        }
    }

    public static void 来回切_在最近两个项目之间跳_按编号跳到固定位置()
    {
        foreach (IProjectSpace s in new IProjectSpace[] { Desktops().ds, Hide().ws })
        {
            string which = s.UsesDesktops ? "桌面：" : "藏窗口：";
            Assert.True(s.SwitchBack() is null, which + "只有一个项目时没有可切的");
            s.CreateAndSwitch("B");
            s.CreateAndSwitch("C");
            Assert.Equal("B", s.SwitchBack()!.ProjectName, which + "回到 B");
            Assert.Equal("C", s.SwitchBack()!.ProjectName, which + "再回到 C");
            Assert.Equal(Workspace.DefaultProjectName, s.SwitchToNumber(1)!.ProjectName, which + "第 1 个");
            Assert.Equal("C", s.SwitchBack()!.ProjectName, which + "从 1 回到 C");
            Assert.Equal("B", s.SwitchToNumber(2)!.ProjectName, which + "第 2 个");
            Assert.True(s.SwitchToNumber(4) is null && s.SwitchToNumber(0) is null, which + "没有的编号");
            var o = s.Order();
            Assert.True(o.CurrentIndex == 1 && o.Current.Name == "B" && o.Projects.Count == 3, which + "顺序");
        }
    }

    public static void 来回切_用户自己用系统快捷键切过也算()
    {
        var (host, _, ds) = Desktops();
        ds.CreateAndSwitch("B");
        ds.CreateProject("C");
        ds.SwitchToNumber(1);
        host.CurrentDesktop = host.DesktopList[2]; // Win+Ctrl+→
        Assert.Equal("C", ds.Order().Current.Name, "跟上");
        Assert.Equal(Workspace.DefaultProjectName, ds.SwitchBack()!.ProjectName, "回到切走前的那个");
    }

    public static void 长按_按够时间才算_按过别的键不算_每次只算一次()
    {
        // 每 30 毫秒看一次；返回第几毫秒触发，没触发为 -1。
        static int Run(HoldDetector d, ref int t, int ms, bool down, Func<int, bool>? other = null)
        {
            int fired = -1;
            for (int start = t; t < start + ms; t += 30)
                if (d.Update(TimeSpan.FromMilliseconds(t), down, other?.Invoke(t - start) ?? false) == HoldEvent.Held)
                {
                    Assert.Equal(-1, fired, "按住一次只触发一次");
                    fired = t - start;
                }
            return fired;
        }

        var d = new HoldDetector(TimeSpan.FromMilliseconds(800));
        int t = 0;
        Assert.Equal(-1, Run(d, ref t, 300, false), "没按");
        Assert.Equal(-1, Run(d, ref t, 600, true), "按得不够久");
        Assert.Equal(-1, Run(d, ref t, 90, false), "松手");
        Assert.Equal(810, Run(d, ref t, 5000, true), "按够了，一直按着也只算一次");
        Run(d, ref t, 90, false);
        Assert.Equal(810, Run(d, ref t, 900, true), "第二次长按");
        Run(d, ref t, 90, false);
        Assert.Equal(-1, Run(d, ref t, 3000, true, ms => ms is >= 300 and < 360), "Ctrl+Shift+T 之后继续按着也不算");
        Run(d, ref t, 90, false);
        Assert.Equal(-1, Run(d, ref t, 3000, true, ms => ms == 0), "先按着别的键再按 Ctrl+Shift 不算");
        Run(d, ref t, 90, false);

        // 中间有一阵没查看（例如电脑刚睡醒），不能把那段时间算进去。
        Run(d, ref t, 300, true);
        t += 60_000;
        Assert.Equal(810, Run(d, ref t, 2000, true), "隔了很久，重新计时");
        Run(d, ref t, 90, false);

        // 按够以后没松手，又按了 Alt+Z：收回一次。松手后再按别的键不收回。
        var all = new List<(int, HoldEvent)>();
        for (int ms = 0; ms <= 3000; ms += 30, t += 30)
            if (d.Update(TimeSpan.FromMilliseconds(t), down: true, otherKey: ms >= 1500) is var e and not HoldEvent.None) all.Add((ms, e));
        Assert.Equal("(810, Held) (1500, TakenBack)", string.Join(" ", all), "长按后接着按别的键，收回一次");
        Run(d, ref t, 90, false);
        Assert.Equal(810, Run(d, ref t, 900, true), "再长按一次");
        Assert.Equal(HoldEvent.None, d.Update(TimeSpan.FromMilliseconds(t += 30), down: false, otherKey: true), "已经松手，不收回");
        t += 30;
        Assert.Equal(HoldEvent.None, d.Update(TimeSpan.FromMilliseconds(t), down: true, otherKey: true), "松手后重新按的组合键，不收回上一次");
    }

    public static void 不是TaskRoom切的桌面变化_才通知()
    {
        var (host, _, ds) = Desktops();
        var seen = new List<string>();
        TimeSpan? lastAfter = null;
        ds.SwitchedOutside = (from, to, after) => { seen.Add($"{from}->{to}"); lastAfter = after; };

        ds.CreateAndSwitch("B");
        ds.SwitchBack();
        ds.SwitchToNumber(2);
        ds.SwitchAdjacent(1);
        ds.Order();
        Assert.Equal("", string.Join(" ", seen), "TaskRoom 自己切的不通知");

        host.CurrentDesktop = host.DesktopList[1]; // 相当于用户按了 Win+Ctrl+→
        ds.Order();
        ds.Order();
        ds.ListProjects();
        Assert.Equal("1->2", string.Join(" ", seen), "通知一次，不重复");
        Assert.True(lastAfter > TimeSpan.Zero, "带上离 TaskRoom 上次切换多久");

        ds.SwitchBack();
        Assert.Equal("1->2", string.Join(" ", seen), "TaskRoom 切回来不通知");

        host.CurrentDesktop = host.DesktopList[1];
        ds.Order();
        host.DesktopList.RemoveAt(1); // 用户删掉了当前桌面，系统退回第一个
        host.CurrentDesktop = host.DesktopList[0];
        ds.Order();
        Assert.Equal("1->2 1->2 0->1", string.Join(" ", seen), "原来的桌面已经没了");
    }

    public static void 切换不等硬盘_后台写的旧数据不会盖掉新的()
    {
        var host = new FakeDesktopHost();
        var store = new MemoryProjectStore();
        var later = new List<Action>();
        long t = 0;
        var ds = new DesktopSpace(host, store, () => DateTimeOffset.UnixEpoch.AddMinutes(++t), later.Add);
        void RunLater() { var l = later.ToList(); later.Clear(); l.ForEach(a => a()); }

        ds.CreateAndSwitch("B");
        ds.CreateAndSwitch("C");
        string c = ds.CurrentProjectId;
        ds.SetNote(c, "写到第三章");
        ds.ToggleAlwaysVisible("app.exe");
        RunLater();

        int before = store.SaveCount;
        for (int k = 0; k < 6; k++) ds.SwitchBack();
        Assert.Equal(before, store.SaveCount, "切换时不写盘");
        Assert.Equal(1, later.Count, "连着切只排一次写盘");
        ds.SwitchBack();
        string now = ds.CurrentProjectId;
        RunLater();
        Assert.Equal(before + 1, store.SaveCount, "后台写一次");
        Assert.Equal(now, store.Saved!.CurrentProjectId, "写的是最后的样子");

        // 写出去的是完整的一份，重新打开后什么都在。
        var again = new DesktopSpace(host, store, () => DateTimeOffset.UnixEpoch.AddMinutes(++t), later.Add);
        Assert.Equal("写到第三章", again.ListProjects().Single(p => p.Id == c).Note, "留言");
        Assert.True(again.IsAlwaysVisible("app.exe"), "常显");
        RunLater();
        ds.SwitchBack();
        ds.SetNote(c, "新留言"); // 马上写盘，比排着的那次早写
        RunLater();
        Assert.Equal("新留言", store.Saved!.Projects.Single(p => p.Id == c).Note, "后台那次没有盖掉它");
    }

    public static void 上一个下一个_连按合成一次_直接到位()
    {
        foreach (IProjectSpace s in new IProjectSpace[] { Desktops().ds, Hide().ws })
        {
            string which = s.UsesDesktops ? "桌面：" : "藏窗口：";
            foreach (var n in new[] { "B", "C", "D" }) s.CreateAndSwitch(n); // 默认 B C D，现在在 D
            Assert.Equal("B", s.SwitchAdjacent(2)!.ProjectName, which + "往后两个，绕回开头");
            Assert.Equal("C", s.SwitchAdjacent(-3)!.ProjectName, which + "往前三个，绕到后面");
            Assert.Equal("C", s.SwitchAdjacent(4)!.ProjectName, which + "转一整圈回到原地");
        }
        var (host, _, ds) = Desktops();
        ds.CreateAndSwitch("B");
        int calls = host.SwitchCalls;
        var r = ds.SwitchAdjacent(2)!;
        Assert.Equal(calls, host.SwitchCalls, "回到原地时不动桌面");
        Assert.Equal(1, r.Order!.CurrentIndex, "结果里带着位置");
    }

    public static void 只挪窗口_去上一次用的项目_人不动_再挪一次就回来()
    {
        var (host, _, ds) = Desktops();
        Assert.True(ds.BackProjectId is null, "只有一个项目时没有去处");
        string home = ds.CurrentProjectId;
        ds.CreateAndSwitch("B");
        string b = ds.CurrentProjectId;
        ds.CreateAndSwitch("C");
        ds.SwitchTo(home);
        ds.SwitchTo(b);
        ds.SwitchTo(home); // 现在在「默认」，上一次用的是 B，不是最后新建的 C
        Assert.Equal(b, ds.BackProjectId, "上一次用的");

        var w = host.Open("word.exe");
        var other = host.Open("chrome.exe");
        int calls = host.SwitchCalls;
        var r = ds.MoveWindows([w.Key], ds.BackProjectId!);
        Assert.Equal(1, r.Moved, "挪过去了");
        Assert.Equal(b, ds.ProjectOf(w.Key), "窗口在 B");
        Assert.Equal(home, ds.ProjectOf(other.Key), "别的窗口不动");
        Assert.Equal(home, ds.CurrentProjectId, "人还在原来的项目");
        Assert.Equal(calls, host.SwitchCalls, "没有切换桌面");
        Assert.Equal(b, ds.BackProjectId, "去处不变，接着挪也去 B");

        ds.SwitchBack();
        Assert.Equal(b, ds.CurrentProjectId, "来回切去的是同一个项目");
        ds.MoveWindows([w.Key], ds.BackProjectId!);
        Assert.Equal(home, ds.ProjectOf(w.Key), "在那边再挪一次就回来");
    }

    public static void 撤销挪窗口_桌面方式()
    {
        var (host, _, ds) = Desktops();
        var moves = new MoveHistory(ds);
        Assert.Equal(UndoState.Nothing, moves.Undo().State, "还没挪过");
        string home = ds.CurrentProjectId;
        ds.CreateAndSwitch("B");
        string b = ds.CurrentProjectId;
        ds.SwitchTo(home);
        var w1 = host.Open("word.exe");
        var w2 = host.Open("excel.exe");
        var w3 = host.Open("chrome.exe");

        // 挪两次，倒着撤销两次。
        moves.Move([w1.Key], b);
        moves.Move([w2.Key, w3.Key], b);
        var u = moves.Undo();
        Assert.Equal(UndoState.Done, u.State, "撤销第二次");
        Assert.Equal(2, u.Windows.Count, "两个一起回来");
        Assert.True(u.Here, "回到眼前的桌面");
        Assert.Equal(home, ds.ProjectOf(w2.Key), "回来了");
        Assert.Equal(b, ds.ProjectOf(w1.Key), "第一次挪的还在 B");
        moves.Undo();
        Assert.Equal(home, ds.ProjectOf(w1.Key), "再撤销一次，第一个也回来");
        Assert.Equal(UndoState.Nothing, moves.Undo().State, "都撤销完了");
        Assert.Equal(home, ds.CurrentProjectId, "人一直没动");

        // 带窗口过去：撤销时人也回来。已经自己走开了就不拉人。
        moves.Move([w1.Key], b, follow: true);
        ds.SwitchTo(b);
        u = moves.Undo();
        Assert.True(u.State == UndoState.Done && u.Here, "撤销带窗口");
        Assert.Equal(home, ds.CurrentProjectId, "人跟着窗口回来");
        moves.Move([w1.Key], b, follow: true); // 没有跟过去（例如又自己切回来了）
        moves.Undo();
        Assert.Equal(home, ds.CurrentProjectId, "人在原处，不动");

        // 后来又挪过、关掉、或者原来的项目没了：不动任何窗口，说清楚原因。
        moves.MoveOne(w1.Key, b);
        ds.MoveWindow(w1.Key, home);
        Assert.Equal(UndoState.WindowsGone, moves.Undo().State, "后来又挪走了");
        moves.MoveOne(w1.Key, b);
        w1.Exists = false;
        Assert.Equal(UndoState.WindowsGone, moves.Undo().State, "窗口关掉了");
        ds.CreateAndSwitch("C");
        string c = ds.CurrentProjectId;
        var w4 = host.Open("note.exe");
        moves.MoveOne(w4.Key, b);
        ds.SwitchTo(home);
        ds.Delete(c);
        Assert.Equal(UndoState.ProjectGone, moves.Undo().State, "原来的项目删掉了");
        Assert.Equal(b, ds.ProjectOf(w4.Key), "窗口留在原处");

        // 系统不让挪的不算挪过。
        w2.RefusesMove = true;
        moves.Move([w2.Key], b);
        Assert.Equal(UndoState.Nothing, moves.Undo().State, "没挪成的不记");
    }

    public static void 撤销挪窗口_藏窗口方式_窗口要重新显示出来()
    {
        var (host, _, ws) = Hide();
        var moves = new MoveHistory(ws);
        string home = ws.CurrentProjectId;
        ws.CreateAndSwitch("B");
        string b = ws.CurrentProjectId;
        ws.SwitchTo(home);
        var w = host.Open("word.exe");
        ws.ListProjects();
        moves.Move([w.Key], b);
        Assert.True(!host.IsVisible(w.Key), "挪走后藏起来");
        var u = moves.Undo();
        Assert.Equal(UndoState.Done, u.State, "撤销");
        Assert.True(host.IsVisible(w.Key), "又看得见了");
        Assert.Equal(home, ws.ProjectOf(w.Key), "归回原来的项目");
        Assert.Equal(b, ws.BackProjectId, "来回切的去处没有变");
    }

    public static void 还没准备好时_等一会儿再试()
    {
        static bool NotReady(Exception e) => e is TimeoutException;
        var pause = TimeSpan.FromMilliseconds(5);
        int n = 0, told = 0;
        int got = Patient.Get(() => ++n < 4 ? throw new TimeoutException() : n, NotReady, TimeSpan.FromSeconds(30), pause, _ => told++);
        Assert.Equal(4, got, "第四次成功");
        Assert.Equal(1, told, "只通知一次");

        string Fails(TimeSpan patience, Func<int> attempt)
        {
            n = 0;
            try { Patient.Get(attempt, NotReady, patience, pause); return "成功"; }
            catch (Exception e) { return e.GetType().Name; }
        }
        Assert.Equal("TimeoutException", Fails(TimeSpan.Zero, () => { n++; throw new TimeoutException(); }), "不等的时候，失败就抛出");
        Assert.Equal(1, n, "只试一次");
        Assert.Equal("TimeoutException", Fails(TimeSpan.FromMilliseconds(60), () => { n++; throw new TimeoutException(); }), "等够了就抛出");
        Assert.True(n > 1, "试过不止一次");
        Assert.Equal("ArgumentException", Fails(TimeSpan.FromSeconds(30), () => { n++; throw new ArgumentException(); }), "别的错误不等");
        Assert.Equal(1, n, "别的错误只试一次");
    }

    public static void 桌面接口按版本号和方法个数认()
    {
        void Is(DesktopLayout want, int build, int? methods) => Assert.Equal(want, DesktopLayouts.Pick(build, methods), $"{build}，{methods?.ToString() ?? "读不到"}");
        foreach (int build in new[] { 26100, 26200, 26300 }) // 24H2、25H2、26H2
        {
            Is(DesktopLayout.Win11_24H2, build, 22);
            Is(DesktopLayout.Win11_24H2, build, null);
            Is(DesktopLayout.Unknown, build, 21);
            Is(DesktopLayout.Unknown, build, 23); // 以后的更新又插进一个方法
        }
        foreach (int build in new[] { 22621, 22631 }) // 22H2、23H2
        {
            Is(DesktopLayout.Win11_22H2, build, 21);
            Is(DesktopLayout.Win11_22H2, build, null);
            Is(DesktopLayout.Unknown, build, 22);
        }
        Is(DesktopLayout.Win11_24H2, 28000, 22);
        Is(DesktopLayout.Unknown, 28000, null); // 没见过的新版本，数不出来就不碰
        Is(DesktopLayout.Unknown, 22000, null); // 21H2
        Is(DesktopLayout.Unknown, 19045, null); // Windows 10
    }

    public static void 存文件整份换掉()
    {
        string dir = Directory.CreateTempSubdirectory("taskroom-").FullName;
        try
        {
            string path = Path.Combine(dir, "a.json");
            DurableFile.WriteText(path, "一份很长的旧内容，比新的长得多");
            DurableFile.WriteText(path, "新的");
            Assert.True(File.ReadAllBytes(path).SequenceEqual(System.Text.Encoding.UTF8.GetBytes("新的")), "只剩新内容，开头没有多余的字节");
            Assert.Equal(1, Directory.GetFiles(dir).Length, "没留下临时文件");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                try { DurableFile.WriteText(path, "写不进去"); Assert.True(false, "被占着时应该报错"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Assert.Equal("新的", File.ReadAllText(path), "写不进去时旧文件不动");
        }
        finally { Directory.Delete(dir, true); }
    }
}
