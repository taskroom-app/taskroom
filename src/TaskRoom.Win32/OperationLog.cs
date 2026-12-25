using System.Globalization;

namespace TaskRoom.Win32;

/// <summary>
/// 简单的追加式日志。只记句柄、进程 ID、程序名和结果，不记窗口标题（可能含隐私内容）。
/// 写日志失败不影响窗口操作。
/// </summary>
public sealed class OperationLog(string dataDirectory)
{
    /// <summary>超过这个大小就改名为 taskroom.old.log（盖掉更早的），重新开始写。</summary>
    private const long MaxBytes = 2 * 1024 * 1024;

    private readonly string _path = Path.Combine(dataDirectory, "taskroom.log");
    private readonly Lock _gate = new();

    public string FilePath => _path;

    public void Write(string action, IntPtr hwnd, uint pid, string exe, string result)
    {
        Write($"{action} hwnd={WindowApi.FormatHandle(hwnd)} pid={pid} exe={exe} -> {result}");
    }

    public void Write(string message)
    {
        string line = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture)
                      + " " + message + Environment.NewLine;
        lock (_gate)
        {
            try
            {
                long size;
                using (var fs = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                using (var w = new StreamWriter(fs))
                {
                    w.Write(line);
                    w.Flush();
                    size = fs.Length;
                }
                // 看护进程也写这个文件；它正开着时改不了名，下次写的时候再试。
                if (size > MaxBytes) File.Move(_path, Path.ChangeExtension(_path, ".old.log"), overwrite: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
