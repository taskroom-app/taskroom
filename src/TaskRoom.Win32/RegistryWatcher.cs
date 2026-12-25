using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace TaskRoom.Win32;

/// <summary>
/// 当前用户注册表里某个键（含子键）有变化时通知。用来发现用户自己用 Win+Ctrl+←/→ 或任务视图切换、新建、改名了桌面：
/// Windows 会把当前桌面和桌面列表写在这里。只读。
/// </summary>
public sealed class RegistryWatcher : IDisposable
{
    public const string VirtualDesktopsKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

    private readonly ManualResetEvent _stop = new(false);
    private readonly RegistryKey _key;

    /// <param name="changed">在后台线程上调用；短时间内的多次变化合并成一次。</param>
    private RegistryWatcher(RegistryKey key, Action changed)
    {
        _key = key;
        new Thread(() => Loop(changed)) { IsBackground = true, Name = "TaskRoom.RegistryWatcher" }.Start();
    }

    /// <summary>键不存在或打不开时返回 null。</summary>
    public static RegistryWatcher? TryStart(string subKey, Action changed)
    {
        try
        {
            return Registry.CurrentUser.OpenSubKey(subKey) is { } key ? new RegistryWatcher(key, changed) : null;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    private void Loop(Action changed)
    {
        const uint NAME = 1, LAST_SET = 4;
        using var signal = new AutoResetEvent(false);
        try
        {
            while (true)
            {
                if (RegNotifyChangeKeyValue(_key.Handle, true, NAME | LAST_SET, signal.SafeWaitHandle, true) != 0) return;
                if (WaitHandle.WaitAny([_stop, signal]) == 0) return;
                if (_stop.WaitOne(60)) return; // 一次切换会连着写好几个值，等写完
                changed();
            }
        }
        catch (ObjectDisposedException)
        {
            // 正在退出。
        }
    }

    public void Dispose()
    {
        _stop.Set();
        _key.Dispose();
    }

    [DllImport("advapi32.dll")]
    private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, [MarshalAs(UnmanagedType.Bool)] bool watchSubtree, uint filter, SafeWaitHandle signal, [MarshalAs(UnmanagedType.Bool)] bool asynchronous);
}
