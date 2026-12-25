namespace TaskRoom.Core;

/// <summary>
/// 按编号跳用的一组键：同一组修饰键加 1–9。整组一起换：1 用一组、2 用另一组，没有人记得住。
/// 德语、法语、西班牙语等键盘用 Ctrl+Alt（就是 AltGr）加数字打 @ # { 这些字，这时整组换成备用的修饰键。
/// </summary>
/// <param name="types">这组修饰键加这个数字，在用户的键盘上会不会打出字。</param>
/// <param name="register">登记一个键，返回成没成（会打字的、被别的程序占用的都不成）。</param>
/// <param name="unregister">注销一个登记过的键。</param>
public sealed class NumberKeys(Func<string, int, bool> types, Func<string, int, bool> register, Action<string, int> unregister)
{
    public const int Max = 9;

    /// <summary>选定的修饰键，例如 Ctrl+Alt。暂时让出去（<see cref="Count"/> 为 0）时也留着；还没选过时为 null。</summary>
    public string? Set { get; private set; }

    /// <summary>登记着 1 到几。</summary>
    public int Count { get; private set; }

    /// <summary>按键盘来看该用哪一组：1–9 都不打字的第一组。只看键盘，不看有没有被占用。都会打字时用第一组。</summary>
    public string? Suited(IReadOnlyList<string> sets) => sets.FirstOrDefault(Clean) ?? sets.FirstOrDefault();

    /// <summary>
    /// 让 1 到 <paramref name="want"/> 都登记上。已经选定的一组还够用就不换；不够用时换成能用得最多的一组。
    /// 选的时候总是看全部 9 个会不会打字，免得多建一个桌面，前面几个的按法也跟着变。
    /// </summary>
    /// <param name="sets">可以用的修饰键，先写的优先。空 = 不用数字键。</param>
    public void Update(IReadOnlyList<string> sets, int want)
    {
        if (Set is not null && !sets.Contains(Set)) Forget();
        want = sets.Count == 0 ? 0 : Math.Clamp(want, 0, Max);
        while (Count > want) unregister(Set!, Count--);
        if (Set is not null) Count = Extend(Set, Count, want);
        if (Count == want) return;

        foreach (string set in sets.OrderBy(s => Clean(s) ? 0 : 1).Where(s => s != Set).ToList())
        {
            int count = Extend(set, 0, want);
            if (count > Count)
            {
                Release(Set, Count);
                (Set, Count) = (set, count);
                if (count == want) return;
            }
            else Release(set, count);
        }
    }

    /// <summary>全部注销，下次重新选。</summary>
    public void Forget()
    {
        Release(Set, Count);
        (Set, Count) = (null, 0);
    }

    /// <summary>所有快捷键已经在别处一起注销了。选定的一组还记着。</summary>
    public void Released() => Count = 0;

    private bool Clean(string set) => !Enumerable.Range(1, Max).Any(n => types(set, n));

    /// <summary>从 from 之后接着登记，碰到第一个不成的就停，免得编号断开。返回登记到了几。</summary>
    private int Extend(string set, int from, int want)
    {
        while (from < want && register(set, from + 1)) from++;
        return from;
    }

    private void Release(string? set, int count)
    {
        for (; count > 0; count--) unregister(set!, count);
    }
}
