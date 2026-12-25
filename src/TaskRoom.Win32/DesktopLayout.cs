namespace TaskRoom.Win32;

/// <summary>Windows 虚拟桌面的未公开接口有几种排法：编号一样，方法的顺序不一样。</summary>
public enum DesktopLayout
{
    /// <summary>不认识，一个方法都不能调用。</summary>
    Unknown,
    /// <summary>Windows 11 22H2、23H2（2024 年 1 月的更新 22621.3085 / 22631.3085 起）。</summary>
    Win11_22H2,
    /// <summary>Windows 11 24H2 起，比上面的多一个 SwitchDesktopAndMoveForegroundView，后面的方法都往后挪了一位。</summary>
    Win11_24H2,
}

public static class DesktopLayouts
{
    /// <summary>实机测过的最新版本（26H2）。</summary>
    public const int NewestTried = 26300;

    /// <summary>
    /// 该用哪种排法。只核对桌面列表是不够的：前几个方法两种排法都一样，读出来都对，可一新建桌面就会调到别的方法上，
    /// 可能弄崩资源管理器。所以还要数一数这台电脑上的接口有几个方法，和版本号对得上才用。
    /// </summary>
    /// <param name="methods">接口的方法个数（<see cref="ProxyMethods"/>）；读不到时为 null，这时只认版本号确定的那几个版本。</param>
    public static DesktopLayout Pick(int build, int? methods) => (build, methods) switch
    {
        ( >= 26100, 22) or ( >= 26100 and <= NewestTried, null) => DesktopLayout.Win11_24H2,
        ( >= 22621 and < 23000, 21) or (22621 or 22631, null) => DesktopLayout.Win11_22H2,
        _ => DesktopLayout.Unknown,
    };
}
