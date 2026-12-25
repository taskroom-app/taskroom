using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>
/// 贴在程序窗口里的便签，跟着窗口走。一次只显示一张：在最前面的那个程序的。
/// 显示时不抢焦点；点进去才能写字，写的字自动保存。
/// </summary>
public partial class NoteWindow : Window
{
    private readonly Look _look;
    private readonly WindowFollower _follower = new();
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Action<AppNote> _changed;
    private AppNote? _note;
    private bool _filling, _placing, _dragging;

    /// <param name="changed">内容、位置或样子变了，要保存。字删光了 = 不要这张便签了。</param>
    internal NoteWindow(Action<AppNote> changed)
    {
        _changed = changed;
        InitializeComponent();
        Left = Top = -20000; // 先在屏幕外，量好大小再放过去
        Input.MaxLength = AppNotes.MaxLength;
        _look = new Look(this, clickThrough: false);
        SourceInitialized += (_, _) =>
        {
            WindowFollower.MakeToolWindow(Handle);
            HwndSource.FromHwnd(Handle)!.AddHook(OnMessage);
        };
        _follower.Moved += Place;
        SizeChanged += (_, _) => Place();
        _save.Tick += (_, _) => Commit();
        Deactivated += (_, _) =>
        {
            Commit();
            Ask(false);
            if (_note is { Text: "" }) Leave(); // 一个字都没写就走开了
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Finish();
        };
        Closed += (_, _) => _follower.Dispose();
    }

    private IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    /// <summary>正贴着的窗口；没有显示时为 0。</summary>
    internal IntPtr Target => _follower.Target;

    /// <summary>贴到这个窗口上。</summary>
    internal void ShowOn(IntPtr target, AppNote note, string program)
    {
        if (_note != note)
        {
            Commit();
            _filling = true;
            _note = note;
            Input.Text = note.Text;
            _filling = false;
            Ask(false);
        }
        NameText.Text = program;
        Placeholder.Visibility = note.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowFolded();
        _look.Refresh();
        _follower.Follow(target);
        Place();
    }

    /// <summary>把光标放进去，可以直接打字。</summary>
    internal void Write()
    {
        if (_note is null) return;
        Fold(false);
        if (!Win32WindowHost.TestQuiet) Activate();
        Input.Focus();
        Input.CaretIndex = Input.Text.Length;
    }

    /// <summary>写完了，焦点还给程序。</summary>
    internal void Finish()
    {
        var target = Target;
        Commit();
        if (_note is { Text: "" }) Leave();
        if (target != IntPtr.Zero && !Win32WindowHost.TestQuiet) WindowApi.Activate(target);
    }

    /// <summary>程序不在最前面了，收起来。</summary>
    internal void Leave()
    {
        Commit();
        _follower.Follow(IntPtr.Zero);
        _note = null;
        Hide();
    }

    /// <summary>写到一半的也马上保存。</summary>
    internal void Commit()
    {
        _save.Stop();
        if (_note is not { } n || n.Text == Input.Text) return;
        n.Text = Input.Text.Trim().Length == 0 ? "" : Input.Text;
        _changed(n);
    }

    /// <summary>后台测试时整个往左挪这么多，不出现在屏幕上。</summary>
    internal const int TestShift = 20000;

    // ---------------- 位置 ----------------

    /// <summary>屏幕上已经放了快捷键便签的那一块，不和它叠在一起。</summary>
    internal Func<WindowRect?>? Avoid { get; init; }

    /// <summary>要让开的地方变了，重新放一次。</summary>
    internal void Rearrange() => Place();

    /// <summary>放到窗口右下角。程序全屏时不挡在上面，退出全屏后再出来。</summary>
    private void Place()
    {
        if (_placing || _note is null || Target == IntPtr.Zero) return;
        if (WindowFollower.Spot(Target) is null)
        {
            if (IsVisible) Hide();
            return;
        }
        _placing = true;
        try
        {
            if (!IsVisible) _look.Reveal(Show);
            if (WindowFollower.OwnRect(Handle) is { } own && Corner(own.Width, own.Height) is var (left, top) && (left != own.Left || top != own.Top))
                WindowFollower.PlaceOwn(Handle, left, top);
        }
        finally { _placing = false; }
    }

    /// <summary>便签这么大时，左上角放在哪里。窗口太小、或者伸到了屏幕外时，仍然整张看得见。</summary>
    private (int Left, int Top)? Corner(int width, int height)
    {
        if (_note is not { } n || WindowFollower.Spot(Target) is not { } s) return null;
        int left = Math.Max(s.Window.Right - (int)Math.Round(n.Right * s.Scale) - width, s.Window.Left);
        int top = Math.Max(s.Window.Bottom - (int)Math.Round(n.Bottom * s.Scale) - height, s.Window.Top);
        left = Math.Clamp(left, s.Screen.Left, Math.Max(s.Screen.Left, s.Screen.Right - width));
        top = Math.Clamp(top, s.Screen.Top, Math.Max(s.Screen.Top, s.Screen.Bottom - height));
        if (Avoid?.Invoke() is { } a && left < a.Right && left + width > a.Left && top < a.Bottom && top + height > a.Top)
        {
            int gap = (int)Math.Round(8 * s.Scale);
            if (a.Left - gap - width >= s.Screen.Left) left = a.Left - gap - width;
            else top = Math.Max(s.Screen.Top, a.Top - gap - height);
        }
        return (Win32WindowHost.TestQuiet ? left - TestShift : left, top);
    }

    /// <summary>写长了、收起或展开时，右下角不动，往左上长。</summary>
    private IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WindowFollower.WM_WINDOWPOSCHANGING && !_dragging) WindowFollower.OnSizing(l, Corner);
        return IntPtr.Zero;
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (_note is not { } n) return;
        _placing = _dragging = true; // 拖的时候不要被拉回去
        try { DragMove(); }
        finally { _placing = _dragging = false; }
        Dropped(n);
    }

    /// <summary>拖完了：记住离窗口右下角多远。拖到窗口外面的，贴回边上。</summary>
    internal void Dropped(AppNote n)
    {
        if (WindowFollower.Spot(Target) is not { } s || WindowFollower.OwnRect(Handle) is not { } own) return;
        double right = Math.Clamp((s.Window.Right - own.Right) / s.Scale, 0, Math.Max(0, (s.Window.Width - own.Width) / s.Scale));
        double bottom = Math.Clamp((s.Window.Bottom - own.Bottom) / s.Scale, 0, Math.Max(0, (s.Window.Height - own.Height) / s.Scale));
        if (Math.Abs(right - n.Right) + Math.Abs(bottom - n.Bottom) > 0.5)
        {
            (n.Right, n.Bottom) = (right, bottom);
            if (n.Text.Length > 0) _changed(n);
        }
        Place();
    }

    // ---------------- 按钮 ----------------

    private void OnText(object sender, RoutedEventArgs e)
    {
        Placeholder.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_filling) return;
        Ask(false);
        _save.Stop();
        _save.Start();
    }

    private void OnFold(object sender, RoutedEventArgs e)
    {
        Commit();
        if (_note is { Text: "" }) Leave(); // 空的便签收成标签没有意义
        else Fold(true);
    }

    private void OnUnfold(object sender, RoutedEventArgs e) => Fold(false);

    private void Fold(bool on)
    {
        if (_note is not { } n || n.Folded == on) return;
        n.Folded = on;
        ShowFolded();
        if (n.Text.Length > 0) _changed(n);
    }

    private void ShowFolded()
    {
        bool folded = _note is { Folded: true };
        OpenPanel.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;
        FoldedPanel.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Input.Text.Trim().Length > 0 && AskBar.Visibility != Visibility.Visible)
        {
            Ask(true);
            return;
        }
        Input.Text = "";
        Commit();
        Finish();
    }

    /// <summary>仅供测试：现在的样子和位置。</summary>
    internal string Read() => _note is not { } n || !IsVisible || WindowFollower.OwnRect(Handle) is not { } r ? "hidden"
        : $"{n.Exe} {(n.Folded ? "folded" : "open")} {r.Left + (Win32WindowHost.TestQuiet ? TestShift : 0)},{r.Top},{r.Width},{r.Height} right={n.Right:0} bottom={n.Bottom:0} text={Input.Text}";

    /// <summary>仅供测试：写字、收起、展开、删除。</summary>
    internal void Do(string what, string text)
    {
        switch (what)
        {
            case "text": Input.Text = text; Commit(); break;
            case "fold": OnFold(this, new RoutedEventArgs()); break;
            case "unfold": Fold(false); break;
            case "delete": OnDelete(this, new RoutedEventArgs()); break;
        }
    }

    private void Ask(bool on) => AskBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
}
