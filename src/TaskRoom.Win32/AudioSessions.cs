using System.Runtime.InteropServices;

namespace TaskRoom.Win32;

/// <summary>某个程序在某个播放设备上的声音（音量合成器里的一行）。</summary>
public sealed class AudioSession
{
    private readonly ISimpleAudioVolume _volume;

    internal AudioSession(string id, string instance, uint pid, bool muted, ISimpleAudioVolume volume) =>
        (Id, Instance, Pid, Muted, _volume) = (id, instance, pid, muted, volume);

    /// <summary>同一个程序重开后也不变；Windows 按它记住音量和静音。</summary>
    public string Id { get; }
    /// <summary>这一次运行的声音，程序重开后会变。</summary>
    public string Instance { get; }
    public uint Pid { get; }
    public bool Muted { get; }

    /// <summary>静音或取消静音，返回是否成功。</summary>
    public bool SetMuted(bool muted)
    {
        var nobody = Guid.Empty;
        try { return _volume.SetMute(muted, ref nobody) >= 0; }
        catch (Exception e) when (AudioSessions.FromAudio(e)) { return false; }
    }
}

/// <summary>
/// 音量合成器（Windows 公开的 Core Audio 接口）。只在 MTA 线程上用（线程池就是）；没有声卡、音频服务没开时当作没有声音。
/// </summary>
public sealed class AudioSessions : IDisposable
{
    private readonly Dictionary<string, IAudioSessionManager2> _watched = new();
    private readonly NewSession _callback;

    /// <param name="appeared">有程序开始出声。在系统的线程上调用，要马上返回。</param>
    public AudioSessions(Action<AudioSession>? appeared = null) => _callback = new NewSession(appeared);

    /// <summary>所有播放设备上的声音。顺便开始留意新插上的设备。</summary>
    public IReadOnlyList<AudioSession> List()
    {
        var result = new List<AudioSession>();
        try
        {
            var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            if (devices.EnumAudioEndpoints(0 /* 播放 */, 1 /* 正在使用 */, out var all) < 0 || all.GetCount(out uint count) < 0) return result;
            var present = new HashSet<string>();
            for (uint i = 0; i < count; i++)
            {
                if (all.Item(i, out var device) < 0 || device.GetId(out string id) < 0) continue;
                present.Add(id);
                if (!_watched.TryGetValue(id, out var manager))
                {
                    var iid = typeof(IAudioSessionManager2).GUID;
                    if (device.Activate(ref iid, 23 /* 任何方式 */, IntPtr.Zero, out object o) < 0) continue;
                    manager = (IAudioSessionManager2)o;
                    if (_callback.Wanted) manager.RegisterSessionNotification(_callback);
                    _watched[id] = manager;
                }
                if (manager.GetSessionEnumerator(out var sessions) < 0 || sessions.GetCount(out int n) < 0) continue;
                for (int j = 0; j < n; j++)
                    if (sessions.GetSession(j, out var control) >= 0 && Read(control) is { } s) result.Add(s);
            }
            foreach (string gone in _watched.Keys.Where(k => !present.Contains(k)).ToList()) _watched.Remove(gone);
        }
        catch (Exception e) when (FromAudio(e))
        {
            // 声音服务在重启，或者设备刚拔掉。下次再看。
        }
        return result;
    }

    private static AudioSession? Read(object control)
    {
        try
        {
            var c = (IAudioSessionControl2)control;
            // 混在一起的声音（系统提示音）返回的不是 0，进程 ID 也是 0。
            if (c.GetProcessId(out uint pid) < 0 || pid == 0) return null;
            if (c.GetSessionIdentifier(out string id) < 0 || c.GetSessionInstanceIdentifier(out string instance) < 0) return null;
            var volume = (ISimpleAudioVolume)control;
            return volume.GetMute(out bool muted) < 0 ? null : new AudioSession(id, instance, pid, muted, volume);
        }
        catch (Exception e) when (FromAudio(e))
        {
            return null; // 程序刚好退出
        }
    }

    internal static bool FromAudio(Exception e) => e is COMException or InvalidCastException or UnauthorizedAccessException or ArgumentException or FileNotFoundException;

    public void Dispose()
    {
        foreach (var m in _watched.Values)
        {
            try { if (_callback.Wanted) m.UnregisterSessionNotification(_callback); }
            catch (Exception e) when (FromAudio(e)) { }
        }
        _watched.Clear();
    }

    [ComVisible(true)]
    private sealed class NewSession(Action<AudioSession>? appeared) : IAudioSessionNotification
    {
        public bool Wanted => appeared is not null;

        public int OnSessionCreated(object session)
        {
            // 系统要求在这里不能停留，换到别的线程上去做。
            Task.Run(() => { if (Read(session) is { } s) appeared?.Invoke(s); });
            return 0;
        }
    }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumerator;

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionManager2
{
    [PreserveSig] int GetAudioSessionControl(IntPtr session, int flags, out IntPtr control);
    [PreserveSig] int GetSimpleAudioVolume(IntPtr session, int flags, out IntPtr volume);
    [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    [PreserveSig] int RegisterSessionNotification(IAudioSessionNotification callback);
    [PreserveSig] int UnregisterSessionNotification(IAudioSessionNotification callback);
}

[ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionEnumerator
{
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
}

[ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionControl2
{
    [PreserveSig] int GetState(out int state);
    [PreserveSig] int GetDisplayName(out IntPtr name);
    [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
    [PreserveSig] int GetIconPath(out IntPtr path);
    [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
    [PreserveSig] int GetGroupingParam(out Guid group);
    [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
    [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
    [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
    [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
    [PreserveSig] int GetProcessId(out uint pid);
}

[ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISimpleAudioVolume
{
    [PreserveSig] int SetMasterVolume(float level, ref Guid context);
    [PreserveSig] int GetMasterVolume(out float level);
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
}

[ComImport, Guid("641DD20B-4D41-49CC-ABA3-174B9477BB08"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioSessionNotification
{
    [PreserveSig] int OnSessionCreated([MarshalAs(UnmanagedType.IUnknown)] object session);
}
