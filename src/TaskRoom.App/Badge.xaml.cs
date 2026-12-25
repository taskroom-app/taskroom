using System.Windows;
using System.Windows.Threading;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>
/// 屏幕角落的小标签：现在是第几个、哪个项目。叫出来后一直停在那里，直到再收起。不抢焦点，鼠标能穿过去。
/// 有程序全屏时（看视频、演示、游戏）自动藏起来。
/// </summary>
public partial class Badge : Window
{
    private const double Gap = 10;
    private readonly Look _look;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private string _corner = "off";
    private bool _shown;

    public Badge()
    {
        InitializeComponent();
        _look = new Look(this, clickThrough: true);
        _timer.Tick += (_, _) => Refresh();
        SizeChanged += (_, _) => Place();
        // 退出时窗口真的关闭了，定时器不能再去显示它。
        Closed += (_, _) =>
        {
            _shown = false;
            _timer.Stop();
            _previewEnd?.Stop();
        };
    }

    /// <summary>叫出来还是收起（全屏时即使叫出来也先藏着）。</summary>
    public bool Shown
    {
        get => _shown && _corner != "off";
        set
        {
            _previewEnd?.Stop(); // 叫出来或收起都算数，不再等预览结束
            _previewEnd = null;
            _shown = value;
            Refresh();
        }
    }

    /// <summary>共享屏幕时先不显示（桌面名也不想让别人看到），结束后恢复原样。</summary>
    public bool Quiet
    {
        get => _quiet;
        set
        {
            _quiet = value;
            Refresh();
        }
    }

    private bool _quiet;

    /// <summary>改位置时叫出来看几秒；本来就显示着的不收起。</summary>
    public void Preview(TimeSpan time)
    {
        if (_shown && _previewEnd is null) return;
        Shown = true;
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) =>
        {
            Shown = false;
        };
        timer.Start();
        _previewEnd = timer;
    }

    private DispatcherTimer? _previewEnd;

    /// <summary>可选的位置；其他值都当作不显示。</summary>
    public static readonly string[] Corners = ["bottom-left", "bottom-right", "top-left", "top-right", "top-center", "bottom-center"];

    public void SetCorner(string corner)
    {
        _corner = Corners.Contains(corner, StringComparer.OrdinalIgnoreCase) ? corner.ToLowerInvariant() : "off";
        Refresh();
    }

    public void SetProject(int number, string name)
    {
        NumberText.Text = number.ToString();
        NameText.Text = name;
        Refresh();
    }

    /// <summary>显示、收起或位置可能变了；显示着的时候每 2 秒也有一次。</summary>
    public event Action? Refreshed;

    /// <summary>占着屏幕上哪一块；没有显示时为 null。</summary>
    internal Rect? Area => IsVisible && !Win32WindowHost.TestQuiet ? new Rect(Left, Top, ActualWidth, ActualHeight) : null;

    /// <summary>有程序在全屏。后台测试用的隐形桌面，Windows 总说是全屏，所以由测试自己指定。</summary>
    internal static bool FullScreen => Win32WindowHost.TestQuiet ? TestFullScreen : UserPresence.FullScreen();
    internal static bool TestFullScreen { get; set; }

    private void Refresh()
    {
        Update();
        Refreshed?.Invoke();
    }

    private void Update()
    {
        _timer.IsEnabled = Shown; // 收起时不用再看有没有全屏
        bool want = Shown && !Quiet && NameText.Text.Length > 0 && !FullScreen;
        if (want && !IsVisible)
        {
            _look.Reveal(() =>
            {
                Show();
                // 第一次显示时 Windows 会把小窗口撑大，重新按内容量一次。
                SizeToContent = SizeToContent.Manual;
                SizeToContent = SizeToContent.WidthAndHeight;
            });
        }
        else if (!want && IsVisible) Hide();
        if (!want) return;
        _look.Refresh(); // 换了深浅主题
        Place(); // 换显示器、改缩放、任务栏挪位置后跟过去
    }

    private void Place()
    {
        if (Win32WindowHost.TestQuiet)
        {
            Left = Top = -20000; // 后台测试时放在屏幕外
            return;
        }
        var work = SystemParameters.WorkArea;
        Left = _corner.EndsWith("left") ? work.Left + Gap
            : _corner.EndsWith("right") ? work.Right - ActualWidth - Gap
            : work.Left + (work.Width - ActualWidth) / 2;
        Top = _corner.StartsWith("top") ? work.Top + Gap : work.Bottom - ActualHeight - Gap;
    }
}
