using System.Text.Json;

namespace TaskRoom.Core;

public sealed class Project
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTimeOffset LastUsedAt { get; set; }

    /// <summary>虚拟桌面模式下对应的 Windows 桌面 ID；藏窗口模式下为空。</summary>
    public string DesktopId { get; set; } = "";

    /// <summary>收窗口用的临时桌面：不列出来，切换时跳过，窗口都放回后删掉。</summary>
    public bool Aside { get; set; }
}

public sealed class ProjectsFile
{
    public int Version { get; set; } = 1;
    public string CurrentProjectId { get; set; } = "";
    public List<Project> Projects { get; set; } = new();

    /// <summary>在所有项目里都显示的程序（例如音乐、聊天软件），按程序文件名记录，例如 Spotify.exe。</summary>
    public List<string> AlwaysVisibleExes { get; set; } = new();

    /// <summary>
    /// 窗口属于哪个项目。TaskRoom 重启（不是电脑重启）后，靠它把还开着的窗口放回原来的项目。
    /// 只记句柄、进程 ID 和进程启动时间，不记窗口标题。
    /// </summary>
    public List<WindowOwnership> Windows { get; set; } = new();
}

public sealed record WindowOwnership(long Hwnd, uint Pid, long ProcessStartTime, string ProjectId);

public interface IProjectStore
{
    ProjectsFile? Load(out string? problem);
    void Save(ProjectsFile file);
}

/// <summary>projects.json：长期保留的项目数据。写入时先写临时文件再替换，旧版本留作 .bak。</summary>
public sealed class ProjectStore(string dataDirectory) : IProjectStore
{
    public const string FileName = "projects.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 中文按原样写，方便手动查看
    };

    public string FilePath { get; } = Path.Combine(dataDirectory, FileName);

    /// <summary>读取失败时返回 null，并把坏文件改名保留，调用方从空数据开始。</summary>
    public ProjectsFile? Load(out string? problem)
    {
        problem = null;
        foreach (var p in new[] { FilePath, FilePath + ".bak" })
        {
            if (!File.Exists(p)) continue;
            try
            {
                using var fs = File.OpenRead(p);
                var file = JsonSerializer.Deserialize<ProjectsFile>(fs, JsonOptions);
                if (file is not null) return file;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                problem ??= F($"{Path.GetFileName(p)} 无法读取：{e.Message}");
            }
        }
        if (problem is not null && File.Exists(FilePath))
        {
            try { File.Move(FilePath, FilePath + $".corrupt-{DateTime.Now:yyyyMMdd-HHmmss}"); }
            catch (IOException) { }
        }
        return null;
    }

    public void Save(ProjectsFile file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string tmp = FilePath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(fs, file, JsonOptions);
            fs.Flush(flushToDisk: true);
        }
        if (File.Exists(FilePath)) File.Replace(tmp, FilePath, FilePath + ".bak", ignoreMetadataErrors: true);
        else File.Move(tmp, FilePath);
    }
}
