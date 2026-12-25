using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TaskRoom.App;

/// <summary>
/// 上手引导顶上那块会动的小屏幕：每一页演示这一页在说的事。
/// 整幅画只由「哪一幕、第几秒」决定，每一帧重画一遍，所以测试时能停在任意一刻。
/// Windows 里关了动画效果时，停在最能说明问题的那一刻。
/// </summary>
internal sealed class GuideStage : FrameworkElement
{
    internal enum Scene
    {
        /// <summary>一屏乱窗口分到三个桌面，再按数字键跳来跳去。</summary>
        Sort,
        /// <summary>旁边长出一个新桌面，名字跟着输入框变。</summary>
        Make,
        /// <summary>按一下键，两个桌面来回滑。</summary>
        Flip,
        /// <summary>点一个窗口，按键，窗口飞到另一个桌面。</summary>
        Send,
        Sent,
        Done,
    }

    private readonly DrawingVisual _back = new(), _picture = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<(string, double, uint, double), FormattedText> _texts = [];
    private Scene _scene;
    private Scene? _before;
    private double _since, _beforeSince, _woken, _typedAt = -9, _lastFrame = -1, _lastBack = -1;
    private string _made = "";
    private bool _running, _busy;

    public GuideStage()
    {
        AddVisualChild(_back);
        AddVisualChild(_picture);
        IsVisibleChanged += (_, _) => Run();
        SizeChanged += (_, _) => Draw();
        ClipToBounds = true;
    }

    /// <summary>原来的桌面叫什么。</summary>
    public string From { get; set; } = "";

    /// <summary>跳到第几个桌面时，和数字一起按的键。各国键盘不一样。</summary>
    public string NumberSet { get; set; } = Settings.DefaultNumbers[0];

    /// <summary>新桌面叫什么。空的时候是一个虚线框，填了字就长出来。</summary>
    public string Made
    {
        get => _made;
        set
        {
            if (value.Length > 0 != _made.Length > 0) _typedAt = Now;
            if (_made == value) return;
            _made = value;
            _woken = Now;
            _busy = true; // 名字变了，至少再画一次
            Run();
        }
    }

    /// <summary>屏幕角落有没有写着桌面名的角标。</summary>
    public bool Label { get; set; } = true;

    /// <summary>演示里的键按下了多少：0 = 没按，1 = 按到底。每帧一次。</summary>
    public event Action<double>? Pressing;

    /// <summary>要不要动。跟着 Windows 的「动画效果」开关；后台测试时不动。</summary>
    internal static bool Motion => ForceMotion ?? SystemParameters.ClientAreaAnimation && !Win32WindowHost.TestQuiet;
    internal static bool? ForceMotion { get; set; }

    /// <summary>仅供测试：时间停在第几秒。</summary>
    internal double? Frozen { get; set; }

    private double Now => Frozen ?? _clock.Elapsed.TotalSeconds;

    /// <summary>换一幕，前一幕淡出。已经在演这一幕时接着演。</summary>
    public void Play(Scene scene, bool restart = false)
    {
        if (scene != _scene || restart)
        {
            (_before, _beforeSince) = (restart ? null : _scene, _since);
            (_scene, _since) = (scene, Now);
        }
        _woken = Now;
        Run();
    }

    // ---------------- 每一帧 ----------------

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _back : _picture;
    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // 空的地方也能按住拖动卡片

    /// <summary>放着两分钟没人理，就停下来，不一直占着显卡。</summary>
    private bool Moving => Motion && Now - _woken < 120;

    /// <summary>看得见才一帧一帧地画。</summary>
    private void Run()
    {
        bool run = IsVisible && Moving && Frozen is null;
        if (run != _running)
        {
            _running = run;
            if (run) CompositionTarget.Rendering += OnFrame;
            else CompositionTarget.Rendering -= OnFrame;
        }
        if (!run) Draw();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        double now = Now;
        if (now - _lastFrame < 0.012) return; // 高刷新率的屏幕上也不用画那么多次
        _lastFrame = now;
        if (!Moving)
        {
            Run();
            return;
        }
        if (now - _lastBack >= 0.12 && RenderCapability.Tier > 0) Backdrop(now); // 飘得很慢，用不着每一帧都画；没有显卡加速时不飘
        bool busy = Busy(now);
        if (busy || _busy) Drawn(); // 停下来的那一刻也要画一次
        _busy = busy;
    }

    internal void Draw()
    {
        if (ActualWidth == 0) return;
        Backdrop(Moving ? Now : 0);
        Drawn();
    }

    private void Drawn()
    {
        bool moving = Moving;
        double t = moving ? Now - _since : Still(_scene);
        using (var dc = _picture.RenderOpen())
        {
            double p = moving && _before is not null ? Seg(t, 0, 0.35) : 1;
            if (p < 1)
            {
                dc.PushOpacity(1 - p);
                Paint(dc, _before!.Value, Now - _beforeSince);
                dc.Pop();
                dc.PushOpacity(p);
            }
            Paint(dc, _scene, t);
            if (p < 1) dc.Pop();
        }
        Pressing?.Invoke(moving ? PressAt(_scene, t) : 0);
    }

    private static double Still(Scene s) => s switch { Scene.Sort => 6.6, Scene.Flip => 2.4, Scene.Send => 2.15, _ => 100 };

    private const double SortLoop = 9.2, FlipLoop = 4.6, SendLoop = 5.4;

    /// <summary>前景这会儿有没有在动。没有动的时候不重画，省电。</summary>
    private bool Busy(double now)
    {
        double t = now - _since;
        if (t < 0.45) return true; // 换幕的淡入淡出
        static bool Any(double t, params ReadOnlySpan<(double From, double To)> spans)
        {
            foreach (var (from, to) in spans) if (t >= from && t <= to) return true;
            return false;
        }
        return _scene switch
        {
            Scene.Sort => Any(t % SortLoop, (0, 1.95), (2.45, 4.2), (4.4, 4.95), (5.6, 6.15), (6.8, 7.35), (SortLoop - 0.5, SortLoop)),
            Scene.Make => _made.Length == 0 || now - _typedAt < 0.6,
            Scene.Flip => Any(t % FlipLoop, (0.85, 1.55), (3.15, 3.85)),
            Scene.Send => Any(t % SendLoop, (0, 2.95), (SendLoop - 0.55, SendLoop)),
            Scene.Sent => t < 1,
            _ => t < 2.5 || Label && (t - 1.6) % 2.4 < 1.4,
        };
    }

    private static double PressAt(Scene s, double t) => s switch
    {
        Scene.Flip => Math.Max(Key(t % FlipLoop, 0.9), Key(t % FlipLoop, 3.2)),
        Scene.Send => Key(t % SendLoop, 1.6),
        _ => 0,
    };

    /// <summary>一次按键：很快按下，停一下，再松开。</summary>
    private static double Key(double t, double at) => Out(Seg(t, at, at + 0.09)) - InOut(Seg(t, at + 0.27, at + 0.45));

    private void Paint(DrawingContext dc, Scene scene, double t)
    {
        switch (scene)
        {
            case Scene.Sort: Sort(dc, t % SortLoop); break;
            case Scene.Make: Make(dc, t); break;
            case Scene.Flip: Flip(dc, t % FlipLoop); break;
            case Scene.Send: Send(dc, t % SendLoop); break;
            case Scene.Sent: SentTo(dc, t); break;
            default: Done(dc, t); break;
        }
    }

    // ---------------- 每一幕 ----------------

    private double Middle => ActualWidth / 2;
    private Rect Big => new(Middle - 108, (ActualHeight - 121.5) / 2, 216, 121.5);
    private Rect Half(int side) => new(side == 0 ? Middle - 13 - 156 : Middle + 13, 30, 156, 87.75);
    private Rect Third(int i) => new(Middle - 57 + (i - 1) * 130, 35, 114, 64.125);

    // 每个窗口：画什么，乱放时在哪，收好后在哪（都是占屏幕的比例）。第 i 个归第 i % 3 个桌面。
    private static readonly (Kind Kind, Rect Mess, Rect Tidy)[] Windows9 =
    [
        (Kind.Doc, new(.04, .07, .40, .52), new(.05, .09, .43, .74)), (Kind.Code, new(.30, .03, .42, .50), new(.05, .09, .53, .74)), (Kind.Photo, new(.58, .10, .38, .48), new(.05, .09, .52, .46)),
        (Kind.Sheet, new(.14, .34, .42, .48), new(.52, .09, .43, .35)), (Kind.Calendar, new(.50, .40, .34, .46), new(.62, .09, .33, .35)), (Kind.Chat, new(.66, .30, .30, .56), new(.61, .09, .34, .74)),
        (Kind.Chart, new(.03, .46, .34, .42), new(.52, .48, .43, .35)), (Kind.Mail, new(.27, .22, .40, .46), new(.62, .48, .33, .35)), (Kind.Music, new(.42, .54, .34, .34), new(.05, .59, .52, .24)),
    ];

    private void Sort(DrawingContext dc, double t)
    {
        double fade = Seg(t, 0, 0.25) - Seg(t, SortLoop - 0.45, SortLoop);
        dc.PushOpacity(fade);
        const double go = 2.5;
        double m = InOut(Seg(t, go, go + 0.85));
        // 跳到第几个桌面
        double first = Seg(t, 4.55, 4.75), at = InOut(Seg(t, 5.75, 6.05)) + InOut(Seg(t, 6.95, 7.25));

        foreach (int i in new[] { 0, 2, 1 })
        {
            double on = first * Math.Max(0, 1 - Math.Abs(at - i));
            var r = Mix(i == 1 ? Big : Shrink(Big, 0.55), Third(i), m);
            r.Inflate(4 * on, 2.25 * on);
            dc.PushOpacity(i == 1 ? 1 : Seg(t, go, go + 0.3));
            Screen(dc, r, i == 1 ? 0 : i == 0 ? 0 : 2, i == 1 ? m : 0, 1, on);
            dc.Pop();
        }
        for (int i = 0; i < Windows9.Length; i++)
        {
            var (kind, mess, tidy) = Windows9[i];
            double pop = Back(Seg(t, 0.25 + i * 0.16, 0.6 + i * 0.16)), p = InOut(Seg(t, go + i * 0.035, go + 0.75 + i * 0.035));
            if (pop <= 0) continue;
            int g = i % 3;
            double on = first * Math.Max(0, 1 - Math.Abs(at - g));
            var home = Third(g);
            home.Inflate(4 * on, 2.25 * on);
            var r = Mix(In(Big, mess), In(home, tidy), p);
            r.Offset(0, -10 * Math.Sin(Math.PI * p));
            Pane(dc, Shrink(r, 0.6 + 0.4 * pop), kind, Math.Min(1, pop));
        }
        double names = Seg(t, go + 0.8, go + 1.15);
        string[] says = [T("工作"), T("学习"), T("私事")];
        for (int i = 0; i < 3 && names > 0; i++) Caption(dc, says[i], Third(i), names, i);

        double keys = Out(Seg(t, 3.8, 4.15));
        if (keys > 0)
        {
            int n = t < 5.55 ? 1 : t < 6.75 ? 2 : 3;
            double press = Math.Max(Key(t, 4.45), Math.Max(Key(t, 5.65), Key(t, 6.85)));
            dc.PushOpacity(keys);
            double y = 134 + 8 * (1 - keys);
            var caps = NumberSet.Split('+').Select(k => (Text: k, Width: k.Length > 4 ? 44.0 : k.Length > 3 ? 40 : 36)).Append((n.ToString(CultureInfo.InvariantCulture), 28)).ToList();
            double x = Middle - (caps.Sum(c => c.Width) + 7 * (caps.Count - 1)) / 2;
            foreach (var (text, width) in caps)
            {
                Cap(dc, x + width / 2, y, width, text, press);
                x += width + 7;
            }
            dc.Pop();
        }
        dc.Pop();
    }

    private static readonly (Kind Kind, Rect At)[] Three =
        [(Kind.Doc, new(.05, .08, .44, .72)), (Kind.Chat, new(.54, .08, .40, .40)), (Kind.Photo, new(.40, .40, .44, .42))];
    private static readonly Rect Landing = new(.28, .16, .44, .50);

    private void Make(DrawingContext dc, double t)
    {
        double come = Motion ? Out(Seg(t, 0, 0.45)) : 1;
        var a = Half(0);
        a.Offset(Middle - 78 - a.X - (Middle - 78 - a.X) * come, 0); // 从中间让到左边
        Screen(dc, a, 0, 0, 1, 0);
        foreach (var (kind, at) in Three) Pane(dc, In(a, at), kind, 1);
        Caption(dc, From, a, come, 0);

        double age = Motion ? Now - _typedAt : 9;
        double p = _made.Length > 0 ? Back(Seg(age, 0, 0.5)) : 1 - Out(Seg(age, 0, 0.25));
        var b = Half(1);
        if (p < 1)
        {
            double pulse = 0.65 + 0.35 * Math.Cos(t * 2.6);
            dc.PushOpacity(come * Math.Clamp(1 - p, 0, 1) * (0.55 + 0.45 * pulse));
            var pen = new Pen(Paint(Accent), 1.6) { DashStyle = new DashStyle([4, 3], t * 2), DashCap = PenLineCap.Round };
            dc.DrawRoundedRectangle(Paint(Accent, 0.07), pen, b, 7, 7);
            var plus = new Pen(Paint(Accent), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var c = Center(b);
            dc.DrawLine(plus, new(c.X - 8, c.Y), new(c.X + 8, c.Y));
            dc.DrawLine(plus, new(c.X, c.Y - 8), new(c.X, c.Y + 8));
            dc.Pop();
        }
        if (p > 0)
        {
            Screen(dc, Shrink(b, 0.7 + 0.3 * p), 1, 0, Math.Min(1, p), 0);
            Caption(dc, _made, b, Math.Min(1, p), 1);
        }
    }

    private void Flip(DrawingContext dc, double t)
    {
        double x = InOut(Seg(t, 1.0, 1.5)) - InOut(Seg(t, 3.3, 3.8)); // 0 = 在新桌面，1 = 回到原来的
        var r = Big;
        Frame(dc, r, 0);
        dc.PushClip(new RectangleGeometry(r, 6, 6));
        foreach (var (left, palette, name) in new[] { (r.X + (x - 1) * r.Width, 0, From), (r.X + x * r.Width, 1, _made) })
        {
            if (left <= r.X - r.Width || left >= r.Right) continue;
            var s = new Rect(left, r.Y, r.Width, r.Height);
            Wallpaper(dc, s, palette, 1);
            if (palette == 0) foreach (var (kind, at) in Three) Pane(dc, In(s, at), kind, 1);
        }
        Taskbar(dc, r);
        if (Label) Badge(dc, r, x > 0.5 ? From : _made, Math.Abs(x - 0.5) * 2, x > 0.5 ? 0 : 1);
        dc.Pop();
    }

    private void Send(DrawingContext dc, double t)
    {
        double back = Seg(t, SendLoop - 0.5, SendLoop - 0.1);
        var (a, b) = (Half(0), Half(1));
        Screen(dc, a, 0, 0, 1, 0);
        Screen(dc, b, 1, 0, 1, 0);
        Pane(dc, In(a, Three[0].At), Three[0].Kind, 1);
        Pane(dc, In(a, Three[1].At), Three[1].Kind, 1);
        Caption(dc, From, a, 1, 0);
        Caption(dc, _made, b, 1, 1);

        var (kind, home) = Three[2];
        double p = InOut(Seg(t, 1.75, 2.5)), lift = Math.Sin(Math.PI * p);
        double picked = Seg(t, 1.0, 1.15) - Seg(t, 2.6, 2.9);
        if (back < 1)
        {
            var r = Mix(In(a, home), In(b, Landing), p);
            r.Offset(0, -20 * lift);
            Pane(dc, Shrink(r, 1 + 0.14 * lift), kind, 1 - back, picked);
        }
        if (t > SendLoop - 0.4) Pane(dc, In(a, home), kind, Seg(t, SendLoop - 0.4, SendLoop));

        // 鼠标过来点一下
        double come = InOut(Seg(t, 0.2, 0.9)), seen = Seg(t, 0.1, 0.35) - Seg(t, 1.5, 1.75);
        if (seen <= 0) return;
        var to = Center(In(a, home));
        var tip = new Point(to.X + 70 * (1 - come), to.Y + 46 * (1 - come));
        double ring = Seg(t, 0.95, 1.35);
        if (ring is > 0 and < 1) dc.DrawEllipse(null, new Pen(Paint(Accent, 1 - ring), 2), tip, 3 + 13 * ring, 3 + 13 * ring);
        dc.PushOpacity(seen);
        double push = 1 - 0.14 * (Seg(t, 0.88, 0.96) - Seg(t, 1.02, 1.15));
        dc.PushTransform(new MatrixTransform(push, 0, 0, push, tip.X, tip.Y));
        dc.DrawGeometry(Brushes.White, new Pen(Paint(0xFF1D1D1F), 1.1) { LineJoin = PenLineJoin.Round }, Arrow);
        dc.Pop();
        dc.Pop();
    }

    private void SentTo(DrawingContext dc, double t)
    {
        var (a, b) = (Half(0), Half(1));
        Screen(dc, a, 0, 0, 1, 0);
        Pane(dc, In(a, Three[0].At), Three[0].Kind, 1);
        Pane(dc, In(a, Three[1].At), Three[1].Kind, 1);
        Screen(dc, b, 1, 0, 1, Seg(t, 0.1, 0.4));
        Pane(dc, In(b, Landing), Three[2].Kind, 1);
        Caption(dc, From, a, 1, 0);
        Caption(dc, _made, b, 1, 1);
        Tick(dc, new Point(b.Right - 5, b.Y + 4), 13, t - 0.2);
    }

    private void Done(DrawingContext dc, double t)
    {
        var r = Big;
        Frame(dc, r, 0);
        dc.PushClip(new RectangleGeometry(r, 6, 6));
        Wallpaper(dc, r, 1, 1);
        Pane(dc, In(r, new(.10, .14, .40, .58)), Kind.Doc, 0.9);
        Pane(dc, In(r, new(.55, .20, .36, .48)), Kind.Photo, 0.9);
        Taskbar(dc, r);
        if (Label) Badge(dc, r, _made.Length > 0 ? _made : From, 1, 1, t > 1.6 && t < 100 ? (t - 1.6) % 2.4 / 1.3 : 0);
        dc.Pop();
        var c = Center(r);
        for (int i = 0; i < 30 && t is > 0.25 and < 2.4; i++)
        {
            double s = t - 0.25, angle = i * 2.39996, speed = 90 + 70 * (i * 37 % 11 / 11.0);
            var at = new Point(c.X + Math.Cos(angle) * speed * 1.5 * Out(s / 2), c.Y - 6 + Math.Sin(angle) * speed * 0.75 * Out(s / 2) + 34 * s * s);
            dc.PushTransform(new RotateTransform(i * 40 + s * (i % 2 == 0 ? 260 : -200), at.X, at.Y));
            dc.DrawRoundedRectangle(Paint(Party[i % Party.Length], 1 - Seg(s, 1.1, 2.0)), null, new Rect(at.X - 3, at.Y - 1.8, 6, 3.6), 1, 1);
            dc.Pop();
        }
        Tick(dc, new Point(c.X, c.Y - 4), 25, t - 0.1);
    }

    private static readonly uint[] Party = [0xFF3B82F6, 0xFFA855F7, 0xFFF59E0B, 0xFF10B981, 0xFFF43F5E, 0xFF22D3EE];
    private static readonly Geometry Arrow = Fixed(Geometry.Parse("M0,0 L0,15 L3.7,11.6 L6.3,17.2 L8.9,16 L6.4,10.6 L11.4,10.4 Z"));

    // ---------------- 零件 ----------------

    private bool _dark;

    /// <summary>
    /// 背景：几团慢慢飘的颜色，到下边化开，和卡片连成一片。反正是糊的，画一张小图再放大，比按屏幕大小画快。
    /// </summary>
    private void Backdrop(double t)
    {
        _lastBack = Now;
        bool dark = TryFindResource("Fg") is SolidColorBrush { Color.R: > 128 };
        if (dark != _dark)
        {
            (_dark, _busy) = (dark, true); // 换了深色或浅色，前景也要换
            _pictures.Clear();
        }
        const int w = 216, h = 86;
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.PushOpacityMask(Fade);
            dc.DrawRectangle(Paint(0xFF4F8DF7, _dark ? 0.16 : 0.13), null, new Rect(0, 0, w, h));
            dc.DrawEllipse(Orb(0xFF3B82F6), null, new(w * (0.16 + 0.05 * Math.Sin(t * 0.5)), h * (0.20 + 0.10 * Math.Cos(t * 0.4))), w * 0.38, h * 0.85);
            dc.DrawEllipse(Orb(0xFFA855F7), null, new(w * (0.86 + 0.05 * Math.Cos(t * 0.45)), h * (0.30 + 0.12 * Math.Sin(t * 0.55))), w * 0.36, h * 0.85);
            dc.DrawEllipse(Orb(0xFF22D3EE), null, new(w * (0.52 + 0.08 * Math.Sin(t * 0.35 + 1)), h * (0.95 + 0.08 * Math.Cos(t * 0.5))), w * 0.30, h * 0.6);
            dc.Pop();
        }
        if (_haze is null)
        {
            _haze = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            RenderOptions.SetBitmapScalingMode(_back, BitmapScalingMode.Linear);
        }
        _haze.Clear();
        _haze.Render(v);
        using var back = _back.RenderOpen();
        back.DrawImage(_haze, new Rect(RenderSize));
    }

    private RenderTargetBitmap? _haze;

    private static readonly Brush Fade = Fixed(new LinearGradientBrush(
        new GradientStopCollection { new(Colors.White, 0), new(Colors.White, 0.62), new(Colors.Transparent, 1) }, new Point(0, 0), new Point(0, 1)));

    private static readonly Dictionary<uint, Brush> Orbs = [];

    private Brush Orb(uint color)
    {
        if (Orbs.TryGetValue(color, out var b)) return b;
        var c = Rgb(color);
        return Orbs[color] = Fixed(new RadialGradientBrush(Color.FromArgb(0x60, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)));
    }

    /// <summary>
    /// 停稳的东西存成一张图，以后直接贴：阴影和圆角一层层叠起来，每一帧都从头画很费时间。
    /// 大小还在变的时候照常画；同样大小连着要了三次才存。
    /// </summary>
    /// <param name="what">画的是什么；同一个 what 同样大小，画出来必须一模一样。</param>
    /// <param name="pad">四周留多少给阴影。</param>
    private void Stamp(DrawingContext dc, int what, Rect r, double pad, Action<DrawingContext, Rect> draw)
    {
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var key = (what, (int)Math.Round(r.Width * k), (int)Math.Round(r.Height * k));
        if (_pictures.Count > 400) _pictures.Clear(); // 动的时候每一帧的大小都不同，别攒太多
        var (asked, image) = _pictures.GetValueOrDefault(key);
        if (image is null)
        {
            if (asked < 2)
            {
                _pictures[key] = (asked + 1, null);
                draw(dc, r);
                return;
            }
            var v = new DrawingVisual();
            using (var c = v.RenderOpen()) draw(c, new Rect(pad, pad, r.Width, r.Height));
            var made = new RenderTargetBitmap((int)Math.Ceiling((r.Width + 2 * pad) * k), (int)Math.Ceiling((r.Height + 2 * pad) * k), 96 * k, 96 * k, PixelFormats.Pbgra32);
            made.Render(v);
            made.Freeze();
            _pictures[key] = (asked, image = made);
        }
        // 对齐到整个像素，不然贴上去会糊
        dc.DrawImage(image, new Rect(Math.Round((r.X - pad) * k) / k, Math.Round((r.Y - pad) * k) / k, image.PixelWidth / k, image.PixelHeight / k));
    }

    private readonly Dictionary<(int What, int Width, int Height), (int Asked, BitmapSource? Image)> _pictures = [];

    /// <summary>一块屏幕：外框、壁纸、任务栏。</summary>
    /// <param name="turn">壁纸换成学习那一张换了多少（第一幕中间那块屏幕用）。</param>
    /// <param name="on">亮起来多少：正在用的那个桌面有一圈蓝边。</param>
    private void Screen(DrawingContext dc, Rect r, int palette, double turn, double alpha, double on)
    {
        void Whole(DrawingContext dc, Rect r)
        {
            Frame(dc, r, on);
            dc.PushClip(new RectangleGeometry(r, 6, 6));
            Wallpaper(dc, r, palette, 1);
            if (turn > 0) Wallpaper(dc, r, 1, turn);
            Taskbar(dc, r);
            dc.Pop();
        }
        if (alpha < 1) dc.PushOpacity(alpha);
        if (turn is 0 or 1 && on is 0 or 1) Stamp(dc, 100 + (turn == 1 ? 1 : palette) * 2 + (int)on, r, 20, Whole);
        else Whole(dc, r);
        if (alpha < 1) dc.Pop();
    }

    private void Frame(DrawingContext dc, Rect r, double on)
    {
        for (int i = 1; i <= 5; i++) // 影子：几层淡淡的叠起来
        {
            var s = r;
            s.Inflate(2 + i * 2.2, 1 + i * 2.2);
            s.Offset(0, 5);
            dc.DrawRoundedRectangle(Paint(0xFF101828, _dark ? 0.07 : 0.035), null, s, 8 + i * 2, 8 + i * 2);
        }
        if (on > 0)
        {
            var g = r;
            g.Inflate(3 + 3 * on, 3 + 3 * on);
            dc.DrawRoundedRectangle(Paint(Accent, on), null, g, 11, 11);
        }
        var f = r;
        f.Inflate(3, 3);
        dc.DrawRoundedRectangle(Paint(0xFF20222A), _dark ? new Pen(Paint(0x40FFFFFF), 0.8) : null, f, 8.5, 8.5);
    }

    private static readonly Brush[] Skies =
    [
        Sky(0xFF2F6FED, 0xFF7DB5FF), // 蓝：工作、原来的桌面
        Sky(0xFF6D4AE8, 0xFFD59BFA), // 紫：学习、新的桌面
        Sky(0xFF0E9384, 0xFF8BE3B9), // 绿：私事
    ];
    private static readonly uint[] Tints = [0xFF3B82F6, 0xFF9B5CF6, 0xFF14A38B];

    private static Brush Sky(uint from, uint to) => Fixed(new LinearGradientBrush(Rgb(from), Rgb(to), new Point(0, 0), new Point(1, 1)));

    private static void Wallpaper(DrawingContext dc, Rect r, int palette, double alpha)
    {
        if (alpha < 1) dc.PushOpacity(alpha);
        dc.DrawRectangle(Skies[palette], null, r);
        dc.DrawEllipse(Paint(0x24FFFFFF), null, new(r.X + r.Width * 0.18, r.Bottom + r.Height * 0.12), r.Width * 0.50, r.Height * 0.55);
        dc.DrawEllipse(Paint(0x2EFFFFFF), null, new(r.X + r.Width * 0.82, r.Bottom + r.Height * 0.18), r.Width * 0.56, r.Height * 0.72);
        if (alpha < 1) dc.Pop();
    }

    private static void Taskbar(DrawingContext dc, Rect r)
    {
        double h = r.Height * 0.085, s = h * 0.55;
        dc.DrawRectangle(Paint(0xB8FFFFFF), null, new Rect(r.X, r.Bottom - h, r.Width, h));
        for (int i = 0; i < 5; i++)
            dc.DrawRoundedRectangle(Paint(i == 0 ? 0xFF2F6FED : 0xFF8A93A6), null, new Rect(r.X + r.Width / 2 + (i - 2.5) * s * 1.7, r.Bottom - h / 2 - s / 2, s, s), s * 0.25, s * 0.25);
    }

    /// <summary>屏幕左下角的角标。</summary>
    private void Badge(DrawingContext dc, Rect r, string name, double alpha, int palette, double ripple = 0)
    {
        if (name.Length == 0) return;
        var text = Text(name, 9.5, 0xFF1D1D1F, 90);
        var box = new Rect(r.X + 7, r.Bottom - r.Height * 0.085 - 6 - 17, text.Width + 23, 17);
        if (ripple is > 0 and < 1)
        {
            var g = box;
            g.Inflate(9 * ripple, 9 * ripple);
            dc.DrawRoundedRectangle(Paint(0xFFFFFFFF, 0.75 * (1 - ripple)), null, g, g.Height / 2, g.Height / 2);
        }
        dc.PushOpacity(alpha);
        dc.DrawRoundedRectangle(Paint(0xF4FFFFFF), null, box, 8.5, 8.5);
        dc.DrawEllipse(Paint(Tints[palette]), null, new(box.X + 9, box.Y + 8.5), 2.7, 2.7);
        dc.DrawText(text, new(box.X + 15, box.Y + (17 - text.Height) / 2));
        dc.Pop();
    }

    /// <summary>屏幕下面写着的名字。</summary>
    private void Caption(DrawingContext dc, string name, Rect screen, double alpha, int palette)
    {
        if (alpha <= 0 || name.Length == 0) return;
        var text = Text(name, 12, _dark ? 0xFFF5F5F7 : 0xFF1D1D1F, screen.Width - 14);
        double x = screen.X + (screen.Width - text.Width - 11) / 2, y = screen.Bottom + 9;
        dc.PushOpacity(alpha);
        dc.DrawEllipse(Paint(Tints[palette]), null, new(x + 3, y + text.Height / 2), 3, 3);
        dc.DrawText(text, new(x + 11, y));
        dc.Pop();
    }

    private void Cap(DrawingContext dc, double x, double y, double width, string text, double press)
    {
        var r = new Rect(x - width / 2, y + 2.2 * press, width, 25);
        dc.DrawRoundedRectangle(Paint(0xFF101828, _dark ? 0.55 : 0.20), null, new Rect(r.X, y + 3, width, 25), 6, 6);
        dc.DrawRoundedRectangle(Paint(_dark ? 0xFF46464C : 0xFFFFFFFF), null, r, 6, 6);
        if (press > 0) dc.DrawRoundedRectangle(Paint(Accent, press), null, r, 6, 6);
        var t = Text(text, 12.5, press > 0.5 || _dark ? 0xFFFFFFFF : 0xFF1D1D1F, 80);
        dc.DrawText(t, new(r.X + (width - t.Width) / 2, r.Y + (25 - t.Height) / 2));
    }

    /// <summary>绿色的圆圈弹出来，勾一笔画上去。</summary>
    private static void Tick(DrawingContext dc, Point c, double radius, double t)
    {
        double pop = Back(Seg(t, 0, 0.45)), line = InOut(Seg(t, 0.25, 0.6));
        if (pop <= 0) return;
        double r = radius * pop;
        dc.DrawEllipse(Paint(0xFF101828, 0.10), null, new(c.X, c.Y + 2), r + 2.5, r + 2.5);
        dc.DrawEllipse(Paint(0xFF16A34A), new Pen(Brushes.White, radius * 0.11), c, r, r);
        if (line <= 0) return;
        var pen = new Pen(Brushes.White, radius * 0.19) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        Point a = new(c.X - r * 0.42, c.Y + r * 0.03), b = new(c.X - r * 0.11, c.Y + r * 0.34), d = new(c.X + r * 0.44, c.Y - r * 0.30);
        double one = Math.Min(1, line / 0.35), two = Math.Max(0, (line - 0.35) / 0.65);
        dc.DrawLine(pen, a, a + (b - a) * one);
        if (two > 0) dc.DrawLine(pen, b, b + (d - b) * two);
    }

    // ---------------- 小窗口 ----------------

    private enum Kind { Doc, Sheet, Chart, Code, Calendar, Mail, Photo, Chat, Music }

    private static readonly Brush PhotoSky = Fixed(new LinearGradientBrush(Rgb(0xFFFFB86B), Rgb(0xFFFF7E8A), 90)), MusicSky = Fixed(new LinearGradientBrush(Rgb(0xFF3B1D6E), Rgb(0xFF8B3FA8), 45));

    /// <param name="picked">被点中了多少：一圈蓝边。</param>
    private void Pane(DrawingContext dc, Rect r, Kind kind, double alpha, double picked = 0)
    {
        if (alpha <= 0 || r.Width < 2) return;
        if (alpha < 1) dc.PushOpacity(alpha);
        if (picked is 0 or 1) Stamp(dc, (int)kind * 2 + (int)picked, r, 6, (c, at) => PaneItself(c, at, kind, picked));
        else PaneItself(dc, r, kind, picked);
        if (alpha < 1) dc.Pop();
    }

    private static void PaneItself(DrawingContext dc, Rect r, Kind kind, double picked)
    {
        double u = r.Width / 100, round = Math.Min(4, 5 * u + 1.5);
        for (int i = 1; i <= 3; i++)
        {
            var s = r;
            s.Inflate(i * 0.9, i * 0.9);
            s.Offset(0, 1.2);
            dc.DrawRoundedRectangle(Paint(0xFF101828, 0.07), null, s, round + i, round + i);
        }
        if (picked > 0)
        {
            var g = r;
            g.Inflate(2.2, 2.2);
            dc.DrawRoundedRectangle(Paint(Accent, picked), null, g, round + 2, round + 2);
        }
        dc.PushClip(new RectangleGeometry(r, round, round));
        double bar = Math.Max(4.5, 11 * u);
        dc.DrawRectangle(Paint(kind == Kind.Code ? 0xFF1E2230 : 0xFFFFFFFF), null, r);
        var body = new Rect(r.X, r.Y + bar, r.Width, Math.Max(1, r.Height - bar));
        Inside(dc, body, kind, u);
        dc.DrawRectangle(Paint(kind == Kind.Code ? 0xFF2B3042 : 0xFFE9EDF4), null, new Rect(r.X, r.Y, r.Width, bar));
        dc.DrawRoundedRectangle(Paint(HeadOf(kind)), null, new Rect(r.X + 4 * u, r.Y + bar * 0.28, 22 * u, bar * 0.44), bar * 0.2, bar * 0.2);
        for (int i = 0; i < 3; i++) dc.DrawEllipse(Paint(0xFF9AA3B5), null, new(r.Right - (5 + i * 7) * u, r.Y + bar / 2), bar * 0.13, bar * 0.13);
        dc.Pop();
    }

    private static uint HeadOf(Kind k) => k switch
    {
        Kind.Doc => 0xFF3B82F6, Kind.Sheet => 0xFF16A34A, Kind.Chart => 0xFFF59E0B, Kind.Code => 0xFF22D3EE, Kind.Calendar => 0xFFF43F5E,
        Kind.Mail => 0xFF6366F1, Kind.Photo => 0xFFFB7185, Kind.Chat => 0xFF10B981, _ => 0xFFA855F7,
    };

    private static void Inside(DrawingContext dc, Rect b, Kind kind, double u)
    {
        void Bar(double x, double y, double w, double h, uint color) =>
            dc.DrawRoundedRectangle(Paint(color), null, new Rect(b.X + x * b.Width, b.Y + y * b.Height, w * b.Width, Math.Max(0.6, h * b.Height)), 1.2 * u, 1.2 * u);
        switch (kind)
        {
            case Kind.Doc:
                Bar(.10, .10, .46, .085, 0xFF334155);
                for (int i = 0; i < 6; i++) Bar(.10, .27 + i * .11, i is 2 or 5 ? .52 : .80, .045, 0xFFC3CAD6);
                break;
            case Kind.Sheet:
                Bar(0, 0, 1, .17, 0xFFD6F0DE);
                for (int i = 1; i < 6; i++) Bar(0, i * .17, 1, .012, 0xFFD5DAE3);
                for (int i = 1; i < 4; i++) Bar(i * .25, 0, .008, 1, 0xFFD5DAE3);
                Bar(.29, .39, .17, .08, 0xFF16A34A);
                Bar(.54, .56, .17, .08, 0xFFA3AEBF);
                break;
            case Kind.Chart:
                double[] tall = [.34, .55, .42, .74, .62];
                for (int i = 0; i < 5; i++) Bar(.12 + i * .16, .90 - tall[i], .10, tall[i], i == 3 ? 0xFFF59E0B : 0xFFFCD9A0);
                break;
            case Kind.Code:
                (double X, double W, uint C)[] lines = [(.08, .30, 0xFFC084FC), (.16, .44, 0xFF67E8F9), (.16, .26, 0xFFFCD34D), (.24, .50, 0xFF86EFAC), (.16, .36, 0xFF94A3B8), (.08, .14, 0xFFC084FC)];
                for (int i = 0; i < lines.Length; i++) Bar(lines[i].X, .10 + i * .14, lines[i].W, .06, lines[i].C);
                break;
            case Kind.Calendar:
                for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 5; x++) Bar(.09 + x * .17, .14 + y * .28, .12, .19, (x, y) == (2, 1) ? 0xFFF43F5E : 0xFFE4E8EF);
                break;
            case Kind.Mail:
                for (int i = 0; i < 4; i++)
                {
                    dc.DrawEllipse(Paint(i == 0 ? 0xFF6366F1 : 0xFFC9CFF7), null, new(b.X + .11 * b.Width, b.Y + (.16 + i * .22) * b.Height), 4 * u, 4 * u);
                    Bar(.21, .12 + i * .22, i % 2 == 0 ? .64 : .50, .07, i == 0 ? 0xFF475569 : 0xFFC3CAD6);
                }
                break;
            case Kind.Photo:
                dc.DrawRectangle(PhotoSky, null, b);
                dc.DrawEllipse(Paint(0xFFFFF3D6), null, new(b.X + .70 * b.Width, b.Y + .32 * b.Height), 7 * u, 7 * u);
                Hill(dc, b, .05, .42, .62, 0xFF9B4F78);
                Hill(dc, b, .38, .74, .48, 0xFF6B3563);
                break;
            case Kind.Chat:
                Bar(.08, .09, .52, .13, 0xFFE4E8EF);
                Bar(.36, .28, .56, .13, 0xFF10B981);
                Bar(.08, .47, .40, .13, 0xFFE4E8EF);
                Bar(.48, .66, .44, .13, 0xFF10B981);
                break;
            default:
                dc.DrawRectangle(MusicSky, null, b);
                dc.DrawEllipse(Paint(0x40FFFFFF), null, new(b.X + .20 * b.Width, b.Y + .5 * b.Height), Math.Min(11 * u, .34 * b.Height), Math.Min(11 * u, .34 * b.Height));
                Bar(.40, .34, .42, .10, 0xFFFFFFFF);
                Bar(.40, .62, .50, .07, 0x60FFFFFF);
                Bar(.40, .62, .24, .07, 0xFFF0ABFC);
                break;
        }
    }

    private static void Hill(DrawingContext dc, Rect b, double left, double peak, double height, uint color)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new(b.X + (left - .25) * b.Width, b.Bottom), true, true);
            c.LineTo(new(b.X + peak * b.Width, b.Bottom - height * b.Height), true, true);
            c.LineTo(new(b.X + (peak + .55) * b.Width, b.Bottom), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(Paint(color), null, g);
    }

    // ---------------- 小工具 ----------------

    private const uint Accent = 0xFF0A6CDB;

    private static double Seg(double t, double from, double to) => Math.Clamp((t - from) / (to - from), 0, 1);
    private static double Out(double p) => 1 - Math.Pow(1 - Math.Clamp(p, 0, 1), 3);
    private static double InOut(double p) => p < 0.5 ? 4 * p * p * p : 1 - Math.Pow(-2 * p + 2, 3) / 2;
    /// <summary>到位时稍微冲过一点再回来。</summary>
    private static double Back(double p) => p <= 0 ? 0 : p >= 1 ? 1 : 1 + 2.4 * Math.Pow(p - 1, 3) + 1.4 * Math.Pow(p - 1, 2);

    private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    private static Rect In(Rect screen, Rect part) => new(screen.X + part.X * screen.Width, screen.Y + part.Y * screen.Height, part.Width * screen.Width, part.Height * screen.Height);
    private static Rect Mix(Rect a, Rect b, double p) => new(a.X + (b.X - a.X) * p, a.Y + (b.Y - a.Y) * p, a.Width + (b.Width - a.Width) * p, a.Height + (b.Height - a.Height) * p);

    private static Rect Shrink(Rect r, double k)
    {
        var c = Center(r);
        return new Rect(c.X - r.Width * k / 2, c.Y - r.Height * k / 2, r.Width * k, r.Height * k);
    }

    private static readonly Dictionary<uint, SolidColorBrush> Colours = [];

    private static SolidColorBrush Paint(uint argb, double alpha = 1)
    {
        if (alpha < 1) argb = argb & 0xFFFFFF | (uint)Math.Round((argb >> 24) * Math.Clamp(alpha, 0, 1)) << 24;
        if (!Colours.TryGetValue(argb, out var b)) Colours[argb] = b = Fixed(new SolidColorBrush(Rgb(argb)));
        return b;
    }

    private static Color Rgb(uint c) => Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);

    private static T Fixed<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private FormattedText Text(string s, double size, uint color, double width)
    {
        var key = (s, size, color, width);
        if (_texts.TryGetValue(key, out var t)) return t;
        if (_texts.Count > 60) _texts.Clear(); // 名字是一个字一个字打出来的，别攒太多
        return _texts[key] = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, Paint(color), VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
    }
}
