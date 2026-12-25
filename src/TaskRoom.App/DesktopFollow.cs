using System.Windows;
using System.Windows.Interop;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>虚拟桌面模式下，让 TaskRoom 自己的提示和切换框出现在当前桌面（否则可能留在打开它们时的那个桌面上）。</summary>
internal static class DesktopFollow
{
    public static VirtualDesktopApi? Api { get; set; }

    public static void Bring(Window w)
    {
        if (Api is null) return;
        try
        {
            Api.MoveOwnWindowToCurrent(new WindowInteropHelper(w).EnsureHandle());
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or TimeoutException or InvalidOperationException)
        {
            // 挪不过去只是看不到提示，不影响功能。
        }
    }
}
