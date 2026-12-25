using System.Runtime.InteropServices;

namespace TaskRoom.App;

/// <summary>用户的键盘：某个键上印的是什么，哪些组合在这个键盘上是用来打字的。</summary>
internal static class KeyboardKeys
{
    /// <summary>
    /// 符号键在用户键盘上的字。快捷键认的是位置，同一个位置各国键盘印的字不一样：\ 在日语键盘上是 ¥，在韩语键盘上是 ₩，在德语键盘上是 ^。
    /// 字母、数字和功能键返回 null（用原来的名字）。
    /// </summary>
    public static string? LabelOf(uint vk)
    {
        if (vk is not (0xC0 or 0xDB or 0xDD or 0xDC or 0xBC or 0xBE)) return null;
        IntPtr layout = GetKeyboardLayout(0);
        int language = (int)(layout.ToInt64() & 0x3FF);
        if (vk == 0xDC)
        {
            if (language == 0x11) return GetKeyboardType(0) == 7 ? "¥" : null; // 日语：7 = 日语键盘，其他 = 美式键盘装了日语
            if (language == 0x12) return "₩";
        }
        if (language is 0x04 or 0x09 or 0x11 or 0x12 or 0x1E) return null; // 中、英、日、韩、泰：和美式键盘一样（泰语键盘上两种字都印）
        uint c = MapVirtualKeyExW(vk, 2 /* VK → 字符 */, layout) & 0xFFFF;
        return c > ' ' && !char.IsControl((char)c) ? char.ToUpperInvariant((char)c).ToString() : null;
    }

    /// <summary>
    /// 这个组合在用户的某个键盘布局里会打出字符。欧洲很多键盘用 AltGr（等于 Ctrl+Alt）打 @ # { [ \ 这些字，
    /// 占来当快捷键，用户就打不出这些字了。
    /// </summary>
    public static bool Types(uint modifiers, uint vk)
    {
        const uint both = Hotkey.MOD_CONTROL | Hotkey.MOD_ALT;
        if ((modifiers & both) != both || (modifiers & Hotkey.MOD_WIN) != 0) return false;
        var layouts = new IntPtr[32];
        int count = GetKeyboardLayoutList(layouts.Length, layouts);
        for (int i = 0; i < count; i++)
        {
            if (Types(layouts[i], (modifiers & Hotkey.MOD_SHIFT) != 0, vk)) return true;
        }
        return false;
    }

    private static bool Types(IntPtr layout, bool shift, uint vk)
    {
        var down = new byte[256];
        down[0x11] = down[0xA2] = down[0x12] = down[0xA5] = 0x80; // Ctrl、左 Ctrl、Alt、右 Alt
        if (shift) down[0x10] = down[0xA0] = 0x80;
        var text = new char[8];
        int n = ToUnicodeEx(vk, MapVirtualKeyExW(vk, 0, layout), down, text, text.Length, 4 /* 不影响用户正在打的字 */, layout);
        return n < 0 || n > 0 && !char.IsControl(text[0]) && text[0] != ' ';
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint thread);

    [DllImport("user32.dll")]
    private static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[] list);

    [DllImport("user32.dll")]
    private static extern int GetKeyboardType(int what);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyExW(uint code, uint type, IntPtr layout);

    [DllImport("user32.dll")]
    private static extern int ToUnicodeEx(uint vk, uint scan, byte[] state, [Out, MarshalAs(UnmanagedType.LPArray)] char[] text, int size, uint flags, IntPtr layout);
}
