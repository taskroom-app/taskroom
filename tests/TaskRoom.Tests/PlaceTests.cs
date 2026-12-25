using TaskRoom.Core;

namespace TaskRoom.Tests;

/// <summary>显示器拔插以后窗口归位。</summary>
public static class PlaceTests
{
    private sealed class Rig : IPlaceHost
    {
        public string Displays = "一台";
        public DateTimeOffset Now = DateTimeOffset.UnixEpoch;
        public Dictionary<WindowKey, WindowPlace> Windows { get; } = new();
        /// <summary>读位置的时候显示器正好变了。</summary>
        public Action? WhileReading;
        public PlaceKeeper Keeper;
        private long _next = 1;

        public Rig() => Keeper = new PlaceKeeper(this, () => Now);

        public string Arrangement() => Displays;
        public IReadOnlyList<WindowPlace> Read()
        {
            var all = Windows.Values.ToList();
            WhileReading?.Invoke();
            return all;
        }

        public bool Put(WindowPlace place, WindowPlace now)
        {
            Windows[place.Key] = now.State == PlaceState.Minimized ? now with { Restored = place.Restored }
                : place.State == PlaceState.Maximized && now.State == PlaceState.Normal ? now with { Now = place.Restored, Restored = place.Restored } : place;
            return true;
        }

        public WindowKey Open(int left, PlaceState state = PlaceState.Normal)
        {
            var k = new WindowKey(_next, (uint)_next, _next++);
            Set(k, left, state);
            return k;
        }

        public void Set(WindowKey k, int left, PlaceState state = PlaceState.Normal) =>
            Windows[k] = new WindowPlace(k, state, state == PlaceState.Maximized ? new Place(0, 0, 999, 999) : At(left), At(left));

        public static Place At(int left) => new(left, 0, left + 100, 100);

        /// <summary>过了几秒，每半秒看一次。返回一共放回了几个。</summary>
        public int Wait(double seconds)
        {
            int moved = 0;
            for (double t = 0; t < seconds; t += 0.5)
            {
                Now = Now.AddSeconds(0.5);
                moved += Keeper.Look();
            }
            return moved;
        }
    }

    public static void 拔掉再插回来_窗口回到原位()
    {
        var r = new Rig { Displays = "两台" };
        var a = r.Open(2000);
        var b = r.Open(50);
        r.Wait(3);
        r.Displays = "一台"; // 拔掉，Windows 把窗口挤到剩下的屏幕
        r.Set(a, 10);
        Assert.Equal(0, r.Wait(10), "一台是第一次见，不动");
        r.Set(b, 77); // 在一台上自己摆过
        r.Wait(5);
        r.Displays = "两台";
        Assert.Equal(0, r.Wait(1.5), "还没稳定");
        Assert.Equal(2, r.Wait(10), "两个都放回去");
        Assert.True(r.Windows[a].Now == Rig.At(2000) && r.Windows[b].Now == Rig.At(50), "位置对");
        r.Displays = "一台";
        r.Set(a, 11);
        r.Set(b, 12);
        r.Wait(10);
        Assert.True(r.Windows[a].Now == Rig.At(10) && r.Windows[b].Now == Rig.At(77), "再拔掉，回到在一台上摆的样子");
    }

    public static void 归位_被程序又挪了的再放一次_之后用户挪的不管()
    {
        var r = new Rig();
        var a = r.Open(100);
        r.Wait(3);
        r.Keeper.Changed(); // 屏幕关了又开，看起来一样
        r.Set(a, 0);
        Assert.Equal(1, r.Wait(2.5), "放回去");
        r.Set(a, 5); // 程序自己又动了
        r.Wait(3);
        Assert.Equal(Rig.At(100), r.Windows[a].Now, "再放一次");
        Assert.True(!r.Keeper.Busy, "放完了");
        r.Set(a, 300); // 用户挪的
        r.Wait(5);
        Assert.Equal(Rig.At(300), r.Windows[a].Now, "不再动它");
        r.Keeper.Changed();
        r.Set(a, 0);
        r.Wait(5);
        Assert.Equal(Rig.At(300), r.Windows[a].Now, "记的是用户后来摆的");
        r.Keeper.Changed();
        r.Set(a, 0);
        r.Wait(2.5);
        r.Set(a, 555); // 刚放好用户就动手拖了
        r.Keeper.UserMoved();
        r.Wait(5);
        Assert.Equal(Rig.At(555), r.Windows[a].Now, "不和用户抢");
    }

    public static void 归位_不改最小化和最大化()
    {
        var r = new Rig { Displays = "两台" };
        var min = r.Open(2000, PlaceState.Minimized);
        var max = r.Open(2100, PlaceState.Maximized);
        var later = r.Open(2200);
        r.Wait(3);
        r.Displays = "一台";
        r.Set(min, 10); // 用户把它还原了
        r.Set(max, 20); // 用户取消了最大化
        r.Set(later, 30, PlaceState.Minimized); // Windows 或用户把它最小化了
        r.Wait(5);
        r.Displays = "两台";
        r.Wait(10);
        Assert.Equal(PlaceState.Normal, r.Windows[min].State, "不会去最小化");
        Assert.True(r.Windows[max] is { State: PlaceState.Normal } m && m.Now == Rig.At(2100), "回到原来的屏幕，不会去最大化");
        Assert.True(r.Windows[later] is { State: PlaceState.Minimized } l && l.Restored == Rig.At(2200), "还原后去原来的地方");
    }

    public static void 归位_读到一半显示器变了_不能记错()
    {
        var r = new Rig { Displays = "两台" };
        var a = r.Open(2000);
        r.Wait(3);
        r.Set(a, 10); // 已经被挤过去了，这时读到的不能算「两台」的
        r.WhileReading = () => r.Displays = "一台";
        r.Wait(0.5);
        r.WhileReading = null;
        r.Wait(6);
        r.Displays = "两台";
        r.Wait(6);
        Assert.Equal(Rig.At(2000), r.Windows[a].Now, "还是以前记的");
        r.Displays = ""; // 一个显示器都没有
        r.Set(a, 0);
        r.Wait(3);
        r.Displays = "两台";
        r.Wait(6);
        Assert.Equal(Rig.At(2000), r.Windows[a].Now, "屏幕回来后也放回去");
    }
}
