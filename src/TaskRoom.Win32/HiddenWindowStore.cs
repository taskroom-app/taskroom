using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskRoom.Win32;

public enum HiddenState
{
    /// <summary>已写入记录、已发出隐藏请求，但还没确认窗口真的藏起来了。</summary>
    Hiding,
    /// <summary>已确认隐藏。</summary>
    Hidden,
}

public sealed class HiddenWindowRecord
{
    public long Hwnd { get; set; }
    public uint Pid { get; set; }
    public long ProcessStartTime { get; set; }
    public string Exe { get; set; } = "";
    /// <summary>非 0 表示这是跟随所属窗口一起藏的弹窗/对话框。</summary>
    public long OwnerHwnd { get; set; }
    public HiddenState State { get; set; }
    public DateTimeOffset HiddenAtUtc { get; set; }
    public bool WasMinimized { get; set; }
    public bool WasMaximized { get; set; }
    public WindowRect Rect { get; set; }

    [JsonIgnore] public IntPtr Handle => (IntPtr)Hwnd;
    [JsonIgnore] public ProcessIdentity Identity => new(Pid, ProcessStartTime);
}

public sealed class HiddenWindowFile
{
    public int Version { get; set; } = 1;
    public List<HiddenWindowRecord> Windows { get; set; } = new();
}

public sealed class HiddenStoreUnreadableException(string message, Exception inner) : Exception(message, inner);

/// <summary>
/// hidden-windows.json：被藏窗口的记录。先落盘，再隐藏。
/// 写入方式：先写临时文件并刷到磁盘，再原子替换正式文件，旧版本留作 .bak。
/// 多个进程（主程序、看护进程、命令行）通过命名互斥量串行访问。
/// </summary>
public sealed class HiddenWindowStore
{
    public const string FileName = "hidden-windows.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly string _path;

    public HiddenWindowStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _path = Path.Combine(dataDirectory, FileName);
    }

    public string FilePath => _path;

    /// <summary>取得跨进程锁。等不到就抛异常，调用方不应在没拿到锁时改记录。</summary>
    public IDisposable Lock(TimeSpan? timeout = null) => new StoreLock(timeout ?? TimeSpan.FromSeconds(5));

    /// <summary>
    /// 读取记录。正式文件读不了时退回 .bak；两者都读不了就抛 <see cref="HiddenStoreUnreadableException"/>，
    /// 绝不当作「没有记录」处理，否则会在坏记录上覆盖写入，丢失被藏窗口的信息。
    /// </summary>
    public HiddenWindowFile Load()
    {
        if (!File.Exists(_path) && !File.Exists(BackupPath)) return new HiddenWindowFile();

        Exception? first = null;
        foreach (var p in new[] { _path, BackupPath })
        {
            if (!File.Exists(p)) continue;
            try
            {
                using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read);
                return JsonSerializer.Deserialize<HiddenWindowFile>(fs, JsonOptions) ?? new HiddenWindowFile();
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                first ??= e;
            }
        }
        throw new HiddenStoreUnreadableException(F($"隐藏记录无法读取：{_path}"), first!);
    }

    public void Save(HiddenWindowFile file)
    {
        string tmp = _path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(fs, file, JsonOptions);
            fs.Flush(flushToDisk: true);
        }

        if (File.Exists(_path))
            File.Replace(tmp, _path, BackupPath, ignoreMetadataErrors: true);
        else
            File.Move(tmp, _path);
    }

    private string BackupPath => _path + ".bak";

    private sealed class StoreLock : IDisposable
    {
        private readonly Mutex _mutex = new(false, @"Local\TaskRoom.HiddenWindows");

        public StoreLock(TimeSpan timeout)
        {
            bool acquired;
            try
            {
                acquired = _mutex.WaitOne(timeout);
            }
            catch (AbandonedMutexException)
            {
                // 上一个持有者异常退出。记录文件是原子替换的，不会写坏，可以继续用。
                acquired = true;
            }
            if (!acquired)
            {
                _mutex.Dispose();
                throw new TimeoutException(T("隐藏记录正被其他 TaskRoom Free 进程占用。"));
            }
        }

        public void Dispose()
        {
            _mutex.ReleaseMutex();
            _mutex.Dispose();
        }
    }
}
