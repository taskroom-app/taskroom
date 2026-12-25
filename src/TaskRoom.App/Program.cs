using System.Windows;
using System.Windows.Threading;
using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

internal static class Program
{
    private static AppController? _controller;
    private static OperationLog? _log;
    private static WindowHider? _hider;

    [STAThread]
    private static int Main(string[] args)
    {
        string dataDir = DataDir.Resolve();
        // 只允许运行一个：两个实例同时藏窗口会互相打架。（测试用的数据目录各算一个。）
        using var single = new Mutex(true, AppInstance.MutexName(dataDir), out bool first);
        if (!first)
        {
            if (args.Length > 0) return 0; // 开机自动启动时已经有一个了，不用打扰
            // 又点了一次图标：让正在运行的那个列出全部桌面。现在能拿到键盘焦点的是这个进程，先把这个权利让出去。
            AllowSetForegroundWindow(-1);
            UseSettingsIn(dataDir);
            try
            {
                if (ControlPipe.Send(dataDir, ["activate"], TimeSpan.FromSeconds(4)) is { Code: 0 }) return 0;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
            }
            if (Win32WindowHost.TestQuiet) return 1;
            System.Windows.MessageBox.Show(
                T("TaskRoom Free 已经在运行，但现在没有回应。过几秒再点一次试试。\n\n它的图标在任务栏右下角的托盘里（可能收在 ^ 里面）。"),
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }

        Directory.CreateDirectory(dataDir);
        // 设置和桌面数据都还没有 = 第一次打开，要带着走一遍。没走完就退出的，下次接着带。
        if (!File.Exists(Settings.PathIn(dataDir)) && !File.Exists(Path.Combine(dataDir, ProjectStore.FileName)))
            new Settings { GuidePending = true }.Save(dataDir);
        UseSettingsIn(dataDir);
        _log = new OperationLog(dataDir);
        var store = new HiddenWindowStore(dataDir);
        _hider = new WindowHider(store, _log, TimeSpan.FromMilliseconds(1500));
        _log.Write("start");

        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        InstallCrashHandlers(app);

        // 启动时先检查上次的记录，有遗留的隐藏窗口就先全部放回。
        int recovered = 0;
        try
        {
            recovered = _hider.ShowAll().Count(r => r.Success && r.Owner == IntPtr.Zero && WindowApi.IsVisible(r.Handle));
            if (recovered > 0) _log.Write($"startup: recovered {recovered} windows");
        }
        catch (HiddenStoreUnreadableException e)
        {
            _log.Write($"startup: hidden store unreadable {e.InnerException?.Message}");
            System.Windows.MessageBox.Show(
                F($"上次的隐藏记录无法读取，可能有窗口没能放回：\n{store.FilePath}\n\n为了不丢窗口，TaskRoom Free 这次不会启动。请把这个文件发给开发者排查。"),
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            return 2;
        }

        bool atLogon = args.Contains(Autostart.Argument);
        // 完整版管的是同一批 Windows 桌面，还会抢快捷键，不能一起开。
        if (AppInstance.StoreVersionRunning(PackagesFolder))
        {
            _log.Write("start: the full version is running, not starting");
            if (!Win32WindowHost.TestQuiet && !atLogon)
                System.Windows.MessageBox.Show(
                    T("完整版 TaskRoom 正在运行，所以 TaskRoom Free 没有启动。两个一起开会抢快捷键。\n\nTaskRoom Free 有的功能，完整版都有。想改用 TaskRoom Free：先右键完整版的托盘图标，选「退出」，再打开它。"),
                    Product.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            return 4;
        }

        var host = new Win32WindowHost(_hider);
        if (CreateProjectSpace(dataDir, atLogon) is not var (ws, desktopApi))
        {
            if (!Win32WindowHost.TestQuiet)
                System.Windows.MessageBox.Show(
                    T("TaskRoom Free 还不支持这台电脑上的 Windows 版本，所以没有启动。你的窗口和桌面都没有动过。\n\n它靠 Windows 的虚拟桌面工作，Windows 更新后，有时它也要跟着更新。请到 github.com/taskroom-app/taskroom 看看有没有新版本。"),
                    Product.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return 3;
        }
        _controller = new AppController(dataDir, _log, _hider, host, ws, desktopApi);
        // 上次意外退出时收着的窗口放回原来的桌面，静音的程序恢复声音。
        recovered += _controller.PutEverythingBack("startup");
        var problems = _controller.RegisterHotkeys();
        if (ws.MigrationNote is { } note) problems.Add(note);
        // 看护进程在第一次收起、静音之前就要在运行。
        if (_controller.StartWatchdog() is { } wp) problems.Add(wp);
        if (_controller.StartControlServer() is { } cp) problems.Add(cp);
        _controller.StartWatching();
        // --resume：重启后不走欢迎，回到原来的桌面。
        if (args.Contains(AppController.ResumeArgument)) _controller.Resume(recovered, problems);
        else _controller.ShowWelcome(recovered, problems, atLogon);

        // 注销或关机时也先放回所有窗口。
        app.SessionEnding += (_, _) =>
        {
            _controller.PutEverythingBack("session-ending");
            _controller.SafeShowAll("session-ending");
        };

        app.Run();
        _controller.Dispose();
        _log.Write("stop");
        return 0;
    }

    /// <summary>仅供测试：TASKROOM_TEST_NO_DESKTOPS=1 时当作桌面接口对不上。</summary>
    private static bool NoDesktopsForTest => Environment.GetEnvironmentVariable("TASKROOM_TEST_NO_DESKTOPS") == "1";

    /// <summary>安装包的数据都在这里面。测试时用 TASKROOM_TEST_PACKAGES 换成别的文件夹。</summary>
    internal static string PackagesFolder => Environment.GetEnvironmentVariable("TASKROOM_TEST_PACKAGES") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");

    /// <summary>每个项目一个 Windows 虚拟桌面。桌面接口在这个系统版本上对不上时返回 null（不启动），什么都不动。</summary>
    /// <remarks>
    /// 从不改用藏窗口的做法（<see cref="Workspace"/>）：程序和它的记录被删掉以后，藏着的窗口就再也回不来了，守不住「不丢窗口」。
    /// </remarks>
    private static (DesktopSpace, VirtualDesktopApi)? CreateProjectSpace(string dataDir, bool atLogon)
    {
        try
        {
            // 刚登录时资源管理器可能还没准备好桌面接口，等它一会儿；不然会误以为接口对不上。
            var api = Patient.Get(() => NoDesktopsForTest ? throw new VirtualDesktopUnavailableException("test") : new VirtualDesktopApi(), e => e is VirtualDesktopUnavailableException or TimeoutException,
                patience: atLogon ? TimeSpan.FromSeconds(30) : TimeSpan.Zero, pause: TimeSpan.FromSeconds(1),
                waiting: e => _log!.Write($"mode: desktops not ready yet, waiting ({e.Message})"));
            var space = new DesktopSpace(new Win32DesktopHost(api) { Log = _log!.Write }, new ProjectStore(dataDir));
            _log!.Write($"mode: desktops ({api.Layout})");
            return (space, api);
        }
        catch (Exception e) when (e is VirtualDesktopUnavailableException or WorkspaceException or TimeoutException)
        {
            _log!.Write($"mode: desktops unavailable, not starting ({e.Message})");
            return null;
        }
    }

    /// <summary>出了没预料到的错误：先放回所有窗口，再告诉用户。</summary>
    private static void InstallCrashHandlers(System.Windows.Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Crash(e.Exception, canShowDialog: true);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception, canShowDialog: false);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _log?.Write($"unobserved task exception: {e.Exception.GetBaseException().Message}");
            e.SetObserved();
        };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int pid);

    private static int _crashing;

    private static void Crash(Exception? e, bool canShowDialog)
    {
        if (Interlocked.Exchange(ref _crashing, 1) == 1) return;
        _log?.Write($"crash: {e?.GetType().Name}: {e?.Message}\n{e?.StackTrace}");
        int n = 0;
        try
        {
            n = _hider?.ShowAll().Count(r => r.Success) ?? 0;
            _controller?.Unmute(); // 收起来的窗口在另一个桌面上，下次启动时放回
        }
        catch
        {
            // 放回失败也要继续退出；下次启动时会再试一次。
        }
        if (canShowDialog)
        {
            if (!Win32WindowHost.TestQuiet) System.Windows.MessageBox.Show(
                F($"TaskRoom Free 出错了，需要退出。\n\n已放回 {n} 个藏起的窗口。错误信息已写入日志。\n\n{e?.Message}"),
                Product.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            System.Windows.Application.Current?.Shutdown();
        }
    }
}
