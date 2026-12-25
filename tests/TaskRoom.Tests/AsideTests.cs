using TaskRoom.Core;

namespace TaskRoom.Tests;

/// <summary>一键收起窗口再放回：不想让别人看到的程序、共享屏幕前清场。两种管理方式都测。</summary>
public static class AsideTests
{
    /// <summary>两种假系统共用的一层：开窗口、看得见吗、在哪个项目。</summary>
    private sealed class Rig
    {
        public FakeDesktopHost? D;
        public FakeWindowHost? H;
        public IProjectStore Store = new MemoryProjectStore();
        public required IProjectSpace Ws;
        public required AsideKeeper Keeper;
        public string Dir = Path.Combine(Path.GetTempPath(), "TaskRoom.Tests", Guid.NewGuid().ToString("N"));
        public string Which => D is null ? "藏窗口：" : "桌面：";

        public static IEnumerable<Rig> Both()
        {
            foreach (bool desktops in new[] { true, false })
            {
                var d = desktops ? new FakeDesktopHost() : null;
                var h = desktops ? null : new FakeWindowHost();
                var r = new Rig { D = d, H = h, Ws = null!, Keeper = null! };
                r.Start();
                yield return r;
                Directory.Delete(r.Dir, true);
            }
        }

        /// <summary>启动（再来一次 = TaskRoom 重启）。</summary>
        public void Start()
        {
            Directory.CreateDirectory(Dir);
            if (H is not null) H.ShowAllHidden(); // 真的程序启动时也先放回
            Ws = D is not null ? new DesktopSpace(D, Store, null, a => a()) : new Workspace(H!, Store);
            Keeper = new AsideKeeper(Ws, Dir);
        }

        public WindowKey Open(string exe) => D?.Open(exe).Key ?? H!.Open(exe).Key;
        public bool Seen(WindowKey k) => D is not null ? D.VisibleNow(D.Windows.First(w => w.Key == k)) : H!.IsVisible(k);
        public void Refuse(WindowKey k)
        {
            if (D is not null) D.Windows.First(w => w.Key == k).RefusesMove = true;
            else H!.Get(k).RefusesHide = true;
        }
    }

    public static void 一键收起_所有桌面上的都收_再按回到原来的桌面()
    {
        foreach (var r in Rig.Both())
        {
            var work = r.Open("word.exe");
            var chat1 = r.Open("chat.exe");
            string first = r.Ws.CurrentProjectId;
            r.Ws.CreateAndSwitch("B");
            var chat2 = r.Open("Chat.EXE");
            string second = r.Ws.CurrentProjectId;

            var put = r.Keeper.HidePrivate(["chat.exe"]);
            Assert.True(put is { Moved: 2, Failed: 0 }, r.Which + $"收两个：{put}");
            Assert.True(!r.Seen(chat2), r.Which + "看不到了");
            Assert.Equal(2, r.Ws.Order().Projects.Count, r.Which + "收窗口的地方不算桌面");
            Assert.Equal(2, r.Ws.ListProjects().Count, r.Which + "切换框里也没有");
            r.Ws.SwitchAdjacent(1);
            Assert.True(r.Ws.CurrentProjectId == first && r.Seen(work) && !r.Seen(chat1), r.Which + "切到另一个桌面也看不到");
            Assert.Equal(second, r.Ws.BackProjectId, r.Which + "来回切不会切进去");
            Assert.True(r.Ws.SwitchToNumber(3) is null, r.Which + "按编号也不会");

            Assert.Equal(2, r.Keeper.Back(AsideFor.Private), r.Which + "放回两个");
            Assert.Equal(first, r.Ws.ProjectOf(chat1), r.Which + "回原来的桌面");
            Assert.Equal(second, r.Ws.ProjectOf(chat2), r.Which + "回原来的桌面");
            Assert.True(r.Seen(chat1) && !r.Seen(chat2), r.Which + "只有当前桌面的看得到");
            if (r.D is not null) Assert.Equal(2, r.D.DesktopList.Count, "临时桌面删掉了");
        }
    }

    public static void 清场_只留一个_别的桌面不动()
    {
        foreach (var r in Rig.Both())
        {
            var other = r.Open("other.exe");
            string first = r.Ws.CurrentProjectId;
            r.Ws.CreateAndSwitch("B");
            var a = r.Open("a.exe");
            var b = r.Open("b.exe");
            var show = r.Open("show.exe");
            Assert.Equal(2, r.Keeper.HideOthers([show]).Moved, r.Which + "收另外两个");
            Assert.True(r.Seen(show) && !r.Seen(a) && !r.Seen(b), r.Which + "只看得到留下的");
            Assert.Equal(first, r.Ws.ProjectOf(other), r.Which + "别的桌面上的不动");
            var later = r.Open("later.exe");
            Assert.True(r.Seen(later), r.Which + "后来开的是要给人看的");
            r.Keeper.Back(AsideFor.Share);
            Assert.True(r.Seen(a) && r.Seen(b) && r.Seen(show), r.Which + "都回来了");
        }
    }

    public static void 两样一起用_都结束了才回来()
    {
        foreach (var r in Rig.Both())
        {
            var chat = r.Open("chat.exe");
            var note = r.Open("note.exe");
            var show = r.Open("show.exe");
            r.Keeper.HidePrivate(["chat.exe"]);
            Assert.Equal(1, r.Keeper.HideOthers([show]).Moved, r.Which + "只剩 note 要收");
            r.Keeper.Back(AsideFor.Private);
            Assert.True(!r.Seen(chat) && !r.Seen(note), r.Which + "还在共享，聊天窗口不能冒出来");
            r.Keeper.Back(AsideFor.Share);
            Assert.True(r.Seen(chat) && r.Seen(note), r.Which + "都回来了");
            Assert.True(r.Keeper.On == AsideFor.None && r.Keeper.Count == 0, r.Which + "没有剩下的");

            r.Keeper.HidePrivate(["chat.exe"]);
            r.Keeper.HideOthers([show]);
            r.Keeper.Back(AsideFor.Share);
            Assert.True(!r.Seen(chat) && r.Seen(note), r.Which + "反过来，聊天窗口还收着");
            r.Keeper.Back(AsideFor.Private);
            Assert.True(r.Seen(chat), r.Which + "回来了");
        }
    }

    public static void 收着的时候新开的窗口也收_不收了的程序先回来()
    {
        foreach (var r in Rig.Both())
        {
            Assert.True(!r.Keeper.Add(r.Open("chat.exe")), r.Which + "没打开时不收");
            r.Keeper.HidePrivate(["chat.exe", "mail.exe"]);
            var chat = r.Open("chat.exe");
            var mail = r.Open("mail.exe");
            Assert.True(r.Keeper.Add(chat) && r.Keeper.Add(mail) && !r.Seen(chat) && !r.Seen(mail), r.Which + "新开的收了");
            Assert.Equal(2, r.Keeper.BackOnly("CHAT.exe"), r.Which + "这个程序的两个窗口");
            Assert.True(r.Seen(chat) && !r.Seen(mail), r.Which + "其他的不动");
            Assert.True(r.Keeper.On == AsideFor.Private, r.Which + "还开着");
            r.Keeper.Back(AsideFor.Private);
            Assert.True(r.Seen(mail), r.Which + "都回来了");
        }
    }

    public static void 常显的程序也能收_放回后还是常显()
    {
        foreach (var r in Rig.Both())
        {
            var chat = r.Open("chat.exe");
            r.Ws.ListProjects();
            r.Ws.ToggleAlwaysVisible("chat.exe");
            r.Keeper.HidePrivate(["chat.exe"]);
            Assert.True(!r.Seen(chat), r.Which + "收了");
            r.Ws.ListProjects();
            r.Ws.CreateAndSwitch("B");
            r.Ws.ListProjects();
            Assert.True(!r.Seen(chat), r.Which + "切换桌面后不会又出现");
            r.Keeper.Back(AsideFor.Private);
            Assert.True(r.Seen(chat), r.Which + "在新桌面也看得到");
            r.Ws.SwitchToNumber(1);
            Assert.True(r.Seen(chat), r.Which + "切回去也看得到");
        }
    }

    public static void 重启后全部放回()
    {
        foreach (var r in Rig.Both())
        {
            var work = r.Open("word.exe");
            string first = r.Ws.CurrentProjectId;
            var chat = r.Open("chat.exe");
            r.Ws.CreateAndSwitch("B");
            r.Keeper.HidePrivate(["chat.exe"]);
            r.Keeper.HideOthers([]);
            r.Start(); // 上次没有正常退出
            Assert.True(r.Keeper.On != AsideFor.None, r.Which + "还记着");
            r.Keeper.BackAll();
            Assert.Equal(first, r.Ws.ProjectOf(chat), r.Which + "回原来的桌面");
            Assert.True(r.Keeper.On == AsideFor.None && r.Keeper.Count == 0, r.Which + "清空了");
            r.Start();
            Assert.True(r.Keeper.On == AsideFor.None, r.Which + "写下来了");
            if (r.D is not null) Assert.Equal(2, r.D.DesktopList.Count, "临时桌面删掉了");
            r.Ws.SwitchTo(first);
            Assert.True(r.Seen(work) && r.Seen(chat), r.Which + "都看得到");
        }
    }

    public static void 挪不动的留在原地_关掉的不管()
    {
        foreach (var r in Rig.Both())
        {
            var stuck = r.Open("chat.exe");
            var fine = r.Open("chat.exe");
            var closing = r.Open("chat.exe");
            r.Refuse(stuck);
            var put = r.Keeper.HidePrivate(["chat.exe"]);
            Assert.True(put is { Moved: 2, Failed: 1 }, r.Which + $"{put}");
            Assert.True(r.Seen(stuck) && !r.Seen(fine), r.Which + "挪不动的还在");
            if (r.D is not null) r.D.Windows.First(w => w.Key == closing).Exists = false;
            else r.H!.Get(closing).Exists = false;
            Assert.Equal(1, r.Keeper.Back(AsideFor.Private), r.Which + "只放回还在的");
            Assert.True(r.Seen(fine), r.Which + "回来了");
        }
    }

    public static void 收着的时候用户动了桌面()
    {
        var r = Rig.Both().First();
        var d = r.D!;
        string home = r.Ws.CurrentProjectId;
        r.Ws.CreateAndSwitch("B");
        string b = r.Ws.CurrentProjectId;
        var chat = r.Open("chat.exe");
        r.Keeper.HidePrivate(["chat.exe"]);
        r.Ws.SwitchTo(home);
        r.Ws.Delete(b);
        r.Keeper.Back(AsideFor.Private);
        Assert.Equal(home, r.Ws.ProjectOf(chat), "原来的桌面删了，放到当前桌面");

        r.Keeper.HidePrivate(["chat.exe"]);
        var temp = d.DesktopList[^1];
        d.CurrentDesktop = temp; // 自己走过去看
        Assert.True(r.Ws.Order().Projects.Count == 2 && r.Ws.IsAside(r.Ws.CurrentProjectId), "人在那里时列出来");
        var strange = r.Open("other.exe"); // 在那里新开了别的窗口
        r.Keeper.Back(AsideFor.Private);
        Assert.True(r.Ws.CurrentProjectId == home && !d.DesktopList.Contains(temp), "人和窗口都回来");
        Assert.True(r.Seen(chat) && r.Seen(strange), "没有丢窗口");

        r.Keeper.HidePrivate(["chat.exe"]);
        d.Remove(d.DesktopList[^1], d.DesktopList[0]); // 在任务视图里把它关了，窗口被挪到当前桌面
        Assert.True(r.Seen(chat), "窗口出来了");
        Assert.Equal(1, r.Keeper.HidePrivate(["chat.exe"]).Moved, "再收一次");
        Assert.True(!r.Seen(chat) && r.Keeper.Count == 1, "没有重复记");
        r.Keeper.Back(AsideFor.Private);
        Assert.True(r.Seen(chat) && d.DesktopList.Count == 1, "都回来了");
    }
}
