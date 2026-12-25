using TaskRoom.Core;

namespace TaskRoom.Tests;

/// <summary>按编号跳的键：哪组修饰键能用。键盘是假的，不登记真的快捷键。</summary>
public static class NumberKeysTests
{
    private const string A = "Ctrl+Alt", S = "Ctrl+Alt+Shift", W = "Ctrl+Alt+Win";
    private static readonly string[] Sets = [A, S, W];

    /// <param name="altGr">Ctrl+Alt 加哪些数字会打字（按 Windows 的键盘表）。</param>
    /// <param name="altGrShift">再加 Shift，哪些会打字。</param>
    private sealed class Keyboard(string altGr = "", string altGrShift = "")
    {
        public readonly HashSet<string> Taken = [], Held = [];

        public NumberKeys Keys()
        {
            bool Types(string set, int n) => (set == A ? altGr : set == S ? altGrShift : "").Contains((char)('0' + n));
            return new NumberKeys(Types,
                (set, n) => !Types(set, n) && !Taken.Contains($"{set}+{n}") && Held.Add($"{set}+{n}"),
                (set, n) => Assert.True(Held.Remove($"{set}+{n}"), $"注销了没登记的 {set}+{n}"));
        }

        /// <summary>登记着的正好是这组的 1 到 count，没有多占别的。</summary>
        public void Holds(NumberKeys keys, string? set, int count, string what)
        {
            Assert.Equal(set, keys.Set, what + "：用哪组");
            Assert.Equal(count, keys.Count, what + "：到几");
            Assert.True(Held.SetEquals(Enumerable.Range(1, count).Select(n => $"{set}+{n}")), $"{what}：登记的是 {string.Join(" ", Held)}");
        }
    }

    public static void 数字键_欧洲键盘整组换成备用的()
    {
        foreach (var (name, altGr, altGrShift, set) in new[]
        {
            ("美式", "", "", A), ("德语", "23789", "", S), ("法语", "23456789", "", S), ("西班牙语", "123456", "", S),
            ("意大利语", "5", "", S), ("英式", "4", "", S), ("美式国际", "123456789", "14", W),
        })
        {
            foreach (int want in new[] { 2, 9 }) // 只有两个桌面时也用同一组，以后多建了不会变
            {
                var board = new Keyboard(altGr, altGrShift);
                var keys = board.Keys();
                Assert.Equal(set, keys.Suited(Sets), name + "：还没登记时");
                Assert.Equal(0, board.Held.Count, name + "：只问不登记");
                keys.Update(Sets, want);
                board.Holds(keys, set, want, $"{name} {want} 个桌面");
            }
        }
    }

    public static void 数字键_跟着桌面数量增减_让给Word再拿回来()
    {
        var board = new Keyboard("23789");
        var keys = board.Keys();
        foreach (int want in new[] { 3, 5, 2, 0, 4, 12 })
        {
            keys.Update(Sets, want);
            board.Holds(keys, S, Math.Min(want, 9), $"{want} 个");
        }
        keys.Released(); // 等用户按新的快捷键时，全部快捷键在别处一起注销
        board.Held.Clear();
        Assert.Equal(S, keys.Set, "让开时还记得用哪组");
        keys.Update(Sets, 3);
        board.Holds(keys, S, 3, "让开以后");
        keys.Update([], 3);
        board.Holds(keys, null, 0, "设置里关掉");
    }

    public static void 数字键_用户写的优先_不能用才换()
    {
        var board = new Keyboard();
        var keys = board.Keys();
        keys.Update([W, A, S], 4);
        board.Holds(keys, W, 4, "用户写的");
        keys.Update(Sets, 4);
        board.Holds(keys, W, 4, "还在可用的里面，不换");
        keys.Forget();
        keys.Update(Sets, 4);
        board.Holds(keys, A, 4, "重新选");
        keys.Update(["Ctrl+Shift"], 4);
        board.Holds(keys, "Ctrl+Shift", 4, "原来那组不在里面了");
    }

    public static void 数字键_被别的程序占用时换一组_都不全就用最多的()
    {
        var board = new Keyboard();
        board.Taken.Add($"{A}+3");
        var keys = board.Keys();
        keys.Update(Sets, 2);
        board.Holds(keys, A, 2, "占的那个还用不到");
        keys.Update(Sets, 3);
        board.Holds(keys, S, 3, "用到了，整组换");

        board = new Keyboard("4"); // 英式键盘，另外两组又都被占了
        board.Taken.UnionWith([$"{S}+1", $"{W}+3"]);
        keys = board.Keys();
        keys.Update(Sets, 5);
        board.Holds(keys, A, 3, "三组都不全，用最多的");
        keys.Update(Sets, 5);
        board.Holds(keys, A, 3, "再试一次还是一样");
        board.Taken.Clear();
        keys.Update(Sets, 5);
        board.Holds(keys, S, 5, "别的程序让出来以后");
    }
}
