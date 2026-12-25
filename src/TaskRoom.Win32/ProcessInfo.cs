using static TaskRoom.Win32.Interop.NativeMethods;

namespace TaskRoom.Win32;

/// <summary>
/// 进程身份 = 进程 ID + 进程启动时间（FILETIME）。
/// 窗口句柄和进程 ID 都会被系统重复使用，只有加上启动时间一起核对才可靠。
/// </summary>
public readonly record struct ProcessIdentity(uint Pid, long StartTime)
{
    /// <summary>读不到启动时间时为 false：这种窗口不能隐藏，因为之后无法确认身份。</summary>
    public bool IsKnown => Pid != 0 && StartTime != 0;
}

public static class ProcessInfo
{
    public static uint CurrentPid { get; } = (uint)Environment.ProcessId;

    public static long GetStartTime(uint pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return 0;
        try
        {
            return GetProcessTimes(h, out long creation, out _, out _, out _) ? creation : 0;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static string? GetImagePath(uint pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var buf = new char[1024];
            int size = buf.Length;
            return QueryFullProcessImageNameW(h, 0, buf, ref size) ? new string(buf, 0, size) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    // ---------------- 这个进程算哪个程序 ----------------

    /// <summary>这些进程会启动别的程序，往上找到它们就停。</summary>
    private static readonly HashSet<string> Starters = new(StringComparer.OrdinalIgnoreCase)
        { "explorer.exe", "svchost.exe", "services.exe", "sihost.exe", "userinit.exe", "winlogon.exe", "taskhostw.exe", "RuntimeBroker.exe" };

    /// <summary>
    /// 一个后台进程（例如专门放声音的）属于哪些程序：先是它自己，再是启动它的，直到一个有窗口的程序为止。
    /// 例如 Teams 的声音由 msedgewebview2.exe 放出来，往上找到 ms-teams.exe。
    /// 有窗口就停：在编辑器的终端里打开的浏览器是另一个程序，不能算成编辑器。
    /// </summary>
    public static IReadOnlyList<string> Programs(uint pid)
    {
        var names = new List<string>();
        Dictionary<uint, uint>? parents = null;
        HashSet<uint>? windowed = null;
        long childStart = long.MaxValue;
        for (int depth = 0; depth < 8 && pid != 0; depth++)
        {
            long start = GetStartTime(pid);
            // 上一级早就退出、进程 ID 又给了别人时，启动时间会比下一级晚。
            if (start == 0 || start > childStart || GetImagePath(pid) is not { } path) break;
            string exe = Path.GetFileName(path);
            if (Starters.Contains(exe) && depth > 0) break;
            if (!names.Contains(exe, StringComparer.OrdinalIgnoreCase)) names.Add(exe);
            windowed ??= WindowApi.EnumerateTopLevel().Where(WindowApi.HasOrdinaryShape).Select(h => WindowApi.GetIdentity(h).Pid).ToHashSet();
            if (windowed.Contains(pid)) break;
            parents ??= Parents();
            childStart = start;
            if (!parents.TryGetValue(pid, out pid)) break;
        }
        return names;
    }

    private static Dictionary<uint, uint> Parents()
    {
        var result = new Dictionary<uint, uint>();
        IntPtr snapshot = CreateToolhelp32Snapshot(2 /* 进程 */, 0);
        if (snapshot == new IntPtr(-1)) return result;
        try
        {
            var e = new PROCESSENTRY32 { dwSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<PROCESSENTRY32>() };
            for (bool ok = Process32FirstW(snapshot, ref e); ok; ok = Process32NextW(snapshot, ref e)) result[e.th32ProcessID] = e.th32ParentProcessID;
        }
        finally
        {
            CloseHandle(snapshot);
        }
        return result;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct PROCESSENTRY32
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32 entry);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32 entry);

    /// <summary>进程是否以管理员权限运行；读不到时返回 null。</summary>
    public static bool? IsElevated(uint pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            if (!OpenProcessToken(h, TOKEN_QUERY, out IntPtr token)) return null;
            try
            {
                return GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _)
                    ? elevated != 0
                    : null;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(h);
        }
    }
}
