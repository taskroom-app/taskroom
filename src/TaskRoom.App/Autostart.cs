using Microsoft.Win32;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>
/// 开机自启动：写当前用户的 Run 注册表项（HKCU\...\CurrentVersion\Run），不需要管理员权限。
/// 只在用户主动打开时写入，关闭时删除；不碰别的程序的启动项。
/// </summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = Product.Name;
    public const string Argument = "--autostart";

    private static string Command => $"\"{Environment.ProcessPath}\" {Argument}";

    public enum State { Off, On, OtherPath }

    public static State Get()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key?.GetValue(ValueName) is not string value) return State.Off;
        return value.Equals(Command, StringComparison.OrdinalIgnoreCase) ? State.On : State.OtherPath;
    }

    /// <summary>当前登记的启动命令（没有时为 null），用于提示。</summary>
    public static string? Registered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) as string;
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (on) key.SetValue(ValueName, Command, RegistryValueKind.String);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>读写开机启动设置时可能出现、要告诉用户的错误。</summary>
    public static bool IsExpected(Exception e) =>
        e is System.Security.SecurityException or UnauthorizedAccessException or IOException;
}
