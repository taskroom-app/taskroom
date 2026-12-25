using System.Text.Json;

namespace TaskRoom.Core;

/// <summary>贴在某个程序上的便签。</summary>
public sealed class AppNote
{
    /// <summary>程序的文件名，例如 EXCEL.EXE。</summary>
    public string Exe { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>便签右下角离窗口右下角多远（100% 缩放时的像素）。</summary>
    public double Right { get; set; } = DefaultRight;
    public double Bottom { get; set; } = DefaultBottom;
    /// <summary>收成一个小标签。</summary>
    public bool Folded { get; set; }

    public const double DefaultRight = 28, DefaultBottom = 44;
}

/// <summary>app-notes.json：每个程序一张便签，只存在这台电脑上。没有字的不留。不是线程安全的，只在界面线程上用。</summary>
public sealed class AppNotes
{
    public const string FileName = "app-notes.json";
    public const int MaxLength = 2000;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly List<AppNote> _notes;

    public AppNotes(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, FileName);
        _notes = Load();
    }

    public int Count => _notes.Count;

    public AppNote? Of(string exe) => _notes.FirstOrDefault(n => n.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));

    /// <summary>记下来；字都删光了就去掉这张便签。</summary>
    public void Put(AppNote note)
    {
        _notes.RemoveAll(n => n.Exe.Equals(note.Exe, StringComparison.OrdinalIgnoreCase));
        if (note.Text.Trim().Length > 0) _notes.Add(note);
        Save();
    }

    private List<AppNote> Load()
    {
        bool broken = false;
        foreach (string p in new[] { _path, _path + ".bak" })
        {
            if (!File.Exists(p)) continue;
            try
            {
                if (JsonSerializer.Deserialize<List<AppNote>>(File.ReadAllText(p), Json) is { } list) return list.Where(n => n.Exe.Length > 0).ToList();
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                broken = true;
            }
        }
        if (broken && File.Exists(_path)) // 留着坏文件，不要被新的盖掉
        {
            try { File.Move(_path, _path + $".corrupt-{DateTime.Now:yyyyMMdd-HHmmss}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return [];
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string tmp = _path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(fs, _notes, Json);
            fs.Flush(flushToDisk: true);
        }
        if (File.Exists(_path)) File.Replace(tmp, _path, _path + ".bak", ignoreMetadataErrors: true);
        else File.Move(tmp, _path);
    }
}
