using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using TaskRoom.Win32;

namespace TaskRoom.Watchdog;

/// <summary>
/// 看护进程：TaskRoom 被强行结束或崩溃时，恢复被静音的程序，告诉用户收起来的窗口在哪里。
///   TaskRoom.Watchdog.exe --watch &lt;pid&gt; &lt;启动时间&gt;   由 TaskRoom 启动，TaskRoom 一退出就放回所有藏起的窗口。
///   TaskRoom.Watchdog.exe                        直接双击 = 急救：放回所有藏起的窗口。
/// 它只显示自己记录里的窗口，从不关闭或结束任何程序。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        string dataDir = DataDir.Resolve();
        Directory.CreateDirectory(dataDir);
        UseSettingsIn(dataDir);
        var log = new OperationLog(dataDir);
        var hider = new WindowHider(new HiddenWindowStore(dataDir), log, TimeSpan.FromMilliseconds(2000));

        if (args.Length == 3 && args[0] == "--watch"
            && uint.TryParse(args[1], CultureInfo.InvariantCulture, out uint pid)
            && long.TryParse(args[2], CultureInfo.InvariantCulture, out long startTime))
            return Watch(pid, startTime, dataDir, hider, log);

        // 急救模式
        int n = RestoreAll(hider, log, "manual rescue", out int left);
        Unmute(dataDir, log);
        Message(n == 0 && left == 0 ? T("没有藏起的窗口，所有窗口都在屏幕上。")
            : left == 0 ? F($"已放回 {n} 个窗口。")
            : F($"已放回 {n} 个窗口，还有 {left} 个没能放回（程序可能没响应），稍后再运行一次试试。"),
            left == 0 ? MB_ICONINFORMATION : MB_ICONWARNING);
        return left == 0 ? 0 : 1;
    }

    private static int Watch(uint pid, long startTime, string dataDir, WindowHider hider, OperationLog log)
    {
        // 每个 TaskRoom 只要一个看护进程。
        using var single = new Mutex(true, $@"Local\TaskRoom.Watchdog.{pid}.{startTime}", out bool first);
        if (!first) return 0;

        Process main;
        try
        {
            main = Process.GetProcessById((int)pid);
            // 进程 ID 可能被复用，拿到进程之后再核对启动时间。
            if (ProcessInfo.GetStartTime(pid) != startTime)
                throw new ArgumentException("start time mismatch");
        }
        catch (ArgumentException)
        {
            // TaskRoom 在看护进程启动前就没了。
            log.Write("watchdog: main already gone");
            RestoreAndTell(dataDir, hider, log);
            return 0;
        }

        log.Write($"watchdog: watching pid={pid}");
        main.WaitForExit();
        int code;
        try { code = main.ExitCode; }
        catch (InvalidOperationException) { code = -1; }
        main.Dispose();

        RestoreAndTell(dataDir, hider, log, code);
        return 0;
    }

    private static void RestoreAndTell(string dataDir, WindowHider hider, OperationLog log, int exitCode = -1)
    {
        int n = RestoreAll(hider, log, $"main exited code={exitCode}", out int left, takenOver: () => AppInstance.IsRunning(dataDir));
        int aside = 0;
        if (!AppInstance.IsRunning(dataDir))
        {
            Unmute(dataDir, log);
            aside = AsideLeft(dataDir);
        }
        if (n == 0 && left == 0 && aside == 0) return; // 正常退出：TaskRoom 已经放回了所有窗口
        if (n == 0 && left == 0)
        {
            Message(F($"TaskRoom Free 意外退出了。收起的 {aside} 个窗口没有丢，在另一个 Windows 桌面上（按 Win+Tab 能看到）。\n\n重新打开 TaskRoom Free，它们会回到原来的桌面。"), MB_ICONWARNING);
            return;
        }
        Message(left == 0
                ? F($"TaskRoom Free 意外退出了，已放回 {n} 个藏起的窗口。\n\n重新打开 TaskRoom Free 后，窗口会回到原来的桌面。")
                : F($"TaskRoom Free 意外退出了。已放回 {n} 个窗口，还有 {left} 个没能放回（程序可能没响应）。\n\n重新打开 TaskRoom Free 时会再试一次。"),
            MB_ICONWARNING);
    }

    /// <summary>一键收起时静音的程序，恢复声音。</summary>
    private static void Unmute(string dataDir, OperationLog log)
    {
        try
        {
            using var muter = new AppMuter(dataDir, log);
            if (muter.Any) muter.UnmuteAll();
        }
        catch (Exception e) // 声音出了问题，也不能耽误放回窗口
        {
            log.Write($"watchdog: unmute failed {e.GetType().Name}");
        }
    }

    /// <summary>还有几个窗口收在另一个 Windows 桌面上（aside.json）。这里没有桌面接口，放回要等 TaskRoom。</summary>
    private static int AsideLeft(string dataDir)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "aside.json")));
            return doc.RootElement.GetProperty("items").EnumerateArray().Count(i => WindowApi.Exists((IntPtr)i.GetProperty("hwnd").GetInt64()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return 0;
        }
    }

    /// <summary>放回所有藏起的窗口。没响应的程序隔一会儿再试，最多三轮。</summary>
    /// <param name="takenOver">新的 TaskRoom 已经在运行：遗留的窗口它启动时放回过了，现在记录里的是它自己藏的，不能动。急救时不查。</param>
    private static int RestoreAll(WindowHider hider, OperationLog log, string reason, out int left, Func<bool>? takenOver = null)
    {
        int shown = 0;
        left = 0;
        for (int round = 0; round < 3; round++)
        {
            if (takenOver?.Invoke() == true)
            {
                log.Write($"watchdog: {reason}, a new TaskRoom is running, windows left to it");
                left = 0;
                break;
            }
            IReadOnlyList<WindowOpResult> results;
            try
            {
                results = hider.ShowAll();
            }
            catch (HiddenStoreUnreadableException)
            {
                log.Write($"watchdog: {reason}, hidden store unreadable");
                left = -1;
                Message(T("隐藏记录无法读取，可能有窗口没能放回。请把数据文件夹里的 hidden-windows.json 发给开发者排查。"), MB_ICONERROR);
                return shown;
            }
            catch (TimeoutException)
            {
                // TaskRoom 刚被结束时可能还拿着记录文件的锁（系统会释放它），稍等再试。
                Thread.Sleep(500);
                continue;
            }
            shown += results.Count(r => r.Success && r.Owner == IntPtr.Zero && WindowApi.IsVisible(r.Handle));
            left = results.Count(r => !r.Success && r.Owner == IntPtr.Zero);
            if (left == 0) break;
            Thread.Sleep(1500);
        }
        if (shown > 0 || left > 0) log.Write($"watchdog: {reason}, restored={shown} left={left}");
        return shown;
    }

    private const uint MB_ICONERROR = 0x10, MB_ICONWARNING = 0x30, MB_ICONINFORMATION = 0x40;
    private const uint MB_SETFOREGROUND = 0x10000, MB_TOPMOST = 0x40000;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private static void Message(string text, uint icon) =>
        MessageBoxW(IntPtr.Zero, text, T("TaskRoom Free 看护进程"), icon | MB_SETFOREGROUND | MB_TOPMOST);
}
