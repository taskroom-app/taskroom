using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TaskRoom.Win32;

/// <summary>
/// 数一个 COM 接口有几个方法。跨进程调用要靠系统自带的代理 DLL，它的表里写着每个接口的方法个数（rpcproxy.h 里公开的结构，
/// 用 DLL 导出的 GetProxyDllInfo 取得）。只读自己进程里的内存，不碰资源管理器；读到哪里不对就当作读不到，不会崩。
/// </summary>
internal static class ProxyMethods
{
    /// <returns>不算 IUnknown 那三个；读不到时为 null。</returns>
    public static int? Count(Guid iid)
    {
        if (IntPtr.Size != 8 || CoGetPSClsid(iid, out var clsid) != 0) return null;
        using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Classes\CLSID\{clsid:B}\InProcServer32");
        if (key?.GetValue("") is not string path) return null;
        path = Path.Combine(Environment.SystemDirectory, path);
        if (!string.Equals(Path.GetDirectoryName(path), Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase)) return null; // 只认系统自带的
        if (!NativeLibrary.TryLoad(path, out var dll) || !NativeLibrary.TryGetExport(dll, "GetProxyDllInfo", out var get)) return null;
        Marshal.GetDelegateForFunctionPointer<GetProxyDllInfo>(get)(out var files, out _);

        // ProxyFileInfo { 代理表; 存根表; 名字表; 委托表; 查找函数; ushort 接口个数; … }
        for (int f = 0; f < 4096 && Read(files + f * 8) is { } file && file != 0; f++)
        {
            if (Read(file + 8) is not { } stubs || Read(file + 40) is not { } size) return null;
            for (int i = 0; i < (ushort)size; i++)
            {
                // 存根前面的 CInterfaceStubHeader { 接口编号的地址; 服务信息; uint 方法个数; 函数表 }
                if (Read(stubs + i * 8) is not { } stub || stub == 0 || Read(stub) is not { } id || id == 0) continue;
                if (!ReadProcessMemory(-1, id, out Guid g, 16, 0) || g != iid) continue;
                return Read(stub + 16) is { } n && (uint)n is > 3 and < 1000 ? (int)(uint)n - 3 : null;
            }
        }
        return null;
    }

    private static nint? Read(nint address) => ReadProcessMemory(-1, address, out nint value, 8, 0) ? value : null;

    private delegate void GetProxyDllInfo(out nint files, out nint clsid);

    [DllImport("ole32.dll")] private static extern int CoGetPSClsid(in Guid iid, out Guid clsid);
    // 读自己的内存也用它：地址不对时返回 false，直接读会让整个程序崩掉。
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint address, out nint value, nint size, nint read);
    [DllImport("kernel32.dll")] private static extern bool ReadProcessMemory(nint process, nint address, out Guid value, nint size, nint read);
}
