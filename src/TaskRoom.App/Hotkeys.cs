using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Interop;

namespace TaskRoom.App;

/// <summary>一个快捷键组合，例如 Ctrl+Alt+Q。</summary>
internal readonly record struct Hotkey(uint Modifiers, uint VirtualKey, string Text)
{
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8;

    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false; // 至少要有一个修饰键，单键太容易误触

        uint mods = 0;
        foreach (var p in parts[..^1])
        {
            switch (p.ToLowerInvariant())
            {
                case "ctrl" or "control": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "win" or "windows": mods |= MOD_WIN; break;
                default: return false;
            }
        }
        if (mods == MOD_SHIFT) return false; // 只有 Shift 会影响正常打字

        string key = parts[^1];
        uint vk;
        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0])) vk = char.ToUpperInvariant(key[0]);
        else if (key == "`") vk = 0xC0;
        else if (key == "[") vk = 0xDB;
        else if (key == "]") vk = 0xDD;
        else if (key == "\\") vk = 0xDC;
        else if (key == ",") vk = 0xBC;
        else if (key == ".") vk = 0xBE;
        else if (key.Length >= 2 && (key[0] is 'F' or 'f') && int.TryParse(key[1..], out int f) && f is >= 1 and <= 24) vk = (uint)(0x70 + f - 1);
        else
        {
            vk = key.ToLowerInvariant() switch
            {
                "space" => 0x20,
                "enter" or "return" => 0x0D,
                "backspace" => 0x08,
                "tab" => 0x09,
                "insert" or "ins" => 0x2D,
                "delete" or "del" => 0x2E,
                "home" => 0x24,
                "end" => 0x23,
                "pageup" => 0x21,
                "pagedown" => 0x22,
                "left" => 0x25,
                "up" => 0x26,
                "right" => 0x27,
                "down" => 0x28,
                _ => 0,
            };
            if (vk == 0) return false;
        }
        hotkey = new Hotkey(mods, vk, Normalize(mods, key));
        return true;
    }

    /// <summary>设置界面里按下的键对应的组合；这个键不支持时返回 null。名字和 <see cref="TryParse"/> 认得的一致。</summary>
    public static Hotkey? FromInput(uint mods, uint vk)
    {
        string? key = vk switch
        {
            >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)vk).ToString(),
            >= 0x70 and <= 0x87 => $"F{vk - 0x70 + 1}",
            0xDB => "[", 0xDD => "]", 0xDC => "\\", 0xBC => ",", 0xBE => ".",
            0x20 => "Space", 0x0D => "Enter", 0x08 => "Backspace", 0x09 => "Tab", 0x2D => "Insert", 0x2E => "Delete",
            0x24 => "Home", 0x23 => "End", 0x21 => "PageUp", 0x22 => "PageDown",
            0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
            _ => null,
        };
        return key is null ? null : new Hotkey(mods, vk, Normalize(mods, key));
    }

    public bool SameAs(Hotkey other) => Modifiers == other.Modifiers && VirtualKey == other.VirtualKey;

    /// <summary>不适合当全局快捷键的原因；没有问题时为 null。</summary>
    public string? Problem
    {
        get
        {
            int count = System.Numerics.BitOperations.PopCount(Modifiers);
            bool function = VirtualKey is >= 0x70 and <= 0x87, altF4 = Modifiers == MOD_ALT && VirtualKey == 0x73;
            // Ctrl+C 这种只有一个修饰键的，登记成全局快捷键后，别的程序里就都不能用了。
            if (count >= 2 || function && count == 1 && !altF4) return null;
            return T("要同时按住 Ctrl、Alt、Shift 里的至少两个，不然会抢掉别的程序的快捷键。");
        }
    }

    /// <summary>能用，但很多程序自己也用这类组合，按下去它们就收不到了。</summary>
    public bool OftenUsedByOthers => (Modifiers & (MOD_CONTROL | MOD_ALT)) != (MOD_CONTROL | MOD_ALT) && (Modifiers & MOD_WIN) == 0;

    private static string Normalize(uint mods, string key)
    {
        var s = new List<string>();
        if ((mods & MOD_CONTROL) != 0) s.Add("Ctrl");
        if ((mods & MOD_ALT) != 0) s.Add("Alt");
        if ((mods & MOD_SHIFT) != 0) s.Add("Shift");
        if ((mods & MOD_WIN) != 0) s.Add("Win");
        s.Add(key.Length == 1 ? key.ToUpperInvariant() : char.ToUpperInvariant(key[0]) + key[1..].ToLowerInvariant());
        return string.Join("+", s);
    }

    /// <summary>给用户看的写法：最后一个键用他键盘上印的字。<see cref="Text"/> 用来存设置和记日志。</summary>
    public string Label => KeyboardKeys.LabelOf(VirtualKey) is { } key ? Text[..(Text.LastIndexOf('+') + 1)] + key : Text;

    public static string LabelOf(string text) => TryParse(text, out var k) ? k.Label : text;

    public override string ToString() => Text;
}

/// <summary>
/// settings.json。第一次运行时写入默认值，用户可以直接改这个文件，然后在设置界面点「重新加载」。
/// </summary>
internal sealed class Settings
{
    /// <summary>
    /// 默认快捷键的选择：
    /// - 避开已知会冲突的：Win+`（Windows Terminal），Ctrl+Alt+Space，以及一些聊天软件的截图键 Ctrl+Alt+A、Alt+A、Ctrl+Shift+A。
    /// - 避开中文输入法的 Ctrl+Space、Shift+Space，以及 Alt+Shift（切换输入语言）。
    /// - 避开 ` 键：装了泰文键盘时它常被设成切换输入语言。
    /// - 避开 Word 的 Ctrl+Alt+M（批注）、Ctrl+Alt+N（草稿视图）、Ctrl+Alt+P。
    /// - 急救键用 Q：左手单手就能按到。
    /// </summary>
    public string SwitcherHotkey { get; set; } = DefaultSwitcher[0];
    public string RescueHotkey { get; set; } = DefaultRescue[0];

    /// <summary>
    /// 不打开切换框，直接切到上一个/下一个项目（像 Windows 多桌面的 Win+Ctrl+←/→）。
    /// Ctrl+Alt+PageUp/PageDown、Win+Alt+←/→ 可能已被别的程序占用。
    /// Ctrl+Alt+←/→ 会抢掉 VS Code「把编辑器移到左/右边的组」，只作备用。
    /// [ ] 两个键左右挨着，像左右箭头；在中文输入法下也不受影响（全局快捷键先于输入法收到）。
    /// </summary>
    public string PreviousProjectHotkey { get; set; } = DefaultPrevious[0];

    /// <summary>界面语言：en、zh、ja、ko、th。空 = 跟着 Windows，不是这几种时用英语。</summary>
    public string Language { get; set; } = "";

    /// <summary>新用户的上手引导还没走完。</summary>
    public bool GuidePending { get; set; }

    public string NextProjectHotkey { get; set; } = DefaultNext[0];

    /// <summary>配置的键被占用时，依次尝试的备用键。</summary>
    public static readonly string[] DefaultSwitcher = ["Ctrl+Alt+Enter", "Ctrl+Alt+Q", "Ctrl+Alt+Shift+Space"];
    public static readonly string[] DefaultRescue = ["Ctrl+Alt+Shift+Q", "Ctrl+Alt+Shift+Enter"];
    /// <summary>把当前窗口带到上一个/下一个项目（窗口挪过去，人也跟过去）。= 上一个/下一个的键再加 Shift。</summary>
    public string CarryPreviousHotkey { get; set; } = DefaultCarryPrevious[0];
    public string CarryNextHotkey { get; set; } = DefaultCarryNext[0];

    /// <summary>
    /// 回到上一次用的项目，连按就在两个项目之间来回。\ 就在 [ ] 右边，三个键挨着。
    /// 在 settings.json 里反斜杠要写两个：Ctrl+Alt+\\。
    /// </summary>
    public string BackHotkey { get; set; } = DefaultBack[0];

    /// <summary>
    /// 把当前窗口挪到上一次用的项目，人留在原地。= 「来回切」的键再加 Shift：同一个去处，不加 Shift 是人过去，加了是窗口过去。
    /// </summary>
    public string SendHotkey { get; set; } = DefaultSend[0];

    /// <summary>撤销上一次挪窗口。Z 和各种程序里的撤销一样。</summary>
    public string UndoMoveHotkey { get; set; } = DefaultUndo[0];

    /// <summary>不想让别人看到的程序：窗口都收起来、静音，再按一次放回来。</summary>
    public string PrivateHotkey { get; set; } = DefaultPrivate[0];

    /// <summary>共享屏幕前清场：只留当前窗口。= 上面的键再加 Shift：同样是收起来，不加收几个，加了收其他全部。</summary>
    public string ShareHotkey { get; set; } = DefaultShare[0];

    /// <summary>给当前窗口的程序贴便签。</summary>
    public string NoteHotkey { get; set; } = DefaultNote[0];

    /// <summary>不想让别人看到的程序，按文件名，例如 Spotify.exe。</summary>
    public List<string> PrivateApps { get; set; } = [];

    /// <summary>显示器拔插、分辨率变过又变回来以后，把窗口放回原来的位置。</summary>
    public bool RestorePlaces { get; set; } = true;

    /// <summary>这组修饰键加数字 1–9，直接切到第几个项目。写成空字符串 = 不用数字键。不够用时整组换成 <see cref="DefaultNumbers"/> 里的。</summary>
    public string NumberHotkeys { get; set; } = DefaultNumbers[0];

    /// <summary>这些程序在前台时，把数字键让给它们。Word 和 WPS 用 Ctrl+Alt+1/2/3 设置标题 1/2/3。</summary>
    public List<string> NumberHotkeysYieldTo { get; set; } = ["WINWORD.EXE", "wps.exe"];

    /// <summary>角标的位置：bottom-left、bottom-right、bottom-center、top-left、top-right、top-center；off = 不用角标。</summary>
    public string Badge { get; set; } = DefaultBadge;

    /// <summary>
    /// 长按 Ctrl+Shift 多少秒，叫出或收起角标。0（默认）= 不用长按，角标启动后一直显示：一眼就知道自己在哪个桌面，不用先学一个手势。
    /// </summary>
    public double BadgeHoldSeconds { get; set; }
    public const string DefaultBadge = "bottom-left";

    /// <summary>角标出现时，同时显示列着常用快捷键的便签。默认不开：角标一直显示着，便签也一直占着屏幕太碍事。</summary>
    public bool KeysCard { get; set; }

    /// <summary>快捷键便签离屏幕右边、下边多远。拖动便签就会改。</summary>
    public double KeysCardRight { get; set; } = 10;
    public double KeysCardBottom { get; set; } = 10;

    /// <summary>在日志里记下哪个程序跳到了最前面（只记程序名，不记窗口标题），用来查窗口为什么突然变了。</summary>
    public bool LogForeground { get; set; } = true;

    // 欧洲键盘用 Ctrl+Alt（AltGr）加数字打字。按 Windows 的键盘表核对过：多一个 Shift，德、法、西、意、葡、北欧等都不打字；
    // 美式国际键盘上 1 和 4 仍然打字，所以还有第三组。
    public static readonly string[] DefaultNumbers = ["Ctrl+Alt", "Ctrl+Alt+Shift", "Ctrl+Alt+Win"];
    public static readonly string[] DefaultBack = ["Ctrl+Alt+\\", "Ctrl+Alt+Backspace"];
    // Ctrl+Alt+Z 有的聊天软件用来呼出窗口，所以多加一个 Shift。
    public static readonly string[] DefaultUndo = ["Ctrl+Alt+Shift+Z", "Ctrl+Alt+Shift+U"];
    public static readonly string[] DefaultSend = ["Ctrl+Alt+Shift+\\", "Ctrl+Alt+Shift+Backspace"];
    // 避开 Ctrl+Alt+S（JetBrains 的设置、Word 拆分窗口）和 Ctrl+Alt+H（Word、OneNote 荧光笔）；
    // 便签避开 Ctrl+Alt+M（Word 批注）和 Ctrl+Alt+Shift+N（JetBrains 找符号），M = memo。
    public static readonly string[] DefaultPrivate = ["Ctrl+Alt+X", "Ctrl+Alt+F9"];
    public static readonly string[] DefaultShare = ["Ctrl+Alt+Shift+X", "Ctrl+Alt+Shift+F9"];
    public static readonly string[] DefaultNote = ["Ctrl+Alt+Shift+M", "Ctrl+Alt+F10"];
    public static readonly string[] DefaultCarryPrevious = ["Ctrl+Alt+Shift+[", "Ctrl+Alt+Shift+Left"];
    public static readonly string[] DefaultCarryNext = ["Ctrl+Alt+Shift+]", "Ctrl+Alt+Shift+Right"];
    public static readonly string[] DefaultPrevious = ["Ctrl+Alt+[", "Ctrl+Alt+Left"];
    public static readonly string[] DefaultNext = ["Ctrl+Alt+]", "Ctrl+Alt+Right"];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 写成 Ctrl+Alt+Q，而不是 Ctrl\u002BAlt
    };

    public static string PathIn(string dataDir) => Path.Combine(dataDir, "settings.json");

    /// <summary>写回 settings.json（补齐新版本多出来的设置）。返回是否成功。</summary>
    public bool Save(string dataDir)
    {
        try
        {
            TaskRoom.Core.DurableFile.WriteText(PathIn(dataDir), JsonSerializer.Serialize(this, JsonOptions));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static Settings Load(string dataDir, out string? problem)
    {
        problem = null;
        string path = PathIn(dataDir);
        if (!File.Exists(path))
        {
            var s = new Settings();
            s.Save(dataDir);
            return s;
        }
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), JsonOptions) ?? new Settings();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            problem = F($"settings.json 格式不对，先用默认设置。（{e.Message}）");
            return new Settings();
        }
    }
}

/// <summary>全局快捷键。用一个只收消息的隐藏窗口接收 WM_HOTKEY。</summary>
internal sealed class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    private readonly HwndSource _source;
    private readonly Dictionary<int, (Hotkey Key, Action Action)> _actions = new();
    private int _nextId = 1;

    /// <summary>按下了某个已注册的快捷键，在执行它的动作之前调用。用来记日志。</summary>
    public Action<Hotkey>? Pressed { get; set; }

    public HotkeyManager()
    {
        // 样式必须清零：默认带 WS_VISIBLE，窗口虽然看不见，创建时却会被激活，TaskRoom 一启动就抢走键盘焦点。
        var p = new HwndSourceParameters("TaskRoom.Hotkeys")
        {
            ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */, Width = 0, Height = 0,
            WindowStyle = 0, ExtendedWindowStyle = 0x08000000 /* NOACTIVATE */,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    /// <summary>
    /// 按顺序尝试注册，返回成功的那个；全部被占用时返回 null。
    /// <paramref name="skipped"/> 列出被占用（或写错）的组合，用来提示用户。
    /// </summary>
    public Hotkey? RegisterFirstAvailable(IEnumerable<string> candidates, Action action, out List<string> skipped)
    {
        skipped = new List<string>();
        foreach (var text in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Hotkey.TryParse(text, out var hk))
            {
                skipped.Add(F($"{text}（写法不对）"));
                continue;
            }
            if (TryRegister(hk, action)) return hk;
            skipped.Add(hk.Text);
        }
        return null;
    }

    public bool TryRegister(Hotkey hk, Action action)
    {
        if (KeyboardKeys.Types(hk.Modifiers, hk.VirtualKey)) return false; // 占了它，用户就打不出那个字了
        int id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, hk.Modifiers | MOD_NOREPEAT, hk.VirtualKey)) return false;
        _actions[id] = (hk, action);
        return true;
    }

    /// <summary>现在能不能登记这个组合（没有被别的程序占用）。</summary>
    public bool CanRegister(Hotkey hk)
    {
        int id = _nextId++;
        if (!RegisterHotKey(_source.Handle, id, hk.Modifiers | MOD_NOREPEAT, hk.VirtualKey)) return false;
        UnregisterHotKey(_source.Handle, id);
        return true;
    }

    public void Unregister(Hotkey hk)
    {
        foreach (int id in _actions.Where(kv => kv.Value.Key == hk).Select(kv => kv.Key).ToList())
        {
            UnregisterHotKey(_source.Handle, id);
            _actions.Remove(id);
        }
    }

    public void UnregisterAll()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            Pressed?.Invoke(action.Key);
            action.Action();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
