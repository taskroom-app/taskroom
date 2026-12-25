using TaskRoom.Core;

namespace TaskRoom.Tests;

public static class WorkspaceTests
{
    private static (FakeWindowHost host, MemoryProjectStore store, Workspace ws) New()
    {
        var host = new FakeWindowHost();
        var store = new MemoryProjectStore();
        long t = 0;
        var ws = new Workspace(host, store, () => DateTimeOffset.UnixEpoch.AddMinutes(++t));
        return (host, store, ws);
    }

    public static void 首次启动有一个默认项目()
    {
        var (_, store, ws) = New();
        Assert.Equal(Workspace.DefaultProjectName, ws.CurrentProjectName, "当前项目");
        Assert.Equal(1, store.Saved!.Projects.Count, "项目数");
    }

    public static void 新窗口归入当前项目_切走时藏起_切回时显示()
    {
        var (host, _, ws) = New();
        var a1 = host.Open();
        var a2 = host.Open();

        var r = ws.CreateAndSwitch("B");
        Assert.Equal(2, r.Hidden, "藏起数");
        Assert.True(!a1.Visible && !a2.Visible, "A 的窗口应该藏起");

        var b1 = host.Open();
        r = ws.SwitchTo(ws.FindIdByName(Workspace.DefaultProjectName)!);
        Assert.Equal(2, r.Shown, "显示数");
        Assert.Equal(1, r.Hidden, "藏起数");
        Assert.True(a1.Visible && a2.Visible && !b1.Visible, "回到默认项目后的可见状态");
    }

    public static void 两个项目各5个窗口来回切换100次_不丢窗口不归错()
    {
        var (host, _, ws) = New();
        string a = ws.CurrentProjectId;
        var aWins = Enumerable.Range(0, 5).Select(_ => host.Open()).ToList();
        ws.CreateAndSwitch("B");
        string b = ws.CurrentProjectId;
        var bWins = Enumerable.Range(0, 5).Select(_ => host.Open()).ToList();

        for (int i = 0; i < 100; i++)
        {
            bool toA = i % 2 == 0;
            ws.SwitchTo(toA ? a : b);
            Assert.True(aWins.All(w => w.Visible == toA), $"第 {i + 1} 次：A 的窗口可见状态不对");
            Assert.True(bWins.All(w => w.Visible == !toA), $"第 {i + 1} 次：B 的窗口可见状态不对");
        }
        Assert.True(aWins.All(w => ws.ProjectOf(w.Key) == a) && bWins.All(w => ws.ProjectOf(w.Key) == b), "归属变了");
    }

    public static void 藏不起来的窗口保持可见_下次切换再试_不会丢()
    {
        var (host, _, ws) = New();
        var stubborn = host.Open();
        stubborn.RefusesHide = true;

        var r = ws.CreateAndSwitch("B");
        Assert.Equal(1, r.FailedToHide.Count, "失败数");
        Assert.True(stubborn.Visible, "失败的窗口应该保持可见");
        Assert.Equal(ws.FindIdByName(Workspace.DefaultProjectName), ws.ProjectOf(stubborn.Key), "归属不应改变");

        stubborn.RefusesHide = false;
        ws.CreateAndSwitch("C");
        Assert.True(!stubborn.Visible, "下次切换时应该再藏一次");
        ws.SwitchTo(ws.FindIdByName(Workspace.DefaultProjectName)!);
        Assert.True(stubborn.Visible, "切回来时应该回来");
    }

    public static void 程序自己藏起的窗口绝不翻出来()
    {
        var (host, _, ws) = New();
        var tray = host.Open();
        ws.ListProjects(); // 让它被登记到默认项目
        tray.Visible = false; // 程序自己缩到托盘

        string d = ws.CurrentProjectId;
        ws.CreateAndSwitch("B");
        ws.SwitchTo(d);
        Assert.True(!tray.Visible, "不能显示程序自己藏起的窗口");
        ws.Rescue();
        Assert.True(!tray.Visible, "急救也不能显示它");
    }

    public static void 删除项目_窗口先显示再移入当前项目()
    {
        var (host, _, ws) = New();
        string d = ws.CurrentProjectId;
        ws.CreateAndSwitch("B");
        var b1 = host.Open();
        var b2 = host.Open();
        ws.SwitchTo(d);
        Assert.True(!b1.Visible && !b2.Visible, "切走后 B 的窗口应藏起");

        int moved = ws.Delete(ws.FindIdByName("B")!);
        Assert.Equal(2, moved, "移入数");
        Assert.True(b1.Visible && b2.Visible, "删除后窗口应该显示");
        Assert.Equal(d, ws.ProjectOf(b1.Key), "应归入当前项目");
        Assert.True(ws.FindIdByName("B") is null, "项目应已删除");
    }

    public static void 不能删除当前项目()
    {
        var (_, _, ws) = New();
        Assert.Throws<WorkspaceException>(() => ws.Delete(ws.CurrentProjectId), "删除当前项目");
    }

    public static void 急救显示全部_归属保留_下次切换重新整理()
    {
        var (host, _, ws) = New();
        string d = ws.CurrentProjectId;
        var a = host.Open();
        ws.CreateAndSwitch("B");
        var b = host.Open();

        Assert.Equal(1, ws.Rescue(), "急救显示数");
        Assert.True(a.Visible && b.Visible, "急救后全部可见");

        ws.SwitchTo(ws.CurrentProjectId); // 再切一次当前项目 = 重新整理
        Assert.True(!a.Visible && b.Visible, "整理后只剩当前项目的窗口");
        ws.SwitchTo(d);
        Assert.True(a.Visible && !b.Visible, "归属没有丢");
    }

    public static void 关掉的窗口被忘掉_句柄复用的新窗口当作新窗口()
    {
        var (host, _, ws) = New();
        var old = host.Open();
        ws.CreateAndSwitch("B");
        Assert.True(!old.Visible, "旧窗口应藏起");

        var reused = host.ReuseHandle(old); // 旧窗口关了，同一句柄给了别的进程
        string b = ws.CurrentProjectId;
        Assert.Equal(b, ws.ProjectOf(reused.Key), "复用句柄的新窗口应归入当前项目");
        Assert.True(ws.ProjectOf(old.Key) is null, "旧窗口的归属应删除");
    }

    public static void 移动窗口到其他项目_随即藏起_切过去时出现()
    {
        var (host, _, ws) = New();
        string d = ws.CurrentProjectId;
        string b = ws.CreateProject("B");
        var w = host.Open();
        ws.ListProjects();

        Assert.True(ws.MoveWindow(w.Key, b), "移动应成功");
        Assert.True(!w.Visible, "移到别的项目后应藏起");
        ws.SwitchTo(b);
        Assert.True(w.Visible, "切到 B 时应出现");
        Assert.Equal(b, ws.ProjectOf(w.Key), "归属");
        Assert.True(d != b, "");
    }

    public static void 切回项目时激活上次用的窗口()
    {
        var (host, _, ws) = New();
        string d = ws.CurrentProjectId;
        var first = host.Open();
        var second = host.Open();
        host.Activate(first.Key); // 用户最后在用 first
        ws.CreateAndSwitch("B");
        host.Open();
        ws.SwitchTo(d);
        Assert.Equal(first.Key, host.ForegroundKey, "前台窗口");
    }

    public static void 重名和空名被拒绝()
    {
        var (_, _, ws) = New();
        ws.CreateProject("登录接口");
        Assert.Throws<WorkspaceException>(() => ws.CreateProject(" 登录接口 "), "重名");
        Assert.Throws<WorkspaceException>(() => ws.CreateProject("   "), "空名");
        string b = ws.CreateProject("B");
        Assert.Throws<WorkspaceException>(() => ws.Rename(b, "登录接口"), "改成重名");
        ws.Rename(b, "b");
        Assert.True(ws.FindIdByName("B") == b, "只改大小写应该允许");
    }

    public static void 搜索_开头匹配排在包含前面()
    {
        var (_, _, ws) = New();
        ws.CreateProject("后台登录");
        ws.CreateProject("登录接口");
        ws.CreateProject("周报");
        var r = Workspace.Filter(ws.ListProjects(), "登录");
        Assert.Equal(2, r.Count, "匹配数");
        Assert.Equal("登录接口", r[0].Name, "第一个");
    }

    public static void 常显程序切换项目时不藏_设为常显时被藏的窗口回来()
    {
        var (host, store, ws) = New();
        var chat = host.Open("Chat.exe");
        var doc = host.Open("WINWORD.EXE");
        ws.CreateAndSwitch("B");
        Assert.True(!chat.Visible, "设常显之前，聊天程序跟着项目藏起");

        Assert.True(ws.ToggleAlwaysVisible("chat.exe"), "应变为常显");
        Assert.True(chat.Visible, "设为常显后，被藏的聊天程序应该回来");
        ws.CreateAndSwitch("C");
        Assert.True(chat.Visible && !doc.Visible, "切换项目时常显程序不藏");
        Assert.Throws<WorkspaceException>(() => ws.MoveWindow(chat.Key, ws.FindIdByName("B")!), "常显窗口不能移动");

        var ws2 = new Workspace(host, store);
        Assert.True(ws2.IsAlwaysVisible("Chat.exe"), "常显设置应保存");

        Assert.True(!ws.ToggleAlwaysVisible("Chat.exe"), "应取消常显");
        Assert.Equal(ws.CurrentProjectId, ws.ProjectOf(chat.Key), "取消常显后归入当前项目");
    }

    public static void 重启TaskRoom后窗口回到原来的项目_对不上的不认()
    {
        var (host, store, ws) = New();
        string d = ws.CurrentProjectId;
        var a = host.Open();
        ws.CreateAndSwitch("B");
        var b = host.Open();
        ws.SwitchTo(d); // b 被藏
        var gone = host.Open();
        ws.SwitchTo(d);
        // 模拟 TaskRoom 被结束、启动时放回全部窗口，并且 gone 的句柄被别的进程复用
        host.ShowAllHidden();
        var reused = host.ReuseHandle(gone);

        var ws2 = new Workspace(host, store);
        Assert.Equal(d, ws2.ProjectOf(a.Key), "a 回到默认");
        Assert.Equal(ws2.FindIdByName("B"), ws2.ProjectOf(b.Key), "b 回到 B");
        Assert.Equal(d, ws2.ProjectOf(reused.Key), "复用句柄的新窗口不继承旧归属，归入当前项目");
        ws2.SwitchTo(d);
        Assert.True(a.Visible && !b.Visible, "再切换一次就重新整理好");
    }

    public static void 藏起的窗口被程序自己显示出来_归入当前项目()
    {
        var (host, _, ws) = New();
        string d = ws.CurrentProjectId;
        var term = host.Open();
        ws.CreateAndSwitch("B");
        Assert.True(!term.Visible, "切到 B 时藏起");
        // 在 B 里再次启动 Windows Terminal：它把新标签页加进被藏的窗口，并自己显示出来
        term.Visible = true;
        string b = ws.FindIdByName("B")!;
        Assert.Equal(b, ws.ProjectOf(term.Key), "自己出现的窗口归入当前项目 B");
        ws.SwitchTo(d);
        Assert.True(!term.Visible, "切回默认时它跟着 B 藏起");
        ws.SwitchTo(b);
        Assert.True(term.Visible, "切到 B 时出现");
    }

    public static void 留言保存并在切回时返回()
    {
        var (_, store, ws) = New();
        string d = ws.CurrentProjectId;
        ws.SetNote(d, "  登录接口改到一半  ");
        ws.CreateAndSwitch("B");
        var r = ws.SwitchTo(d);
        Assert.Equal("登录接口改到一半", r.Note, "切回时的留言");
        Assert.Equal("登录接口改到一半", store.Saved!.Projects.First(p => p.Id == d).Note, "留言应保存");
    }

    public static void 当前项目会保存_重新加载后还在()
    {
        var (host, store, ws) = New();
        ws.CreateAndSwitch("B");
        var ws2 = new Workspace(host, store);
        Assert.Equal("B", ws2.CurrentProjectName, "重新加载后的当前项目");
    }

    public static void 上一个下一个按新建顺序首尾相接_只有一个项目时不动()
    {
        var (host, _, ws) = New();
        Assert.True(ws.SwitchAdjacent(+1) is null, "只有一个项目时应该返回 null");
        var d1 = host.Open();
        ws.CreateAndSwitch("B");
        var b1 = host.Open();
        ws.CreateAndSwitch("C");
        var c1 = host.Open();

        Assert.Equal(Workspace.DefaultProjectName, ws.SwitchAdjacent(+1)!.ProjectName, "C 的下一个应该绕回默认");
        Assert.True(d1.Visible && !b1.Visible && !c1.Visible, "回到默认后的可见状态");
        Assert.Equal("B", ws.SwitchAdjacent(+1)!.ProjectName, "默认的下一个");
        Assert.Equal(Workspace.DefaultProjectName, ws.SwitchAdjacent(-1)!.ProjectName, "B 的上一个");
        Assert.Equal("C", ws.SwitchAdjacent(-1)!.ProjectName, "默认的上一个应该绕到 C");
        Assert.True(!d1.Visible && !b1.Visible && c1.Visible, "到 C 后的可见状态");

        // 顺序固定，不随最近使用变化
        ws.SwitchTo(ws.FindIdByName("B")!);
        Assert.Equal("C", ws.SwitchAdjacent(+1)!.ProjectName, "B 的下一个仍是 C");
        Assert.True(string.Join(",", ws.ProjectNamesInOrder) == $"{Workspace.DefaultProjectName},B,C", "顺序");

        for (int i = 0; i < 99; i++) ws.SwitchAdjacent(i % 3 == 0 ? -1 : +1);
        Assert.True(new[] { d1, b1, c1 }.Count(w => w.Visible) == 1, "连切 99 次后应该只有当前项目的窗口可见");
        Assert.True(ws.ProjectOf(d1.Key) == ws.FindIdByName(Workspace.DefaultProjectName) && ws.ProjectOf(c1.Key) == ws.FindIdByName("C"), "归属没变");
    }

    public static void 从当前项目挑几个窗口归为新项目_其余不动_常显和已关的跳过()
    {
        var (host, store, ws) = New();
        var w = Enumerable.Range(0, 5).Select(_ => host.Open()).ToList();
        var chat = host.Open("chat.exe");
        ws.ToggleAlwaysVisible("chat.exe");
        string home = ws.CurrentProjectId;
        Assert.Equal(5, ws.CurrentProjectWindows().Count, "当前项目的窗口（常显的不算）");

        string a = ws.CreateProject("A");
        var r = ws.MoveWindows([w[1].Key, w[3].Key, chat.Key, new WindowKey(999, 1, 1)], a);
        Assert.Equal(2, r.Moved, "归入数");
        Assert.Equal(2, r.Hidden, "藏起数");
        Assert.Equal(2, r.Skipped, "跳过数");
        Assert.True(!w[1].Visible && !w[3].Visible && w[0].Visible && w[2].Visible && w[4].Visible && chat.Visible, "可见状态");
        Assert.Equal(home, ws.CurrentProjectId, "仍在原来的项目");
        Assert.True(store.Saved!.Windows.Count(x => x.ProjectId == a) == 2, "归属已经保存");

        ws.SwitchTo(a);
        Assert.True(w[1].Visible && w[3].Visible && !w[0].Visible && chat.Visible, "切到 A 后");
        ws.SwitchTo(home);
        Assert.True(!w[1].Visible && w[0].Visible, "切回后");
    }
}
