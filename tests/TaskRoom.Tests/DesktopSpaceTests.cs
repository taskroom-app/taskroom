using TaskRoom.Core;

namespace TaskRoom.Tests;

public static class DesktopSpaceTests
{
    private static (FakeDesktopHost host, MemoryProjectStore store, DesktopSpace ds) New(MemoryProjectStore? store = null, FakeDesktopHost? host = null)
    {
        host ??= new FakeDesktopHost();
        store ??= new MemoryProjectStore();
        long t = 0;
        var ds = new DesktopSpace(host, store, () => DateTimeOffset.UnixEpoch.AddMinutes(++t));
        return (host, store, ds);
    }

    public static void 桌面_首次启动当前桌面就是默认项目()
    {
        var (host, store, ds) = New();
        Assert.Equal(Workspace.DefaultProjectName, ds.CurrentProjectName, "名字");
        Assert.Equal(host.DesktopList[0].ToString(), store.Saved!.Projects.Single().DesktopId, "对应的桌面");
        Assert.True(ds.MigrationNote is null, "没有要迁移的");
    }

    public static void 桌面_新建项目就是新建桌面_切换就是切桌面_上一个下一个按桌面顺序()
    {
        var (host, _, ds) = New();
        var r = ds.CreateAndSwitch("写周报");
        Assert.Equal(2, host.DesktopList.Count, "桌面数");
        Assert.Equal(host.DesktopList[1], host.CurrentDesktop, "切到了新桌面");
        Assert.Equal("写周报", host.Names[host.DesktopList[1]], "桌面名字");
        Assert.Equal("写周报", r.ProjectName, "结果");
        Assert.Equal(0, r.Hidden + r.Shown, "不藏窗口");

        ds.CreateProject("C");
        Assert.Equal(host.DesktopList[1], host.CurrentDesktop, "只新建不切换");
        Assert.Equal("C", ds.SwitchAdjacent(+1)!.ProjectName, "下一个");
        Assert.Equal(Workspace.DefaultProjectName, ds.SwitchAdjacent(+1)!.ProjectName, "绕回第一个");
        Assert.Equal("C", ds.SwitchAdjacent(-1)!.ProjectName, "上一个绕到最后");
        Assert.Equal(host.DesktopList[2], host.CurrentDesktop, "桌面跟着切");
        Assert.Throws<WorkspaceException>(() => ds.CreateProject("c"), "重名");
    }

    public static void 桌面_用户在系统里新建删除改名切换桌面_项目跟着变()
    {
        var (host, _, ds) = New();
        var d2 = host.UserCreates("看论文");
        var d3 = host.UserCreates();
        var names = ds.ProjectNamesInOrder;
        Assert.True(string.Join(",", names) == $"{Workspace.DefaultProjectName},看论文,桌面 3", "新桌面成为项目：" + string.Join(",", names));

        host.CurrentDesktop = d3; // Win+Ctrl+→
        Assert.Equal("桌面 3", ds.CurrentProjectName, "当前项目跟着系统");

        host.Names[d3] = "买菜";
        Assert.Equal("买菜", ds.CurrentProjectName, "任务视图里改的名字采用过来");

        host.CurrentDesktop = host.DesktopList[0];
        host.Remove(d2, host.DesktopList[0]);
        Assert.True(ds.FindIdByName("看论文") is null, "删掉的桌面对应的项目去掉");

        ds.Rename(ds.FindIdByName("买菜")!, "做饭");
        Assert.Equal("做饭", host.Names[d3], "改名写回桌面");
    }

    public static void 桌面_挑窗口挪到新项目_其余不动_常显的跳过()
    {
        var (host, _, ds) = New();
        var w = Enumerable.Range(0, 4).Select(_ => host.Open()).ToList();
        var chat = host.Open("chat.exe");
        Assert.True(ds.ToggleAlwaysVisible("chat.exe"), "设为常显");
        Assert.True(chat.Pinned, "常显 = 固定到所有桌面");
        Assert.Equal(4, ds.CurrentProjectWindows().Count, "当前项目的窗口（常显的不算）");

        string a = ds.CreateProject("A");
        var r = ds.MoveWindows([w[1].Key, w[2].Key, chat.Key, new WindowKey(1, 1, 1)], a);
        Assert.Equal(2, r.Moved, "挪了几个");
        Assert.Equal(2, r.Hidden, "离开当前屏幕的");
        Assert.Equal(2, r.Skipped, "跳过的");
        Assert.True(!host.VisibleNow(w[1]) && !host.VisibleNow(w[2]) && host.VisibleNow(w[0]) && host.VisibleNow(chat), "挪走后");
        Assert.Equal(2, ds.ListProjects().First(p => p.Name == "A").WindowCount, "A 的窗口数");

        ds.SwitchTo(a);
        Assert.True(host.VisibleNow(w[1]) && !host.VisibleNow(w[0]) && host.VisibleNow(chat), "切到 A");

        var late = host.Open("chat.exe"); // 常显程序后来开的新窗口
        ds.ListProjects();
        Assert.True(late.Pinned, "新窗口也固定到所有桌面");
        Assert.Throws<WorkspaceException>(() => ds.MoveWindow(late.Key, ds.FindIdByName(Workspace.DefaultProjectName)!), "常显的不能挪");
    }

    public static void 桌面_删除项目_窗口挪到当前桌面不关闭_不能删当前项目()
    {
        var (host, _, ds) = New();
        string b = ds.CreateProject("B");
        var w = host.Open(desktop: host.DesktopList[1]);
        Assert.Throws<WorkspaceException>(() => ds.Delete(ds.CurrentProjectId), "不能删当前");
        Assert.Equal(1, ds.Delete(b), "移过来的窗口数");
        Assert.True(w.Exists && host.VisibleNow(w), "窗口还在，到了当前桌面");
        Assert.Equal(1, host.DesktopList.Count, "桌面删掉了");
    }

    public static void 桌面_从藏窗口模式迁移_项目变成桌面_窗口挪过去()
    {
        // 先用藏窗口模式建两个项目，记下归属。
        var store = new MemoryProjectStore();
        var host = new FakeDesktopHost();
        var a1 = host.Open();
        var b1 = host.Open();
        var b2 = host.Open();
        var legacy = new ProjectsFile { CurrentProjectId = "aaaa" };
        legacy.Projects.Add(new Project { Id = "aaaa", Name = "默认" });
        legacy.Projects.Add(new Project { Id = "bbbb", Name = "写周报" });
        legacy.Projects.Add(new Project { Id = "cccc", Name = "空项目" });
        legacy.Windows.Add(new WindowOwnership(a1.Key.Hwnd, a1.Key.Pid, a1.Key.ProcessStartTime, "aaaa"));
        legacy.Windows.Add(new WindowOwnership(b1.Key.Hwnd, b1.Key.Pid, b1.Key.ProcessStartTime, "bbbb"));
        legacy.Windows.Add(new WindowOwnership(b2.Key.Hwnd, b2.Key.Pid, b2.Key.ProcessStartTime, "bbbb"));
        store.Save(legacy);

        var (_, _, ds) = New(store, host);
        Assert.Equal(3, host.DesktopList.Count, "每个项目一个桌面");
        Assert.Equal("默认", ds.CurrentProjectName, "当前项目对应当前桌面");
        Assert.Equal(host.DesktopList[0], host.CurrentDesktop, "没有切换桌面");
        Assert.True(host.VisibleNow(a1) && !host.VisibleNow(b1) && !host.VisibleNow(b2), "写周报的窗口挪到了它的桌面");
        Assert.Equal("写周报", host.Names[b1.Desktop], "桌面名字");
        Assert.True(ds.MigrationNote is { } n && n.Contains("2 个桌面") && n.Contains("2 个窗口"), "迁移说明：" + ds.MigrationNote);
        Assert.Equal(0, store.Saved!.Windows.Count, "不再记窗口归属");

        var (_, _, again) = New(store, host);
        Assert.True(again.MigrationNote is null && host.DesktopList.Count == 3, "再次启动不会重复迁移");
    }

    public static void 桌面_挪不动的窗口报告出来_不影响其他()
    {
        var (host, _, ds) = New();
        var ok = host.Open();
        var stuck = host.Open();
        stuck.RefusesMove = true;
        var r = ds.MoveWindows([ok.Key, stuck.Key], ds.CreateProject("X"));
        Assert.Equal(1, r.Moved, "挪动数");
        Assert.True(r.FailedToHide.Single() == stuck.Key && host.VisibleNow(stuck), "挪不动的留在原地");
        Assert.Throws<WorkspaceException>(() => ds.MoveWindow(stuck.Key, ds.FindIdByName("X")!), "单个挪不动时报错");
    }
}
