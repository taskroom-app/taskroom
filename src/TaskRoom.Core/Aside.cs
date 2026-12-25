using System.Text.Json;
using System.Text.Json.Serialization;

namespace TaskRoom.Core;

/// <summary>为什么把窗口收起来。两样可以同时有，都结束了窗口才回来。</summary>
[Flags]
public enum AsideFor
{
    None = 0,
    /// <summary>不想让别人看到的程序。</summary>
    Private = 1,
    /// <summary>共享屏幕前清场。</summary>
    Share = 2,
}

/// <summary>任意桌面上的一个窗口。</summary>
/// <param name="ProjectId">在哪个桌面；在所有桌面都显示的为 null。</param>
/// <param name="Here">在当前桌面上看得到。</param>
/// <param name="Aside">已经收起来了。</param>
public sealed record SpaceWindow(WindowKey Key, string Exe, string Title, string? ProjectId, bool Here, bool Aside);

/// <summary>一个收起来的窗口，原来在哪里。</summary>
public sealed class AsideItem
{
    public long Hwnd { get; set; }
    public uint Pid { get; set; }
    public long ProcessStartTime { get; set; }
    public string Exe { get; set; } = "";
    /// <summary>原来在哪个桌面；null = 在所有桌面都显示。</summary>
    public string? From { get; set; }
    public AsideFor For { get; set; }

    [JsonIgnore] public WindowKey Key => new(Hwnd, Pid, ProcessStartTime);
}

public sealed class AsideFile
{
    public AsideFor On { get; set; }
    public List<AsideItem> Items { get; set; } = new();
}

/// <param name="Moved">这一次收起（或放回）了几个窗口。</param>
/// <param name="Failed">Windows 不让挪的。</param>
public sealed record AsideResult(int Moved, int Failed);

/// <summary>
/// 一键把窗口收起来，再按一次回到各自原来的桌面。只记窗口原来在哪里，怎么收由 <see cref="IProjectSpace"/> 决定。
/// 先写记录（aside.json）再挪。TaskRoom 退出时全部放回；意外退出的，下次启动时放回。线程安全。
/// </summary>
public sealed class AsideKeeper
{
    public const string FileName = "aside.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter() } };

    private readonly IProjectSpace _ws;
    private readonly string _path;
    private readonly Lock _gate = new();
    private AsideFile _data;
    private bool _closed;

    public AsideKeeper(IProjectSpace ws, string dataDirectory)
    {
        _ws = ws;
        _path = Path.Combine(dataDirectory, FileName);
        _data = Load();
    }

    public AsideFor On { get { lock (_gate) return _data.On; } }
    public int Count { get { lock (_gate) return _data.Items.Count; } }

    /// <summary>收起这些程序在所有桌面上的窗口。现在没有窗口也算打开了，之后新开的用 <see cref="Add"/>。</summary>
    public AsideResult HidePrivate(IReadOnlyCollection<string> exes) =>
        Put(AsideFor.Private, w => Has(exes, w.Exe), i => Has(exes, i.Exe));

    /// <summary>当前桌面上只留下 <paramref name="keep"/>，其他的都收起。</summary>
    public AsideResult HideOthers(IReadOnlyCollection<WindowKey> keep)
    {
        string here = _ws.CurrentProjectId;
        return Put(AsideFor.Share, w => w.Here && !keep.Contains(w.Key), i => i.From is null || i.From == here);
    }

    private AsideResult Put(AsideFor what, Func<SpaceWindow, bool> which, Func<AsideItem, bool> already)
    {
        lock (_gate)
        {
            if (_closed) return new AsideResult(0, 0);
            var todo = _ws.AllWindows().Where(w => !w.Aside && which(w)).ToList();
            foreach (var i in _data.Items.Where(already)) i.For |= what;
            // 记着、但已经不在那边的（用户自己挪走了）：重新记。
            _data.Items.RemoveAll(i => todo.Any(w => w.Key == i.Key));
            _data.Items.AddRange(todo.Select(w => new AsideItem
            {
                Hwnd = w.Key.Hwnd, Pid = w.Key.Pid, ProcessStartTime = w.Key.ProcessStartTime, Exe = w.Exe, From = w.ProjectId, For = what,
            }));
            var before = _data.On;
            _data.On |= what;
            Save();
            if (todo.Count == 0) return new AsideResult(0, 0);
            IReadOnlyCollection<WindowKey> moved = [];
            try
            {
                moved = _ws.PutAside(todo.Select(w => w.Key).ToList());
            }
            catch
            {
                _data.On = before; // 一个都没收成，不算打开了
                throw;
            }
            finally
            {
                if (_data.Items.RemoveAll(i => todo.Any(w => w.Key == i.Key) && !moved.Contains(i.Key)) > 0) Save();
            }
            return new AsideResult(moved.Count, todo.Count - moved.Count);
        }
    }

    /// <summary>收着的时候，要收的程序又新开了一个窗口，也收起来。返回有没有收。</summary>
    public bool Add(WindowKey key)
    {
        lock (_gate) return _data.On.HasFlag(AsideFor.Private) && Put(AsideFor.Private, w => w.Key == key, _ => false).Moved > 0;
    }

    /// <summary>这个原因结束了：没有别的原因还要收着的窗口，回到原来的桌面。返回放回了几个。</summary>
    public int Back(AsideFor what)
    {
        lock (_gate)
        {
            int moved = Back(what, _ => true);
            _data.On &= ~what;
            Save();
            if (_data.Items.Count == 0) _ws.CloseAside();
            return moved;
        }
    }

    /// <summary>某个程序不用再收着了，其他的不动。返回放回了几个。</summary>
    public int BackOnly(string exe)
    {
        lock (_gate)
        {
            int moved = Back(AsideFor.Private, i => i.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase));
            Save();
            if (_data.Items.Count == 0) _ws.CloseAside();
            return moved;
        }
    }

    private int Back(AsideFor what, Func<AsideItem, bool> which)
    {
        var mine = _data.Items.Where(which).ToList();
        var back = mine.Where(i => (i.For & ~what) == 0).ToList();
        int moved = back.Count == 0 ? 0 : _ws.TakeBack(back.Select(i => (i.Key, i.From)).ToList()).Count; // 出错时什么都没改，可以再按一次
        foreach (var i in mine) i.For &= ~what;
        _data.Items.RemoveAll(back.Contains);
        return moved;
    }

    /// <summary>全部放回，不管为什么收的。启动（上次意外退出）、退出和急救时用。返回放回了几个。</summary>
    /// <param name="close">要退出了，之后不再收窗口（可能还有按键在排队）。</param>
    public int BackAll(bool close = false)
    {
        lock (_gate)
        {
            _closed |= close;
            int moved = _data.Items.Count == 0 ? 0 : _ws.TakeBack(_data.Items.Select(i => (i.Key, i.From)).ToList()).Count;
            _ws.CloseAside(); // 记录丢了，那个桌面也要收掉
            if (_data.On == AsideFor.None && _data.Items.Count == 0) return moved;
            _data = new AsideFile();
            Save();
            return moved;
        }
    }

    private static bool Has(IReadOnlyCollection<string> exes, string exe) => exes.Contains(exe, StringComparer.OrdinalIgnoreCase);

    // ---------------- 记录 ----------------

    private AsideFile Load()
    {
        foreach (string p in new[] { _path, _path + ".bak" })
        {
            if (!File.Exists(p)) continue;
            try
            {
                if (JsonSerializer.Deserialize<AsideFile>(File.ReadAllText(p), Json) is { } f) return f;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                // 用上一份；都读不出来时，窗口留在那个桌面上，关掉它时 Windows 会挪到当前桌面。
            }
        }
        return new AsideFile();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string tmp = _path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            JsonSerializer.Serialize(fs, _data, Json);
            fs.Flush(flushToDisk: true);
        }
        if (File.Exists(_path)) File.Replace(tmp, _path, _path + ".bak", ignoreMetadataErrors: true);
        else File.Move(tmp, _path);
    }
}
