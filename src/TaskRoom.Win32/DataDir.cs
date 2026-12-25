namespace TaskRoom.Win32;

/// <summary>数据目录：环境变量 TASKROOM_DATA_DIR（测试用），否则是 %LOCALAPPDATA%\TaskRoom Free。</summary>
public static class DataDir
{
    public static string Resolve() =>
        Environment.GetEnvironmentVariable("TASKROOM_DATA_DIR") is { Length: > 0 } d ? Path.GetFullPath(d)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Product.Name);
}
