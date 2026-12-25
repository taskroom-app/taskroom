using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TaskRoom.App;

/// <summary>设置界面要做的事，由 AppController 实现。返回字符串的方法：null 表示成功，否则是要显示给用户的错误。</summary>
internal interface ISettingsActions
{
    Settings Current { get; }
    IReadOnlyList<KeyRow> Keys();
    /// <summary>数字键实际用的修饰键，例如 Ctrl+Alt；没有打开时，是打开后会用的。</summary>
    string NumberSet { get; }
    /// <summary>等用户按新的快捷键时，先让开全部快捷键。</summary>
    void PauseKeys();
    /// <summary>重新登记快捷键（没有让开过时什么都不做）。</summary>
    void ResumeKeys();
    /// <summary>换一个快捷键，null = 不要这个快捷键。成功后马上生效；出错时仍然让开着，等用户再按。</summary>
    string? SetKey(string id, Hotkey? key);
    string? ResetKeys();
    string? Change(Action<Settings> change);
    bool AutostartOn { get; }
    string? SetAutostart(bool on);
    void PreviewBadge();
    /// <summary>重新读 settings.json，返回发现的问题。</summary>
    IReadOnlyList<string> Reload();
    void OpenFile();
    void OpenPrivatePicker();
    /// <summary>打开商店里完整版的页面。</summary>
    string? OpenFullVersion();
}

/// <param name="Wanted">设置里写的；空 = 不要这个快捷键。</param>
/// <param name="Actual">实际用上的；和 <paramref name="Wanted"/> 不同说明被别的程序占了，换成了备用键。空 = 没有用上。</param>
internal sealed record KeyRow(string Id, string What, string Detail, string Wanted, string Actual, bool Required);

/// <summary>设置界面：改快捷键、角标和几个开关，改完马上生效，不用保存。</summary>
public partial class SettingsWindow : Window
{
    /// <summary>快捷键列表里的一行。</summary>
    private sealed class Row(KeyRow key) : INotifyPropertyChanged
    {
        public KeyRow Key { get; set; } = key;
        public string What => Key.What;
        public string Detail => Key.Detail;
        public string Shown { get; private set; } = "";
        public string Message { get; private set; } = "";
        public bool Bad { get; private set; }
        public bool Off { get; private set; }
        public bool Capturing { get; private set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Set(string shown, string message = "", bool bad = false, bool off = false, bool capturing = false)
        {
            (Shown, Message, Bad, Off, Capturing) = (shown, message, bad, off, capturing);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }

        /// <summary>平时的样子。</summary>
        public void Rest(string message = "", bool bad = false)
        {
            if (Key.Actual.Length > 0)
            {
                if (Key.Wanted.Length > 0 && !Key.Wanted.Equals(Key.Actual, StringComparison.OrdinalIgnoreCase))
                    (message, bad) = (F($"{Hotkey.LabelOf(Key.Wanted)} 被别的程序占用了，先用 {Hotkey.LabelOf(Key.Actual)}。"), true);
                Set(Hotkey.LabelOf(Key.Actual), message, bad);
            }
            else if (Key.Wanted.Length > 0) Set(Hotkey.LabelOf(Key.Wanted), message.Length > 0 ? message : T("被别的程序占用了，现在用不了，换一个。"), bad: true);
            else Set(T("不用"), message, bad, off: true);
        }
    }

    private static string Prompt => T("按新的快捷键…");
    private readonly ISettingsActions _actions;
    private readonly Look _look;
    private List<Row> _rows = [];
    private Row? _capture;
    private bool _resetAsked;

    internal SettingsWindow(ISettingsActions actions)
    {
        _actions = actions;
        InitializeComponent();
        _look = new Look(this, clickThrough: false, solid: true);
        Icon = TrayIconArt.Image();
        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += OnKeyUp;
        Deactivated += (_, _) => StopCapture(); // 去了别的窗口，快捷键要马上恢复
        Activated += (_, _) =>
        {
            _look.Refresh();
            ShowPrivate(); // 可能刚在另一个窗口里选过
        };
        Closed += (_, _) => StopCapture();
        UiText.Apply(this);
        ShowAll();
    }

    /// <summary>换了语言。</summary>
    internal void Relabel()
    {
        UiText.Apply(this);
        ShowAll();
    }

    internal void Open()
    {
        MaxHeight = SystemParameters.WorkArea.Height - 24;
        _look.OpenCentered();
    }

    internal void BringUp()
    {
        if (Win32WindowHost.TestQuiet) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>按现在的设置重新画一遍。</summary>
    private void ShowAll()
    {
        ShowKeys();
        var s = _actions.Current;
        NumbersBox.IsChecked = s.NumberHotkeys.Trim().Length > 0;
        NumbersText.Text = F($"{_actions.NumberSet} 加数字 1–9，直接跳到第几个桌面。Word 和 WPS 在前面时让给它们");
        bool badge = Badge.Corners.Contains(s.Badge, StringComparer.OrdinalIgnoreCase);
        BadgeBox.IsChecked = badge;
        BadgeMore.Visibility = badge ? Visibility.Visible : Visibility.Collapsed;
        foreach (RadioButton r in Spots.Children) r.IsChecked = ((string)r.Tag).Equals(s.Badge, StringComparison.OrdinalIgnoreCase);
        foreach (RadioButton r in Holds.Children) r.IsChecked = Math.Abs(Seconds(r) - Math.Max(0, s.BadgeHoldSeconds)) < 0.01;
        AutostartBox.IsChecked = _actions.AutostartOn;
        PlacesBox.IsChecked = s.RestorePlaces;
        KeysCardBox.IsChecked = s.KeysCard;
        FrontBox.IsChecked = s.LogForeground;
        ShowPrivate();
    }

    /// <summary>只写有几个，不写是哪些：开着设置时旁边可能有人。</summary>
    private void ShowPrivate()
    {
        int n = _actions.Current.PrivateApps.Count;
        PrivateText.Text = n == 0 ? T("还没有选程序") : F($"选了 {n} 个程序");
        string key = _actions.Keys().FirstOrDefault(k => k.Id == "private")?.Actual ?? "";
        PrivateSub.Text = key.Length > 0 ? F($"按 {Hotkey.LabelOf(key)}，它们的窗口收起并静音，再按一次放回来") : T("在托盘菜单里收起，它们的窗口不见并静音");
    }

    private void ShowKeys(string? changed = null, string message = "")
    {
        var keys = _actions.Keys();
        if (_rows.Count == 0) KeyList.ItemsSource = _rows = keys.Select(k => new Row(k)).ToList();
        foreach (var r in _rows) // 只改内容，不重建列表，键盘焦点留在原来的框上
        {
            r.Key = keys.First(k => k.Id == r.Key.Id);
            r.Rest(r.Key.Id == changed ? message : "");
        }
    }

    private void Say(string? error)
    {
        MessageText.Text = error ?? "";
        MessageText.SetResourceReference(ForegroundProperty, "Bad");
        MessageText.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SayGood(string text)
    {
        Say(text);
        MessageText.SetResourceReference(ForegroundProperty, "Good");
    }

    // ---------------- 快捷键 ----------------

    private void OnKeyBox(object sender, RoutedEventArgs e)
    {
        var row = (Row)((FrameworkElement)sender).DataContext;
        bool again = _capture == row;
        StopCapture();
        if (!again) StartCapture(row);
    }

    private void StartCapture(Row row)
    {
        Say(null);
        ForgetReset();
        _capture = row;
        _actions.PauseKeys();
        row.Set(Prompt, row.Key.Required ? T("按 Esc 取消") : T("按 Esc 取消，按 Backspace 不用这个快捷键"), capturing: true);
    }

    /// <summary>不改了，恢复原来的快捷键。</summary>
    private void StopCapture()
    {
        if (_capture is not { } row) return;
        _capture = null;
        _actions.ResumeKeys();
        row.Rest();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key,
        };
        if (_capture is null)
        {
            if (key != Key.Escape) return;
            e.Handled = true;
            Close();
            return;
        }
        e.Handled = true;
        Press(key, Keyboard.Modifiers);
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (_capture is not { } row) return;
        e.Handled = true;
        row.Set(Held(Keyboard.Modifiers), row.Message, row.Bad, capturing: true);
    }

    /// <summary>等新快捷键时按下了一个键。</summary>
    internal void Press(Key key, ModifierKeys held)
    {
        if (_capture is not { } row) return;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            row.Set(Held(held), row.Message, row.Bad, capturing: true);
            return;
        }
        if (held == ModifierKeys.None && key == Key.Escape)
        {
            StopCapture();
            return;
        }

        Hotkey? hotkey = null;
        if (held != ModifierKeys.None || key is not (Key.Back or Key.Delete))
        {
            hotkey = Hotkey.FromInput(Mods(held), (uint)KeyInterop.VirtualKeyFromKey(key));
            if (hotkey is null)
            {
                row.Set(Prompt, T("这个键不能用。可以用字母、数字、F1–F24、方向键、[ ] \\ , . 这些。"), bad: true, capturing: true);
                return;
            }
        }
        if (_actions.SetKey(row.Key.Id, hotkey) is { } error)
        {
            row.Set(hotkey?.Label ?? Prompt, error, bad: true, capturing: true); // 还在等，可以马上再按一个
            return;
        }
        _capture = null;
        ShowKeys(row.Key.Id, hotkey is null ? T("不用这个快捷键了。")
            : hotkey.Value.OftenUsedByOthers ? T("改好了。不过不少程序自己也用这类组合，按下去它们就收不到了；带上 Ctrl+Alt 的更稳。") : T("改好了，现在就能用。"));
    }

    private static uint Mods(ModifierKeys m) =>
        ((m & ModifierKeys.Control) != 0 ? Hotkey.MOD_CONTROL : 0) | ((m & ModifierKeys.Alt) != 0 ? Hotkey.MOD_ALT : 0)
        | ((m & ModifierKeys.Shift) != 0 ? Hotkey.MOD_SHIFT : 0) | ((m & ModifierKeys.Windows) != 0 ? Hotkey.MOD_WIN : 0);

    /// <summary>按住 Ctrl、Alt 时先显示「Ctrl+Alt+…」，让人知道按键收到了。</summary>
    private static string Held(ModifierKeys m)
    {
        var s = new List<string>();
        if ((m & ModifierKeys.Control) != 0) s.Add("Ctrl");
        if ((m & ModifierKeys.Alt) != 0) s.Add("Alt");
        if ((m & ModifierKeys.Shift) != 0) s.Add("Shift");
        if ((m & ModifierKeys.Windows) != 0) s.Add("Win");
        return s.Count == 0 ? Prompt : string.Join("+", s) + "+…";
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        StopCapture();
        if (!_resetAsked)
        {
            _resetAsked = true;
            ResetButton.Content = T("再点一次，全部恢复默认");
            return;
        }
        ForgetReset();
        string? error = _actions.ResetKeys();
        ShowAll();
        if (error is null) SayGood(T("快捷键都恢复成默认的了。"));
        else Say(error);
    }

    private void ForgetReset()
    {
        _resetAsked = false;
        ResetButton.Content = T("恢复默认快捷键");
    }

    // ---------------- 开关 ----------------

    private void Change(Action<Settings> change)
    {
        StopCapture();
        ForgetReset();
        string? error = _actions.Change(change);
        ShowAll(); // 没改成时开关要弹回去
        Say(error);
    }

    private void OnNumbers(object sender, RoutedEventArgs e)
    {
        bool on = NumbersBox.IsChecked == true;
        Change(s => s.NumberHotkeys = on ? Settings.DefaultNumbers[0] : "");
    }

    private void OnBadge(object sender, RoutedEventArgs e)
    {
        bool on = BadgeBox.IsChecked == true;
        Change(s => s.Badge = on ? Settings.DefaultBadge : "off");
        if (on) _actions.PreviewBadge();
    }

    private void OnCorner(object sender, RoutedEventArgs e)
    {
        string corner = (string)((FrameworkElement)sender).Tag;
        Change(s => s.Badge = corner);
        _actions.PreviewBadge();
    }

    private void OnHold(object sender, RoutedEventArgs e)
    {
        double seconds = Seconds((RadioButton)sender);
        Change(s => s.BadgeHoldSeconds = seconds);
    }

    private static double Seconds(RadioButton r) => double.Parse((string)r.Tag, CultureInfo.InvariantCulture);

    private void OnKeysCard(object sender, RoutedEventArgs e)
    {
        bool on = KeysCardBox.IsChecked == true;
        Change(s => s.KeysCard = on);
        if (on) _actions.PreviewBadge(); // 角标收着的时候，也能看一眼是什么样子
    }

    private void OnPlaces(object sender, RoutedEventArgs e)
    {
        bool on = PlacesBox.IsChecked == true;
        Change(s => s.RestorePlaces = on);
    }

    private void OnPickPrivate(object sender, RoutedEventArgs e)
    {
        StopCapture();
        _actions.OpenPrivatePicker();
    }

    private void OnFront(object sender, RoutedEventArgs e)
    {
        bool on = FrontBox.IsChecked == true;
        Change(s => s.LogForeground = on);
    }

    private void OnAutostart(object sender, RoutedEventArgs e)
    {
        StopCapture();
        string? error = _actions.SetAutostart(AutostartBox.IsChecked == true);
        AutostartBox.IsChecked = _actions.AutostartOn;
        Say(error);
    }

    private void OnFullVersion(object sender, RoutedEventArgs e)
    {
        StopCapture();
        Say(_actions.OpenFullVersion());
    }

    private void OnOpenFile(object sender, RoutedEventArgs e)
    {
        StopCapture();
        _actions.OpenFile();
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        StopCapture();
        ForgetReset();
        var problems = _actions.Reload();
        ShowAll();
        if (problems.Count == 0) SayGood(T("已经重新读取设置文件。"));
        else Say(string.Join("\n", problems));
    }
}
