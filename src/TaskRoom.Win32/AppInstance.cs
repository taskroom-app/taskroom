namespace TaskRoom.Win32;

/// <summary>每个数据目录只允许一个 TaskRoom。看护进程也用它判断有没有新的 TaskRoom 已经接手。</summary>
public static class AppInstance
{
    /// <summary>TaskRoom 从启动到结束一直占有这个互斥体。</summary>
    public static string MutexName(string dataDir) => @"Local\" + ControlPipe.NameFor(dataDir).Replace("Control", "App");

    /// <summary>
    /// 商店里的完整版有没有在运行。它的数据目录在安装包自己的文件夹里，和这个版本互不占用，所以要按那个目录去查。
    /// </summary>
    /// <param name="packages">各安装包的数据所在的文件夹，平时是 %LOCALAPPDATA%\Packages。</param>
    public static bool StoreVersionRunning(string packages)
    {
        try
        {
            return Directory.EnumerateDirectories(packages, "HenriWang.TaskRoom_*").Any(d => IsRunning(Path.Combine(d, "LocalState")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 现在有没有 TaskRoom 在运行。要看有没有人占有，不能只看互斥体在不在：
    /// 第二个 TaskRoom 弹着「已经在运行了」的时候也开着它，但没有占有。
    /// 查不了就当作没有，看护进程会照常放回窗口。
    /// </summary>
    public static bool IsRunning(string dataDir)
    {
        Mutex? mutex;
        try
        {
            if (!Mutex.TryOpenExisting(MutexName(dataDir), out mutex)) return false;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return false;
        }
        using (mutex)
        {
            try
            {
                if (!mutex.WaitOne(0)) return true;
            }
            catch (AbandonedMutexException)
            {
                // 占有它的 TaskRoom 已经意外结束；现在由这里占有，下面马上放掉。
            }
            mutex.ReleaseMutex();
            return false;
        }
    }
}
