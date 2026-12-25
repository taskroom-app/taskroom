using System.Runtime.InteropServices;

namespace TaskRoom.Win32;

/// <summary>
/// 看一眼某些键现在是不是按着。不装键盘钩子，不影响打字速度，也不记录按了什么。
/// 前台是管理员权限的窗口时，Windows 不让看，一律当作没按。
/// </summary>
public static class KeyState
{
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11;

    public static bool CtrlShiftDown() => Down(VK_CONTROL) && Down(VK_SHIFT);

    /// <summary>
    /// 除了 Ctrl 和 Shift，还有没有别的键或鼠标键按着。
    /// <paramref name="sinceLast"/>：上次查看之后按过又松开的也算。
    /// </summary>
    public static bool OtherKeyDown(bool sinceLast)
    {
        bool any = false;
        for (int vk = 1; vk < 0xFF; vk++)
        {
            if (vk is VK_SHIFT or VK_CONTROL or (>= 0xA0 and <= 0xA3) /* 左右 Shift、Ctrl */) continue;
            short s = GetAsyncKeyState(vk); // 全部看一遍，不提前结束：看过才会清掉「按过」的标记
            any |= s < 0 || (sinceLast && (s & 1) != 0);
        }
        return any;
    }

    private static bool Down(int vk) => GetAsyncKeyState(vk) < 0;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);
}
