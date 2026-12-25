using System.Text.Json;

namespace TaskRoom.Win32;

/// <summary>
/// 把某些程序静音，之后只取消自己静音过的。
/// Windows 会一直记住每个程序的静音，程序重开、电脑重启后都还在，所以和藏窗口一样守规矩：
/// 先写记录（muted-apps.json）再静音；用户自己静音的不碰；TaskRoom 意外退出时由看护进程取消，启动时再查一遍。
/// 取消时程序正好没开着的，记录留着，等它下次出声时取消。
/// </summary>
public sealed class AppMuter : IDisposable
{
    public const string FileName = "muted-apps.json";
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(3);

    private readonly string _path;
    private readonly OperationLog _log;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    /// <summary>我们静音过、还没取消的声音。</summary>
    private HashSet<string> _ours;
    /// <summary>这一次静音过的。后来又有声音了，是用户自己在音量合成器里打开的，不再管它。</summary>
    private readonly HashSet<string> _done = new();
    /// <summary>已经看过、不是要静音的程序，不用每次都去查进程。</summary>
    private readonly HashSet<string> _others = new();
    private Func<uint, bool>? _match;
    private AudioSessions? _sessions;
    private bool _disposed;

    public AppMuter(string dataDirectory, OperationLog log)
    {
        _path = Path.Combine(dataDirectory, FileName);
        _log = log;
        _ours = Load();
        _timer = new Timer(_ => Look(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>有没有静音过、还没取消的。</summary>
    public bool Any { get { lock (_gate) return _ours.Count > 0; } }

    /// <summary>
    /// 从现在起，进程满足 <paramref name="match"/> 的程序都静音，后来才出声的也一样；以前静音过、现在不满足的，恢复声音。
    /// null = 不再静音，取消以前静音过的。条件变了就再调用一次，仍然要静音的程序中间不会漏出声音。
    /// </summary>
    public void Set(Func<uint, bool>? match) => Mta(() =>
    {
        lock (_gate)
        {
            if (_disposed) return;
            _match = match;
            _done.Clear();
            _others.Clear();
            LookLocked();
            Schedule();
        }
    });

    /// <summary>取消所有静音过的，返回还剩几个没取消（程序没开着，要等它下次出声）。启动、退出、急救和看护进程用。</summary>
    public int UnmuteAll()
    {
        Set(null);
        lock (_gate) return _ours.Count;
    }

    private void Look()
    {
        lock (_gate)
        {
            if (_disposed) return;
            LookLocked();
            Schedule();
        }
    }

    /// <summary>有要静音的，或有等着取消的，才需要继续看。</summary>
    private void Schedule()
    {
        bool busy = _match is not null || _ours.Count > 0;
        _timer.Change(busy ? Every : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (busy) return;
        _sessions?.Dispose();
        _sessions = null;
    }

    private void LookLocked()
    {
        if (_match is null && _ours.Count == 0) return;
        _sessions ??= new AudioSessions(Appeared);
        Apply(_sessions.List(), all: true);
    }

    /// <summary>有程序刚开始出声：不等下一次看，马上处理，免得漏出一声。</summary>
    private void Appeared(AudioSession session)
    {
        lock (_gate)
        {
            if (!_disposed) Apply([session], all: false);
        }
    }

    /// <param name="all">这是现在全部的声音，不只是刚出现的那个。</param>
    private void Apply(IReadOnlyList<AudioSession> sessions, bool all)
    {
        if (_match is null)
        {
            var back = sessions.Where(s => _ours.Contains(s.Id)).ToList();
            var failed = back.Where(s => s.Muted && !s.SetMuted(false)).Select(s => s.Id).ToHashSet();
            int n = _ours.RemoveWhere(id => back.Any(s => s.Id == id) && !failed.Contains(id));
            if (n == 0) return;
            Save();
            _log.Write($"mute: {n} programs have sound again, {_ours.Count} not running now");
            return;
        }

        var todo = new List<AudioSession>();
        var free = new HashSet<string>(); // 恢复了声音的
        foreach (var s in sessions)
        {
            if (_others.Contains(s.Instance)) continue;
            if (!_match(s.Pid))
            {
                // 以前是我们静音的：刚从名单里去掉，或者别的程序共用同一个名字，被 Windows 记着的静音连累了。
                if (s.Muted && _ours.Contains(s.Id) && !s.SetMuted(false)) continue; // 没成功，下次再试
                _others.Add(s.Instance);
                free.Add(s.Id);
            }
            else if (!s.Muted && !_done.Contains(s.Instance)) todo.Add(s);
            else if (s.Muted && _ours.Contains(s.Id)) _done.Add(s.Instance); // 程序重开后还静着，是上次的
        }
        if (all)
        {
            free.ExceptWith(sessions.Where(s => !_others.Contains(s.Instance)).Select(s => s.Id));
            if (_ours.RemoveWhere(free.Contains) is > 0 and var n)
            {
                Save();
                _log.Write($"mute: {n} programs have sound again, no longer chosen");
            }
        }
        if (todo.Count == 0) return;
        var before = _ours.ToHashSet();
        foreach (var s in todo) _ours.Add(s.Id);
        if (!Save()) // 记不下来就不静音，不然没人知道要取消
        {
            _ours = before;
            return;
        }
        foreach (var s in todo)
            if (s.SetMuted(true)) _done.Add(s.Instance);
        _log.Write($"mute: {todo.Count} programs");
    }

    // ---------------- 记录 ----------------

    private HashSet<string> Load()
    {
        foreach (string p in new[] { _path, _path + ".bak" })
        {
            if (!File.Exists(p)) continue;
            try { return JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(p)) ?? []; }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
            {
                _log.Write($"mute: {Path.GetFileName(p)} unreadable ({e.GetType().Name})");
            }
        }
        return [];
    }

    private bool Save()
    {
        try
        {
            string tmp = _path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                JsonSerializer.Serialize(fs, _ours);
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(_path)) File.Replace(tmp, _path, _path + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, _path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Write($"mute: cannot save ({e.GetType().Name})");
            return false;
        }
    }

    /// <summary>声音接口不能在界面线程上用，换到线程池上做，做完再回来。</summary>
    private static void Mta(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA) action();
        else Task.Run(action).GetAwaiter().GetResult();
    }

    public void Dispose() => Mta(() =>
    {
        lock (_gate)
        {
            _disposed = true;
            _timer.Dispose();
            _sessions?.Dispose();
            _sessions = null;
        }
    });
}
