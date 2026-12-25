using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace TaskRoom.App;

/// <summary>
/// 三个窗口（切换框、提示、角标）共用的样子：毛玻璃底板、系统圆角、跟着 Windows 的浅色/深色主题。
/// 毛玻璃用 SetWindowCompositionAttribute（没有公开文档）。它不能用、或用户关了透明效果时，换成不透明的底色。
/// </summary>
internal sealed class Look
{
    private readonly Window _window;
    private readonly bool _clickThrough;
    private readonly bool _solid;
    private (bool Dark, bool Glass)? _applied;
    private bool _glassFailed;
    private IntPtr _handle;

    /// <param name="clickThrough">鼠标能穿过去、不抢焦点、不出现在 Alt+Tab 里。这样的工具窗口不属于任何虚拟桌面，切到哪个桌面都看得到。</param>
    /// <param name="solid">不用毛玻璃，用不透明的底色和普通的标题栏。字多、要停下来看的窗口（设置）用。</param>
    public Look(Window window, bool clickThrough, bool solid = false)
    {
        _solid = solid;
        _window = window;
        _clickThrough = clickThrough;
        window.SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(window).Handle;
            if (_solid)
            {
                _applied = null;
                Refresh();
                return;
            }
            HwndSource.FromHwnd(_handle)!.CompositionTarget.BackgroundColor = Colors.Transparent;
            if (_clickThrough) LetClicksThrough(_handle);
            int round = 2;
            DwmSetWindowAttribute(_handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            _applied = null;
            Refresh();
        };
        Refresh();
    }

    /// <summary>界面测试用：不看系统主题，固定用深色或浅色。</summary>
    internal static bool? ForceDark { get; set; }

    /// <summary>毛玻璃现在有没有用上（没用上时是不透明的底色）。</summary>
    public bool Glass => _applied is { Glass: true };

    /// <summary>主题或透明效果变了就换颜色；没变时几乎不花时间。每次显示前调用。</summary>
    public void Refresh()
    {
        bool dark = ForceDark ?? Personalize("AppsUseLightTheme", 1) == 0;
        bool glass = !_solid && !_glassFailed && Personalize("EnableTransparency", 1) != 0 && !SystemParameters.HighContrast;
        if (_applied == (dark, glass)) return;

        if (_handle != IntPtr.Zero)
        {
            int d = dark ? 1 : 0;
            DwmSetWindowAttribute(_handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref d, sizeof(int));
            if (!_solid && !SetGlass(_handle, glass, dark) && glass)
            {
                _glassFailed = true;
                glass = false;
            }
        }
        foreach (var (key, light, darkColor) in Palette) _window.Resources[key] = Brush(dark ? darkColor : light);
        _window.Background = glass ? Brushes.Transparent : Brush(dark ? "#FF2A2A2D" : "#FFF5F6F8");
        _applied = (dark, glass);
    }

    /// <summary>
    /// 显示窗口，等内容画好了再露出来：否则毛玻璃底板先出现，文字晚一拍，
    /// 再次打开时还会闪一下上次的内容。
    /// </summary>
    public void Reveal(Action show, Action? revealed = null)
    {
        Refresh();
        var h = new WindowInteropHelper(_window).EnsureHandle();
        Cloak(h, true);
        try
        {
            show();
        }
        catch
        {
            Cloak(h, false);
            throw;
        }

        int frames = 0;
        var fallback = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(250) };
        void Done()
        {
            CompositionTarget.Rendering -= OnFrame;
            fallback.Stop();
            Cloak(h, false);
            revealed?.Invoke();
        }
        // 第三次回调时，前两帧已经交给显卡了。
        void OnFrame(object? s, EventArgs e)
        {
            if (++frames >= 3) Done();
        }
        CompositionTarget.Rendering += OnFrame;
        fallback.Tick += (_, _) => Done(); // 万一系统不出帧，也不能一直藏着
        fallback.Start();
    }

    /// <summary>在屏幕中间打开一个普通窗口（例如设置）。</summary>
    public void OpenCentered()
    {
        if (Win32WindowHost.TestQuiet)
        {
            _window.WindowStartupLocation = WindowStartupLocation.Manual;
            _window.Left = _window.Top = -20000; // 后台测试时放在屏幕外，不抢焦点
            _window.ShowActivated = false;
            _window.ShowInTaskbar = false;
            _window.Show();
            return;
        }
        _window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Reveal(_window.Show, () => _window.Activate());
    }

    // 浅色 / 深色。底板是半透明的，背后可能很暗或很亮，所以次要文字也要够深（够亮）。
    private static readonly (string Key, string Light, string Dark)[] Palette =
    [
        ("Fg", "#FF1D1D1F", "#FFF5F5F7"),
        ("Dim", "#FF333338", "#FFDCDCE0"),
        ("Line", "#22000000", "#30FFFFFF"),
        ("Chip", "#18000000", "#30FFFFFF"),
        ("Hover", "#12000000", "#1FFFFFFF"),
        ("Track", "#38000000", "#50FFFFFF"),
        ("Accent", "#FF0A6CDB", "#FF0A6CDB"),
        ("OnAccent", "#FFFFFFFF", "#FFFFFFFF"),
        ("OnAccentChip", "#40FFFFFF", "#40FFFFFF"),
        ("Panel", "#B3FFFFFF", "#80000000"),
        ("Good", "#FF14662E", "#FF8FE0A6"),
        ("Bad", "#FFA3201A", "#FFFFB3AD"),
        ("WarnIcon", "#FFB25E00", "#FFB25E00"),
        ("BadIcon", "#FFC4302B", "#FFC4302B"),
    ];

    private static SolidColorBrush Brush(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze();
        return b;
    }

    private static int Personalize(string name, int fallback) =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, fallback) is int v ? v : fallback;

    // ---------------- Windows 接口 ----------------

    private static bool SetGlass(IntPtr h, bool on, bool dark)
    {
        // 颜色是 AABBGGRR：AA 越小越透。
        var accent = new ACCENT_POLICY { State = on ? ACCENT_ENABLE_ACRYLICBLURBEHIND : 0, Color = dark ? 0xB0262224u : 0x90FBF9F8u };
        int size = Marshal.SizeOf<ACCENT_POLICY>();
        IntPtr p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, p, false);
            var data = new WINDOWCOMPOSITIONATTRIBDATA { Attribute = WCA_ACCENT_POLICY, Data = p, Size = size };
            return SetWindowCompositionAttribute(h, ref data) != 0;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            Marshal.FreeHGlobal(p);
        }
    }

    private static void Cloak(IntPtr h, bool on)
    {
        int v = on ? 1 : 0;
        DwmSetWindowAttribute(h, DWMWA_CLOAK, ref v, sizeof(int));
    }

    /// <summary>
    /// 鼠标穿透要 LAYERED + TRANSPARENT 两个样式。WPF 会从不是 AllowsTransparency 的窗口上去掉 LAYERED，
    /// 所以在它处理完之后再补回来（必须排在 WPF 外面，用 HwndSource.AddHook 不行）。
    /// </summary>
    private static void LetClicksThrough(IntPtr h)
    {
        SetWindowSubclass(h, KeepStyles, 1, IntPtr.Zero);
        SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64() | ClickThroughStyles));
        SetLayeredWindowAttributes(h, 0, 255, LWA_ALPHA);
    }

    private static readonly SUBCLASSPROC KeepStyles = (h, msg, w, l, _, _) =>
    {
        IntPtr r = DefSubclassProc(h, msg, w, l);
        if (msg == WM_STYLECHANGING && w.ToInt64() == GWL_EXSTYLE)
            Marshal.WriteInt32(l, 4, Marshal.ReadInt32(l, 4) | ClickThroughStyles); // STYLESTRUCT.styleNew
        return r;
    };

    private const int WM_STYLECHANGING = 0x007C, GWL_EXSTYLE = -20;
    private const int ClickThroughStyles = 0x20 /* TRANSPARENT */ | 0x80 /* TOOLWINDOW */ | 0x80000 /* LAYERED */ | 0x08000000 /* NOACTIVATE */;
    private const uint LWA_ALPHA = 2;
    private const int DWMWA_CLOAK = 13, DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int WCA_ACCENT_POLICY = 19, ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

#pragma warning disable CS0169 // 占位的字段，结构的大小和顺序要和 Windows 的一致
    private struct ACCENT_POLICY
    {
        public int State;
        private readonly int _flags;
        public uint Color;
        private readonly int _animationId;
    }
#pragma warning restore CS0169

    private struct WINDOWCOMPOSITIONATTRIBDATA
    {
        public int Attribute;
        public IntPtr Data;
        public int Size;
    }

    private delegate IntPtr SUBCLASSPROC(IntPtr h, int msg, IntPtr w, IntPtr l, IntPtr id, IntPtr data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr h, ref WINDOWCOMPOSITIONATTRIBDATA data);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr h, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr h, int index, IntPtr value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);

    [DllImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr h, SUBCLASSPROC proc, IntPtr id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr h, int msg, IntPtr w, IntPtr l);
}
