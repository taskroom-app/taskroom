using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>快捷键便签：跟着角标一起出现和收起。都在界面线程上做。</summary>
internal sealed partial class AppController
{
    private KeysCard? _keysCard;
    /// <summary>点 × 关掉了这一次。下次叫出角标时又会出现。</summary>
    private bool _keysCardClosed;

    /// <summary>角标每次更新后调用（显示着的时候每 2 秒也有一次）：该显示就显示，内容和位置跟上。</summary>
    private void UpdateKeysCard()
    {
        if (_exiting) return;
        bool want = _settings.KeysCard && !_keysCardClosed && _badge.IsVisible;
        bool had = _keysCard is { IsVisible: true };
        if (!want && !had) return;
        if (want)
        {
            if (_keysCard is null)
            {
                _keysCard = new KeysCard(CloseKeysCard, SaveKeysCardPlace);
                UiText.Apply(_keysCard);
            }
            _keysCard.Put(CommonKeys(KeyOf, NumberSet, NumbersOnCard), BadgeByHold ? T("先关掉，下次叫出角标时再出现") : T("关闭"),
                _settings.KeysCardRight, _settings.KeysCardBottom, _badge.Area);
        }
        else _keysCard!.Hide();
        if (want != had) _noteWindow?.Rearrange(); // 程序上的便签多半也在右下角，给它让开
    }

    /// <summary>便签上写 1 到几。Word 在前面、暂时让出去时照样写着，不然便签会跟着前台窗口变来变去。</summary>
    private int NumbersOnCard => !_yieldNumbers ? _numbers.Count
        : _projectCount < 2 || _settings.NumberHotkeys.Trim().Length == 0 ? 0 : Math.Min(_projectCount, NumberKeys.Max);

    /// <summary>便签上的键：用实际登记上的，用户改过、换成备用键的都对得上。</summary>
    /// <param name="numberSet">按编号跳用的修饰键。</param>
    /// <param name="numbers">能按 1 到几。0 = 不写这一行。</param>
    internal static List<KeysGroup> CommonKeys(Func<string, Hotkey?> keyOf, string numberSet, int numbers)
    {
        var rows = new List<(string Hold, KeysRow Row)>();
        void Add(string id, string what)
        {
            if (keyOf(id) is not { } k) return;
            string hold = k.Text[..k.Text.LastIndexOf('+')];
            rows.Add((hold, new KeysRow(k.Label[(hold.Length + 1)..], what)));
        }
        void Pair(string first, string second, string both, string one, string two)
        {
            int at = rows.Count;
            Add(first, one);
            Add(second, two);
            if (rows.Count != at + 2 || rows[at].Hold != rows[at + 1].Hold) return; // 只有一个，或者按法不一样：分开写
            var row = (rows[at].Hold, new KeysRow($"{rows[at].Row.Key}  {rows[at + 1].Row.Key}", both));
            rows.RemoveRange(at, 2);
            rows.Add(row);
        }

        Add("switcher", T("列出全部桌面"));
        Add("back", T("回到上一次的桌面"));
        Pair("previous", "next", T("上一个 / 下一个桌面"), T("上一个桌面"), T("下一个桌面"));
        if (numbers > 0) rows.Add((numberSet, new KeysRow(numbers == 1 ? "1" : $"1–{numbers}", T("跳到第几个桌面"))));
        Add("private", T("收起不想让别人看到的程序"));
        Add("send", T("把窗口送到上一次的桌面"));
        Pair("carryPrevious", "carryNext", T("带窗口去上一个 / 下一个桌面"), T("带窗口到上一个桌面"), T("带窗口到下一个桌面"));
        Add("undo", T("撤销挪窗口"));
        Add("share", T("共享屏幕前清场"));
        Add("note", T("给程序贴便签"));
        return rows.GroupBy(r => r.Hold).Select(g => new KeysGroup(F($"按住 {g.Key}，再按"), g.Select(r => r.Row).ToList())).ToList();
    }

    /// <summary>
    /// 点了 ×。要长按才出现的，只关这一次；角标一直显示时没有「下一次」，就等于在设置里关掉，
    /// 不然托盘菜单里还打着勾，却怎么也看不到。
    /// </summary>
    private void CloseKeysCard()
    {
        if (!BadgeByHold && SaveSetting(s => s.KeysCard = false) is null) _log.Write("keys card: off");
        _keysCardClosed = true;
        UpdateKeysCard();
    }

    private void SaveKeysCardPlace(double right, double bottom)
    {
        if (SaveSetting(s => (s.KeysCardRight, s.KeysCardBottom) = (Math.Round(right), Math.Round(bottom))) is { } problem)
            _toast.Show(T("便签的位置没有存上"), problem, kind: Toast.Kind.Warning, seconds: 6);
    }

    /// <summary>打开时马上显示出来（连同角标）。返回没有改成的原因。</summary>
    internal string? SetKeysCard(bool on)
    {
        if (SaveSetting(s => s.KeysCard = on) is { } problem) return problem;
        _log.Write($"keys card: {(on ? "on" : "off")}");
        if (on) SetBadge(true);
        UpdateKeysCard();
        return null;
    }

    private void ToggleKeysCard()
    {
        if (SetKeysCard(!_settings.KeysCard) is { } problem) _toast.Show(T("快捷键便签没有改成"), problem, kind: Toast.Kind.Warning, seconds: 6);
        _settingsWindow?.Relabel(); // 设置窗口开着时，里面的开关跟上
    }

    /// <summary>只改和快捷键无关的设置：不用像 <see cref="Change"/> 那样把快捷键全部重新登记一遍。</summary>
    private string? SaveSetting(Action<Settings> change)
    {
        var s = Settings.Load(_dataDir, out string? problem);
        if (problem is not null) return problem; // 不覆盖用户正在改、暂时写错的文件
        change(s);
        if (!s.Save(_dataDir)) return T("settings.json 写不进去，这次没有改成。");
        change(_settings);
        return null;
    }
}
