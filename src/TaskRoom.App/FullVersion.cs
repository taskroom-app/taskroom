using System.ComponentModel;
using System.Diagnostics;

namespace TaskRoom.App;

/// <summary>
/// 微软商店里的完整版（TaskRoom），比这个版本多两样：一键开工、桌面用时。提到它的地方只有这几处：托盘菜单里一项、设置最下面一块、
/// 引导最后一页一行、切换框里按 Ctrl+E 或 Ctrl+O 时一行。从不自己弹出来。程序本身不联网，用户点了才打开商店。
/// </summary>
internal static class FullVersion
{
    private const string StoreApp = "ms-windows-store://pdp/?productid=9PJR2GKVZ3GF&cid=free-app";
    private const string StoreWeb = "https://apps.microsoft.com/detail/9PJR2GKVZ3GF?cid=free-app";

    public static string MenuText => T("完整版（微软商店）…");
    public static string TourText => T("完整版还能一键开工、自动记用时，设置的最下面有介绍。");
    public static string ListText => T("一次打开一个桌面的全部程序和网页，是完整版的功能。设置的最下面有介绍。");

    /// <summary>打开商店里的页面；没有商店的电脑上用浏览器打开。返回给用户看的错误，null = 成功。</summary>
    public static string? Open()
    {
        if (Win32WindowHost.TestQuiet) return null;
        foreach (string link in new[] { StoreApp, StoreWeb })
        {
            try
            {
                Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })?.Dispose();
                return null;
            }
            catch (Win32Exception)
            {
                // 这台电脑上没有能打开它的程序，换下一个。
            }
        }
        return F($"打不开微软商店。可以在浏览器里打开这一页：{StoreWeb}");
    }
}
