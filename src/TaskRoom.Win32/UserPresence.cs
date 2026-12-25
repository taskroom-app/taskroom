using System.Runtime.InteropServices;

namespace TaskRoom.Win32;

/// <summary>人在不在用电脑、屏幕上是不是有全屏的内容。</summary>
public static class UserPresence
{
    /// <summary>距离上一次按键或动鼠标多久。</summary>
    public static TimeSpan IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info)
            ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime)) // 毫秒计数约 49 天归零一次，按无符号相减不受影响
            : TimeSpan.Zero;
    }

    /// <summary>有程序在全屏（看视频、演示、游戏）。</summary>
    public static bool FullScreen() =>
        SHQueryUserNotificationState(out int s) == 0 && s is 2 /* BUSY */ or 3 /* RUNNING_D3D_FULL_SCREEN */ or 4 /* PRESENTATION_MODE */;

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}
