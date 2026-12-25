namespace TaskRoom.Win32;

public readonly record struct WindowRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public override string ToString() => $"{Left},{Top} {Width}x{Height}";
}

/// <summary>窗口的位置状态：showCmd（1 正常 / 2 最小化 / 3 最大化）和还原后的位置。</summary>
public readonly record struct WindowPlacementInfo(int ShowCmd, WindowRect NormalRect);

/// <summary>某一时刻对一个顶层窗口的观察结果。</summary>
public sealed record WindowSnapshot
{
    public required IntPtr Handle { get; init; }
    public required ProcessIdentity Process { get; init; }
    public string? ExePath { get; init; }
    public required string ClassName { get; init; }
    /// <summary>窗口标题只用于命令行显示，不写日志（可能含隐私内容）。</summary>
    public required string Title { get; init; }
    public bool Visible { get; init; }
    public bool Cloaked { get; init; }
    public bool Minimized { get; init; }
    public bool Maximized { get; init; }
    public bool Hung { get; init; }
    public bool? Elevated { get; init; }
    public IntPtr Owner { get; init; }
    public long ExStyle { get; init; }
    public WindowRect Rect { get; init; }
    public WindowPlacementInfo? Placement { get; init; }

    /// <summary>不归 TaskRoom 管的原因；为 null 表示是用户能在任务栏看到的普通窗口。</summary>
    public string? ExcludeReason { get; init; }

    public bool Manageable => ExcludeReason is null;
    public string ExeName => ExePath is null ? "?" : Path.GetFileName(ExePath);
    public string HandleText => WindowApi.FormatHandle(Handle);
}
