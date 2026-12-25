using System.Windows;
using System.Windows.Threading;

namespace TaskRoom.App;

/// <summary>屏幕右下角的提示，几秒后自动消失。不抢焦点，鼠标可以穿过它点到下面的窗口。</summary>
public partial class Toast : Window
{
    private readonly DispatcherTimer _timer = new();
    private readonly Look _look;

    public Toast()
    {
        InitializeComponent();
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Hide();
        };
        _look = new Look(this, clickThrough: true);
    }

    public enum Kind { Info, Warning, Error }

    /// <summary>屏幕上已经放了快捷键便签的那一块：提示出现在它上面，不盖住。</summary>
    internal Func<Rect?>? Avoid { get; set; }

    /// <param name="number">项目的编号，显示在左边的图标里；0 = 用 TaskRoom 的图标。</param>
    public void Show(string title, string body = "", string detail = "", Kind kind = Kind.Info, double seconds = 3, int number = 0)
    {
        if (Win32WindowHost.TestQuiet) return;
        Fill(title, body, detail, kind, number);
        if (IsVisible) _look.Refresh();
        else _look.Reveal(base.Show);
        DesktopFollow.Bring(this);
        UpdateLayout();
        var work = SystemParameters.WorkArea;
        Left = work.Right - ActualWidth - 16;
        Top = work.Bottom - ActualHeight - 16;
        if (Avoid?.Invoke() is { } a && a.IntersectsWith(new Rect(Left, Top, ActualWidth, ActualHeight)))
        {
            if (a.Top - 8 - ActualHeight >= work.Top) Top = a.Top - 8 - ActualHeight;
            else Left = Math.Max(work.Left, a.Left - 8 - ActualWidth);
        }

        _timer.Stop();
        _timer.Interval = TimeSpan.FromSeconds(seconds);
        _timer.Start();
    }

    internal void Fill(string title, string body, string detail, Kind kind, int number)
    {
        string icon = kind != Kind.Info ? "!" : number > 0 ? number.ToString() : "";
        IconText.Text = icon;
        IconArt.Visibility = icon.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        IconBox.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, kind switch
        {
            Kind.Warning => "WarnIcon",
            Kind.Error => "BadIcon",
            _ => "Accent",
        });
        TitleText.Text = title;
        BodyText.Text = body;
        BodyText.Visibility = body.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetailText.Text = detail;
        DetailText.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
