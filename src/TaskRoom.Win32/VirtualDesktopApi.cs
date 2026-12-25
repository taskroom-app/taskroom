using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskRoom.Win32;

/// <summary>这台电脑上的 Windows 虚拟桌面接口对不上（系统更新改了未公开接口），TaskRoom 不能在上面运行。</summary>
public sealed class VirtualDesktopUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Windows 11 虚拟桌面。挪别的程序的窗口、新建/删除/改名桌面只能用资源管理器未公开的接口
/// （定义来自 MScholtes/VirtualDesktop，MIT 许可；22H2/23H2 和 24H2 起各一种排法，见 <see cref="DesktopLayout"/>）；
/// 查询窗口在哪个桌面用公开的 IVirtualDesktopManager。
///
/// 安全：创建时先认出是哪种排法，再只读核对（桌面列表、当前桌面要和 Windows 自己在注册表里的记录一致），对不上就抛
/// <see cref="VirtualDesktopUnavailableException"/>，会改动桌面的方法一个都不调用。挪桌面不会隐藏或关闭任何窗口，最坏情况只是窗口留在原桌面。
///
/// 线程：这些接口没有注册跨套间代理，所以对象在一个常驻的 MTA 专用线程上创建，所有调用都排队到这个线程执行。
/// 资源管理器重启后旧对象会断开，调用失败时重新获取一次再试。
/// </summary>
public sealed class VirtualDesktopApi
{
    private Com? _com;
    private readonly System.Collections.Concurrent.BlockingCollection<Action> _queue = new();
    private readonly Thread _worker;

    public VirtualDesktopApi()
    {
        _worker = new Thread(() =>
        {
            foreach (var job in _queue.GetConsumingEnumerable()) job();
        }) { IsBackground = true, Name = "TaskRoom.VirtualDesktop" };
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
        try
        {
            Mta(() => { _com = Connect(); return 0; });
        }
        catch
        {
            _queue.CompleteAdding(); // 这个对象用不上了，让线程结束
            throw;
        }
    }

    public IReadOnlyList<Guid> Desktops() => Call(c => c.DesktopIds());
    public Guid Current() => Call(c => c.Internal.GetCurrentDesktop().GetId());

    /// <summary>认出来的排法，写日志用。</summary>
    public string Layout => Call(c => c.Layout);

    public Guid Create() => Call(c => c.Create().GetId());

    /// <summary>删除桌面。上面的窗口由 Windows 挪到 <paramref name="fallback"/>，不会关闭。</summary>
    public void Remove(Guid desktop, Guid fallback) => Call(c =>
    {
        c.Remove(c.Find(desktop), c.Find(fallback));
        return 0;
    });

    public void Switch(Guid desktop) => Call(c =>
    {
        c.Internal.SwitchDesktop(c.Find(desktop));
        return 0;
    });

    public string GetName(Guid desktop) => Call(c => HString.Take(c.Find(desktop).GetName()));

    public void SetName(Guid desktop, string name) => Call(c =>
    {
        IntPtr h = HString.Create(name);
        try { c.SetName(c.Find(desktop), h); }
        finally { HString.Delete(h); }
        return 0;
    });

    /// <summary>窗口所在的桌面（公开接口）。读不到（例如不是普通窗口）时返回 null。</summary>
    public Guid? DesktopOf(IntPtr hwnd) => Call(c =>
    {
        try
        {
            Guid g = c.Public.GetWindowDesktopId(hwnd);
            return g == Guid.Empty ? (Guid?)null : g;
        }
        catch (Exception e) when (FromWindows(e)) { return null; }
    });

    /// <summary>把任意程序的窗口挪到某个桌面。窗口没有对应的视图（不是任务栏上的普通窗口）时返回 false。</summary>
    public bool MoveWindow(IntPtr hwnd, Guid desktop) => Call(c =>
    {
        var view = c.ViewOf(hwnd);
        if (view is null) return false;
        c.Internal.MoveViewToDesktop(view, c.Find(desktop));
        return true;
    });

    /// <summary>TaskRoom 自己的窗口（提示、切换框）放到当前桌面。用公开接口，只对本进程的窗口有效。</summary>
    public void MoveOwnWindowToCurrent(IntPtr hwnd) => Call(c =>
    {
        Guid cur = c.Internal.GetCurrentDesktop().GetId();
        try { c.Public.MoveWindowToDesktop(hwnd, ref cur); }
        catch (Exception e) when (FromWindows(e)) { }
        return 0;
    });

    public bool IsPinned(IntPtr hwnd) => Call(c => c.ViewOf(hwnd) is { } v && c.Pinned.IsViewPinned(v));

    /// <summary>固定到所有桌面（或取消）。返回是否成功。</summary>
    public bool SetPinned(IntPtr hwnd, bool pinned) => Call(c =>
    {
        var v = c.ViewOf(hwnd);
        if (v is null) return false;
        bool now = c.Pinned.IsViewPinned(v);
        if (pinned && !now) c.Pinned.PinView(v);
        else if (!pinned && now) c.Pinned.UnpinView(v);
        return true;
    });

    // ---------------- 内部 ----------------

    private T Call<T>(Func<Com, T> f) => Mta(() =>
    {
        try
        {
            return f(_com!);
        }
        catch (COMException e) when (IsDisconnected(e.HResult))
        {
            _com = Connect(); // 资源管理器重启过
            return f(_com);
        }
        catch (Exception e) when (e is not COMException && FromWindows(e))
        {
            throw new COMException(e.Message, e.HResult); // 上面各处只认这一种
        }
    });

    /// <summary>Windows 返回的错误码。.NET 会把其中几个变成别的错误类型，例如「拒绝访问」是 UnauthorizedAccessException。</summary>
    private static bool FromWindows(Exception e) =>
        e is COMException or UnauthorizedAccessException or ArgumentException or NullReferenceException or NotImplementedException or IOException;

    private static bool IsDisconnected(int hr) =>
        hr is unchecked((int)0x80010108) /* RPC_E_DISCONNECTED */ or unchecked((int)0x800706BA) /* RPC_S_SERVER_UNAVAILABLE */
            or unchecked((int)0x800706BF) /* RPC_S_CALL_FAILED_DNE */;

    private T Mta<T>(Func<T> f)
    {
        if (Thread.CurrentThread == _worker) return f();
        T result = default!;
        Exception? error = null;
        var done = new ManualResetEventSlim(); // 不 Dispose：超时后任务可能还会 Set 它
        _queue.Add(() =>
        {
            try { result = f(); }
            catch (Exception e) { error = e; }
            finally { done.Set(); }
        });
        if (!done.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(Lang.T("Windows 桌面接口没有响应。"));
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result;
    }

    private static Com Connect()
    {
        int build = Environment.OSVersion.Version.Build;
        int? methods = ProxyMethods.Count(typeof(IVirtualDesktopManagerInternal).GUID);
        var layout = DesktopLayouts.Pick(build, methods);
        if (layout == DesktopLayout.Unknown) throw new VirtualDesktopUnavailableException(F($"还不认识这个 Windows 版本（{build}）的桌面接口。"));

        Com c;
        try
        {
            var shell = (IServiceProvider10)Activator.CreateInstance(Type.GetTypeFromCLSID(Guids.ImmersiveShell, throwOnError: true)!)!;
            var s1 = Guids.VirtualDesktopManagerInternal; var i1 = typeof(IVirtualDesktopManagerInternal).GUID;
            var s2 = typeof(IApplicationViewCollection).GUID; var i2 = s2;
            var s3 = Guids.VirtualDesktopPinnedApps; var i3 = typeof(IVirtualDesktopPinnedApps).GUID;
            var manager = (IVirtualDesktopManagerInternal)shell.QueryService(ref s1, ref i1);
            c = new Com($"{layout}, build {build}, {methods?.ToString() ?? "?"} methods", manager,
                layout == DesktopLayout.Win11_22H2 ? (IVirtualDesktopManagerInternal22H2)manager : null,
                layout == DesktopLayout.Win11_24H2 ? (IVirtualDesktopManagerInternal24H2)manager : null,
                (IApplicationViewCollection)shell.QueryService(ref s2, ref i2),
                (IVirtualDesktopPinnedApps)shell.QueryService(ref s3, ref i3),
                (IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(Guids.VirtualDesktopManager, throwOnError: true)!)!);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or TypeLoadException)
        {
            throw new VirtualDesktopUnavailableException(F($"拿不到 Windows 桌面接口（0x{e.HResult:X8}）。"), e);
        }

        // 只读核对：接口布局对不上时，这里读出的数会和 Windows 自己的记录不一致。
        try
        {
            int count = c.Internal.GetCount();
            var ids = c.DesktopIds();
            Guid cur = c.Internal.GetCurrentDesktop().GetId();
            if (count != ids.Count || count < 1 || !ids.Contains(cur))
                throw new VirtualDesktopUnavailableException(F($"桌面接口读出的数据自相矛盾（数量 {count}，列表 {ids.Count}）。"));
            var reg = RegistryDesktops();
            if (reg.Count > 0 && !reg.SequenceEqual(ids))
                throw new VirtualDesktopUnavailableException(T("桌面接口读出的桌面列表和 Windows 的记录对不上。"));
            if (RegistryCurrent() is { } rc && rc != cur)
                throw new VirtualDesktopUnavailableException(T("桌面接口读出的当前桌面和 Windows 的记录对不上。"));
        }
        catch (Exception e) when (e is COMException or InvalidCastException or AccessViolationException)
        {
            throw new VirtualDesktopUnavailableException(F($"桌面接口核对失败（0x{e.HResult:X8}）。"), e);
        }
        return c;
    }

    private const string RegKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

    private static List<Guid> RegistryDesktops()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RegKey);
        var list = new List<Guid>();
        if (k?.GetValue("VirtualDesktopIDs") is byte[] b)
            for (int i = 0; i + 16 <= b.Length; i += 16) list.Add(new Guid(b.AsSpan(i, 16)));
        return list;
    }

    private static Guid? RegistryCurrent()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RegKey);
        return k?.GetValue("CurrentVirtualDesktop") is byte[] { Length: 16 } b ? new Guid(b) : null;
    }

    /// <param name="Internal">两种排法都一样的那几个方法。其余的只能通过下面的 Create、Remove、Find、SetName 调用。</param>
    private sealed record Com(string Layout, IVirtualDesktopManagerInternal Internal, IVirtualDesktopManagerInternal22H2? Old, IVirtualDesktopManagerInternal24H2? New, IApplicationViewCollection Views, IVirtualDesktopPinnedApps Pinned, IVirtualDesktopManager Public)
    {
        public List<Guid> DesktopIds()
        {
            Internal.GetDesktops(out var arr);
            arr.GetCount(out int n);
            var list = new List<Guid>(n);
            var iid = typeof(IVirtualDesktop).GUID;
            for (int i = 0; i < n; i++)
            {
                arr.GetAt(i, ref iid, out object o);
                list.Add(((IVirtualDesktop)o).GetId());
            }
            return list;
        }

        public IVirtualDesktop Create() => Old is not null ? Old.CreateDesktop() : New!.CreateDesktop();

        public void Remove(IVirtualDesktop desktop, IVirtualDesktop fallback)
        {
            if (Old is not null) Old.RemoveDesktop(desktop, fallback);
            else New!.RemoveDesktop(desktop, fallback);
        }

        public void SetName(IVirtualDesktop desktop, IntPtr name)
        {
            if (Old is not null) Old.SetDesktopName(desktop, name);
            else New!.SetDesktopName(desktop, name);
        }

        public IVirtualDesktop Find(Guid id)
        {
            try { return Old is not null ? Old.FindDesktop(ref id) : New!.FindDesktop(ref id); }
            catch (Exception e) when (FromWindows(e)) { throw new InvalidOperationException(T("这个桌面已经不存在了。"), e); }
        }

        public IApplicationView? ViewOf(IntPtr hwnd)
        {
            try { return Views.GetViewForHwnd(hwnd, out var v) == 0 ? v : null; }
            catch (Exception e) when (FromWindows(e)) { return null; }
        }
    }

    private static class Guids
    {
        public static readonly Guid ImmersiveShell = new("C2F03A33-21F5-47FA-B4BB-156362A2F239");
        public static readonly Guid VirtualDesktopManagerInternal = new("C5E0CDCA-7B6E-41B2-9FC4-D93975CC467B");
        public static readonly Guid VirtualDesktopManager = new("AA509086-5CA9-4C25-8F95-589D3C07B48A");
        public static readonly Guid VirtualDesktopPinnedApps = new("B5A399E7-1C87-46B8-88E9-FC5747B171BD");
    }

    internal static class HString
    {
        [DllImport("combase.dll")] private static extern int WindowsCreateString([MarshalAs(UnmanagedType.LPWStr)] string s, int len, out IntPtr h);
        [DllImport("combase.dll")] private static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out int len);

        public static IntPtr Create(string s)
        {
            Marshal.ThrowExceptionForHR(WindowsCreateString(s, s.Length, out var h));
            return h;
        }

        public static void Delete(IntPtr h)
        {
            if (h != IntPtr.Zero) WindowsDeleteString(h);
        }

        public static string Take(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            try
            {
                IntPtr p = WindowsGetStringRawBuffer(h, out int len);
                return p == IntPtr.Zero ? "" : Marshal.PtrToStringUni(p, len);
            }
            finally { WindowsDeleteString(h); }
        }
    }

    // ---- 接口声明（顺序就是虚表顺序，不能改） ----

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    private interface IServiceProvider10
    {
        [return: MarshalAs(UnmanagedType.IUnknown)] object QueryService(ref Guid service, ref Guid riid);
    }

    // 真实接口继承 IInspectable，但只当作不透明指针传递，不调用它的方法；.NET 不支持按 IInspectable 封送。
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("372E1D3B-38D3-42E4-A15B-8AB2B178F513")]
    private interface IApplicationView { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("92CA9DCD-5622-4BBA-A805-5E9F541BD8C9")]
    private interface IObjectArray
    {
        void GetCount(out int count);
        void GetAt(int index, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object obj);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("1841C6D7-4F9D-42C0-AF41-8747538F10E5")]
    private interface IApplicationViewCollection
    {
        [PreserveSig] int GetViews(out IObjectArray array);
        [PreserveSig] int GetViewsByZOrder(out IObjectArray array);
        [PreserveSig] int GetViewsByAppUserModelId([MarshalAs(UnmanagedType.LPWStr)] string id, out IObjectArray array);
        [PreserveSig] int GetViewForHwnd(IntPtr hwnd, out IApplicationView view);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("3F07F4BE-B107-441A-AF0F-39D82529072C")]
    private interface IVirtualDesktop
    {
        bool IsViewVisible(IApplicationView view);
        Guid GetId();
        IntPtr GetName(); // HSTRING
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("53F5CA0B-158F-4124-900C-057158060B27")]
    private interface IVirtualDesktopManagerInternal // 只写到两种排法分开的地方为止
    {
        int GetCount();
        void MoveViewToDesktop(IApplicationView view, IVirtualDesktop desktop);
        bool CanViewMoveDesktops(IApplicationView view);
        IVirtualDesktop GetCurrentDesktop();
        void GetDesktops(out IObjectArray desktops);
        [PreserveSig] int GetAdjacentDesktop(IVirtualDesktop from, int direction, out IVirtualDesktop desktop);
        void SwitchDesktop(IVirtualDesktop desktop);
    }

    // 下面两个的编号和上面的一样，前 7 个方法用上面的声明调用，这里只占位置。
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("53F5CA0B-158F-4124-900C-057158060B27")]
    private interface IVirtualDesktopManagerInternal22H2
    {
        void Same0(); void Same1(); void Same2(); void Same3(); void Same4(); void Same5(); void Same6();
        IVirtualDesktop CreateDesktop();
        void MoveDesktop(IVirtualDesktop desktop, int nIndex);
        void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
        IVirtualDesktop FindDesktop(ref Guid desktopId);
        void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray unknown1, out IObjectArray unknown2);
        void SetDesktopName(IVirtualDesktop desktop, IntPtr name); // HSTRING
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("53F5CA0B-158F-4124-900C-057158060B27")]
    private interface IVirtualDesktopManagerInternal24H2
    {
        void Same0(); void Same1(); void Same2(); void Same3(); void Same4(); void Same5(); void Same6();
        void SwitchDesktopAndMoveForegroundView(IVirtualDesktop desktop);
        IVirtualDesktop CreateDesktop();
        void MoveDesktop(IVirtualDesktop desktop, int nIndex);
        void RemoveDesktop(IVirtualDesktop desktop, IVirtualDesktop fallback);
        IVirtualDesktop FindDesktop(ref Guid desktopId);
        void GetDesktopSwitchIncludeExcludeViews(IVirtualDesktop desktop, out IObjectArray unknown1, out IObjectArray unknown2);
        void SetDesktopName(IVirtualDesktop desktop, IntPtr name); // HSTRING
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("4CE81583-1E4C-4632-A621-07A53543148F")]
    private interface IVirtualDesktopPinnedApps
    {
        bool IsAppIdPinned([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void PinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        void UnpinAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);
        bool IsViewPinned(IApplicationView view);
        void PinView(IApplicationView view);
        void UnpinView(IApplicationView view);
    }

    // 公开接口（shobjidl_core.h）。
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    private interface IVirtualDesktopManager
    {
        bool IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow);
        Guid GetWindowDesktopId(IntPtr topLevelWindow);
        void MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
    }
}
