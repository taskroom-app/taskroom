using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>一个键和它的作用。<see cref="KeysCard"/> 里的一行。</summary>
internal sealed record KeysRow(string Key, string What);

/// <summary>要先按住同一组修饰键的几行。Ctrl+Alt+Shift 只写一次，剩下要记的就只有一个键。</summary>
internal sealed record KeysGroup(string Head, IReadOnlyList<KeysRow> Rows);

/// <summary>
/// 快捷键便签：和角标一起出现，列出常用的快捷键。点它、拖它都不抢焦点：
/// 便签上写的键大多是对「当前窗口」用的，看一眼不能把当前窗口换掉。
/// </summary>
public partial class KeysCard : Window
{
    private readonly Look _look;
    private readonly Action _closed;
    private readonly Action<double, double> _moved;
    private string _content = "";
    private double _right, _bottom;
    private Rect? _avoid;
    private Point? _grab;

    /// <param name="closed">点了 ×。</param>
    /// <param name="moved">拖到了新的地方：离屏幕右边、下边多远。</param>
    internal KeysCard(Action closed, Action<double, double> moved)
    {
        _closed = closed;
        _moved = moved;
        InitializeComponent();
        Left = Top = -20000; // 先在屏幕外，量好大小再放过去
        _look = new Look(this, clickThrough: false);
        SourceInitialized += (_, _) =>
        {
            WindowFollower.MakeToolWindow(Handle, activates: false);
            HwndSource.FromHwnd(Handle)!.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) =>
            {
                if (msg != WindowFollower.WM_MOUSEACTIVATE) return IntPtr.Zero;
                handled = true;
                return WindowFollower.MA_NOACTIVATE;
            });
        };
        SizeChanged += (_, _) => Place();
    }

    private IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    /// <summary>显示出来；已经显示着的，内容、位置有变化就跟着变。</summary>
    /// <param name="right">离屏幕右边多远。</param>
    /// <param name="avoid">不能盖住的地方（角标）。</param>
    internal void Put(IReadOnlyList<KeysGroup> groups, string closeTip, double right, double bottom, Rect? avoid)
    {
        string content = string.Join('\n', groups.Select(g => g.Head + string.Concat(g.Rows.Select(r => $"\n{r.Key}\t{r.What}"))));
        if (content != _content)
        {
            _content = content;
            Groups.ItemsSource = groups;
        }
        CloseButton.ToolTip = closeTip;
        _avoid = avoid;
        if (_grab is null) (_right, _bottom) = (right, bottom);
        if (IsVisible) _look.Refresh();
        else _look.Reveal(Show);
        Place();
    }

    /// <summary>占着屏幕上哪一块；没有显示时为 null。</summary>
    internal Rect? Area => IsVisible ? new Rect(Left + Shift, Top, ActualWidth, ActualHeight) : null;

    /// <summary>同上，用 Windows 的像素。</summary>
    internal WindowRect? PixelArea => IsVisible && WindowFollower.OwnRect(Handle) is { } r
        ? Win32WindowHost.TestQuiet ? new WindowRect(r.Left + NoteWindow.TestShift, r.Top, r.Right + NoteWindow.TestShift, r.Bottom) : r
        : null;

    /// <summary>后台测试时整个往左挪这么多，不出现在屏幕上。</summary>
    private double Shift => Win32WindowHost.TestQuiet ? NoteWindow.TestShift / VisualTreeHelper.GetDpi(this).DpiScaleX : 0;

    // ---------------- 位置 ----------------

    private void Place()
    {
        if (!IsVisible || ActualWidth == 0) return;
        var work = SystemParameters.WorkArea;
        // 屏幕变小了也要整张看得见。
        double left = Math.Max(work.Left, work.Right - Math.Max(0, _right) - ActualWidth);
        double top = Math.Max(work.Top, work.Bottom - Math.Max(0, _bottom) - ActualHeight);
        if (_grab is null && _avoid is { } a && a.IntersectsWith(new Rect(left, top, ActualWidth, ActualHeight)))
            top = a.Top - work.Top > work.Bottom - a.Bottom ? Math.Max(work.Top, a.Top - Gap - ActualHeight) : a.Bottom + Gap;
        if (Math.Abs(Left - (left - Shift)) > 0.1) Left = left - Shift;
        if (Math.Abs(Top - top) > 0.1) Top = top;
    }

    private const double Gap = 8;

    // 不用 DragMove：不抢焦点的窗口，Windows 要等松手才画出新位置。
    private void OnGrab(object sender, MouseButtonEventArgs e)
    {
        _grab = e.GetPosition(this);
        Root.CaptureMouse();
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (_grab is not { } from) return;
        var at = e.GetPosition(this);
        MoveBy(at.X - from.X, at.Y - from.Y);
    }

    private void OnDrop(object sender, MouseButtonEventArgs e) => Root.ReleaseMouseCapture();

    private void OnLost(object sender, MouseEventArgs e)
    {
        if (_grab is null) return;
        _grab = null;
        _moved(_right, _bottom);
        Place();
    }

    private void MoveBy(double x, double y)
    {
        var work = SystemParameters.WorkArea;
        _right = Math.Clamp(work.Right - (Left + Shift) - ActualWidth - x, 0, Math.Max(0, work.Width - ActualWidth));
        _bottom = Math.Clamp(work.Bottom - Top - ActualHeight - y, 0, Math.Max(0, work.Height - ActualHeight));
        Place();
    }

    private void OnClose(object sender, RoutedEventArgs e) => _closed();

    // ---------------- 仅供测试 ----------------

    internal void Drag(double x, double y)
    {
        _grab = new Point();
        MoveBy(x, y);
        OnLost(this, null!);
    }

    internal string Read() => Area is not { } a ? "hidden" : FormattableString.Invariant($"{a.Left:0},{a.Top:0},{a.Width:0},{a.Height:0}\n{_content}");
}
