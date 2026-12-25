using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using TaskRoom.Localization;

namespace TaskRoom.App;

/// <summary>上手引导要做的事，由 AppController 实现。都在界面线程上调用。</summary>
internal interface IGuideActions
{
    /// <summary>现在能用的键；没有登记上时为 null。</summary>
    Hotkey? BackKey { get; }
    Hotkey? SendKey { get; }
    Hotkey? SwitcherKey { get; }
    /// <summary>按编号跳用的修饰键，例如 Ctrl+Alt。</summary>
    string NumberSet { get; }
    /// <summary>角标：always = 一直显示，hold = 长按才显示，off = 没有。</summary>
    string BadgeMode { get; }
    /// <summary>建好（同名的已经有了就用它）并切过去。done：出错时是给用户看的话，成功时为 null 和桌面名。</summary>
    void Create(string name, Action<string?, string> done);
    void Back();
    /// <summary>done：结果的标题和说明，以及成没成。</summary>
    void Undo(Action<bool, string, string> done);
    bool AutostartOn { get; }
    string? SetAutostart(bool on);
    void SetLanguage(string code);
    /// <summary>走完了，或者不想看了。</summary>
    void GuideClosed();
}

/// <summary>
/// 第一次打开时的上手引导：一张小卡片，每一步真的做一遍才往下走，每一步都能跳过。
/// 工具窗口不属于任何虚拟桌面，切到哪个桌面都看得到。
/// </summary>
public partial class GuideWindow : Window
{
    private enum Page { Why, Name, Back, Send, Sent, Done }

    private readonly IGuideActions _actions;
    private readonly Look _look;
    private Page _page = Page.Why;
    /// <summary>引导里建的桌面。</summary>
    private string _made = "";
    private string _here = "";
    /// <summary>打开引导时在哪个桌面，窗口都在那里。</summary>
    private readonly string _from;
    private (string Title, string Body) _sent;
    private bool _busy, _dragged;

    internal GuideWindow(IGuideActions actions, string here)
    {
        _actions = actions;
        _here = _from = here;
        InitializeComponent();
        Stage.Pressing += ShowPress;
        _look = new Look(this, clickThrough: false);
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW));
        };
        MouseLeftButtonDown += (_, _) =>
        {
            double left = Left, top = Top;
            DragMove(); // 挡住东西时可以拖走，之后就不再自己换位置
            if (Left != left || Top != top) _dragged = true;
        };
        SizeChanged += (_, _) => Place();
        foreach (var l in Lang.All)
        {
            var b = new RadioButton { Content = l.Name, Tag = l.Code, GroupName = "Language", Style = (Style)FindResource("Tongue") };
            b.Click += (_, _) => _actions.SetLanguage(l.Code);
            Languages.Children.Add(b);
        }
        Closed += (_, _) => _actions.GuideClosed();
        Fill();
    }

    /// <summary>引导里已经说清楚了，不用再在右下角提示一遍。</summary>
    internal bool Covers => _page is not (Page.Why or Page.Done);

    internal void Open()
    {
        if (Win32WindowHost.TestQuiet) ShowActivated = false;
        _look.Reveal(Show, () =>
        {
            Stage.Play(GuideStage.Scene.Sort, restart: true); // 露出来了才从头开始演
            BringUp();
        });
    }

    internal void BringUp()
    {
        DesktopFollow.Bring(this);
        if (Win32WindowHost.TestQuiet) return;
        Activate();
        if (_page == Page.Name) NameBox.Focus();
        else MainButton.Focus();
    }

    /// <summary>换了语言。</summary>
    internal void Relabel() => Fill();

    // ---------------- 外面发生的事 ----------------

    internal void OnDesktop(string name)
    {
        if (name == _here) return;
        _here = name;
        if (_page == Page.Back && name != _made) Go(Page.Send); // 回去了
        else if (_page is Page.Send) Fill();
        DesktopFollow.Bring(this);
    }

    /// <summary>按了「只挪窗口」的快捷键。</summary>
    internal void OnSent(bool moved, string title, string body)
    {
        if (moved && _page is Page.Send or Page.Sent)
        {
            _sent = (title, body);
            Go(Page.Sent);
        }
        else Message(Say(title + T("。"), body));
    }

    // ---------------- 每一页 ----------------

    private void Go(Page page)
    {
        bool forward = page > _page;
        _page = page;
        Fill();
        Slide(forward);
        if (page == Page.Name && !Win32WindowHost.TestQuiet) NameBox.Focus();
    }

    /// <summary>翻页：新的一页从旁边滑进来。</summary>
    private void Slide(bool forward)
    {
        if (!GuideStage.Motion) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(320);
        var move = new TranslateTransform();
        Words.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(forward ? 36 : -36, 0, time) { EasingFunction = ease });
        Words.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
    }

    /// <summary>演示按键的时候，下面写着的键也跟着按下去。</summary>
    private void ShowPress(double amount)
    {
        if (!Keys.IsVisible) return;
        for (int i = 0; i < Keys.Items.Count; i++)
        {
            if (Keys.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter { } c || VisualTreeHelper.GetChildrenCount(c) == 0) continue;
            var cap = (Grid)VisualTreeHelper.GetChild(c, 0);
            if (cap.Children[1].Opacity == amount) continue;
            cap.Children[1].Opacity = amount;
            cap.RenderTransform = new TranslateTransform(0, 2 * amount);
        }
    }

    /// <summary>这一页演哪一幕。</summary>
    private void Perform()
    {
        Stage.From = _from;
        Stage.NumberSet = _actions.NumberSet;
        Stage.Made = _page == Page.Name ? NameBox.Text.Trim() : _made;
        Stage.Label = _actions.BadgeMode != "off";
        Stage.Play(_page switch
        {
            Page.Why => GuideStage.Scene.Sort,
            Page.Name => GuideStage.Scene.Make,
            Page.Back => GuideStage.Scene.Flip,
            Page.Send => _here == _made ? GuideStage.Scene.Flip : GuideStage.Scene.Send,
            Page.Sent => GuideStage.Scene.Sent,
            _ => GuideStage.Scene.Done,
        });
    }

    private void Fill()
    {
        UiText.Apply(this);
        string title, body = "", note = "", main = "", quiet = "";
        Hotkey? key = null;
        switch (_page)
        {
            case Page.Why:
                title = T("Windows 有多桌面，可是你用起来了吗？");
                body = T("挪个窗口，要先打开任务视图再拖过去。想跳到第四个桌面，快捷键只能一个一个翻。平时看屏幕，也不知道自己在哪个桌面。");
                note = T("有了 TaskRoom Free，这些都只要按一下键，或者看一眼。");
                main = T("花 1 分钟试一下");
                quiet = T("先不用，直接开始");
                break;
            case Page.Name:
                title = T("你手上正在忙什么？");
                body = T("给它一个自己的桌面。现在开着的窗口都留在原处，不会关掉。");
                main = T("建好，带我过去");
                break;
            case Page.Back:
                title = F($"你到了「{_made}」");
                body = Say(T("刚才的窗口都还在原来的桌面。"), _actions.BackKey is null ? T("点下面的按钮回去看看。") : T("按这个键回去看看，再按一次又过来："));
                key = _actions.BackKey;
                note = key is null ? "" : T("只记住这一个，就够用了。");
                quiet = key is null ? T("切换") : T("按不了？点这里切换");
                break;
            case Page.Send when _here == _made:
                title = F($"把一个窗口送到「{_made}」");
                body = _actions.BackKey is { } b ? F($"先按 {b.Label} 回到原来的桌面，那里才有窗口。") : T("先切回原来的桌面，那里才有窗口。");
                quiet = T("跳过这一步");
                break;
            case Page.Send:
                title = F($"把一个窗口送到「{_made}」");
                key = _actions.SendKey;
                body = key is null ? F($"打开切换框（{_actions.SwitcherKey?.Label ?? T("托盘图标")}），选中「{_made}」，按 Shift+Enter。")
                    : _actions.BackKey is { } back && key.Value.SameAs(back with { Modifiers = back.Modifiers | Hotkey.MOD_SHIFT })
                        ? T("点一下要送走的窗口，再按刚才的键，多加一个 Shift：") : T("点一下要送走的窗口，再按：");
                quiet = T("跳过这一步");
                break;
            case Page.Sent:
                (title, body) = _sent;
                main = T("下一步");
                quiet = T("撤销");
                break;
            default:
                title = T("学会了。忘了也没关系");
                body = _actions.BadgeMode switch
                {
                    "always" => T("屏幕角落的小标签一直写着你在哪个桌面。"),
                    "hold" => T("长按 Ctrl+Shift，屏幕角落会写出你在哪个桌面。"),
                    _ => "",
                };
                note = _actions.SwitcherKey is { } s
                    ? F($"按 {s.Label}，或者再点一次开始菜单里的 TaskRoom Free，会列出全部桌面。") : T("再点一次开始菜单里的 TaskRoom Free，会列出全部桌面。");
                main = T("开始用");
                AutostartBox.IsChecked = _actions.AutostartOn;
                break;
        }
        StepText.Text = _page switch { Page.Why => Win32.Product.Name, Page.Name => "1 / 4", Page.Back => "2 / 4", Page.Done => "4 / 4", _ => "3 / 4" };
        TitleText.Text = title;
        Put(BodyText, body);
        Put(NoteText, note);
        Keys.ItemsSource = key?.Label.Split('+');
        Keys.Visibility = Seen(key is not null);
        NameRow.Visibility = Seen(_page == Page.Name);
        Placeholder.Text = T("例如：写报告");
        AutostartRow.Visibility = Seen(_page == Page.Done);
        Put(FullVersionText, _page == Page.Done ? FullVersion.TourText : "");
        LanguageRow.Visibility = Seen(_page == Page.Why);
        foreach (RadioButton r in Languages.Children) r.IsChecked = (string)r.Tag == Current;
        MainButton.Content = main;
        MainButton.Visibility = Seen(main.Length > 0);
        QuietButton.Content = quiet;
        QuietButton.Visibility = Seen(quiet.Length > 0);
        QuietButton.Margin = new Thickness(main.Length > 0 ? 0 : -10, 0, 0, 0); // 只有它时和上面的字对齐
        Message(null);
        OnName(this, null);
        Perform();
    }

    private static Visibility Seen(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

    private static void Put(TextBlock t, string text)
    {
        t.Text = text;
        t.Visibility = Seen(text.Length > 0);
    }

    private void Message(string? text) => Put(MessageText, text ?? "");

    /// <summary>前两页在屏幕中间；后面要用别的窗口，放到下边中间（左下是角标，右下是提示）。</summary>
    private void Place()
    {
        if (_dragged) return;
        if (Win32WindowHost.TestQuiet)
        {
            Left = Top = -20000; // 后台测试时放在屏幕外
            return;
        }
        var work = SystemParameters.WorkArea;
        Left = work.Left + (work.Width - ActualWidth) / 2;
        Top = _page is Page.Why or Page.Name ? work.Top + Math.Max(0, (work.Height - ActualHeight) * 0.42) : work.Bottom - ActualHeight - 16;
    }

    // ---------------- 按钮 ----------------

    private void OnName(object sender, TextChangedEventArgs? e)
    {
        Placeholder.Visibility = Seen(NameBox.Text.Length == 0);
        MainButton.IsEnabled = !_busy && (_page != Page.Name || NameBox.Text.Trim().Length > 0);
        if (_page == Page.Name) Stage.Made = NameBox.Text.Trim();
    }

    private void OnExample(object sender, RoutedEventArgs e)
    {
        NameBox.Text = (string)((Button)sender).Content;
        NameBox.CaretIndex = NameBox.Text.Length;
        NameBox.Focus();
    }

    internal void OnMain(object? sender, RoutedEventArgs? e)
    {
        switch (_page)
        {
            case Page.Why: Go(Page.Name); break;
            case Page.Name when NameBox.Text.Trim() is { Length: > 0 } name && !_busy: Create(name); break;
            case Page.Sent: Go(Page.Done); break;
            case Page.Done: Close(); break;
        }
    }

    private void Create(string name)
    {
        _busy = true;
        OnName(this, null);
        _actions.Create(name, (error, made) =>
        {
            _busy = false;
            OnName(this, null);
            if (error is not null)
            {
                Message(error);
                return;
            }
            _made = _here = made;
            Go(Page.Back);
        });
    }

    internal void OnQuiet(object? sender, RoutedEventArgs? e)
    {
        switch (_page)
        {
            case Page.Why: Close(); break;
            case Page.Back: _actions.Back(); break;
            case Page.Send: Go(Page.Done); break;
            case Page.Sent:
                _actions.Undo((ok, title, body) =>
                {
                    if (ok) Go(Page.Send);
                    Message(ok ? title + T("。") : Say(title + T("。"), body));
                });
                break;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnAutostart(object sender, RoutedEventArgs e)
    {
        string? error = _actions.SetAutostart(AutostartBox.IsChecked == true);
        AutostartBox.IsChecked = _actions.AutostartOn;
        Message(error);
    }

    /// <summary>仅供测试：填好名字。</summary>
    internal void TypeName(string name) => NameBox.Text = name;

    /// <summary>仅供测试：现在这一页上看得到的字。</summary>
    internal string Read() => string.Join("\n", new[]
    {
        $"page={_page}", TitleText.Text, BodyText.Text, Keys.Visibility == Visibility.Visible ? string.Join("+", (string[])Keys.ItemsSource) : "",
        NoteText.Text, FullVersionText.Text, MessageText.Text, $"[{MainButton.Content}] [{QuietButton.Content}]",
    }.Where(s => s.Length > 0));

    private const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);
}
