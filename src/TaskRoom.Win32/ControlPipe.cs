using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace TaskRoom.Win32;

/// <summary>
/// 本机控制通道：taskroomctl 通过命名管道把命令发给正在运行的 TaskRoom。
/// 只有当前用户能连接，拒绝网络连接；一条连接只处理一条命令。
/// </summary>
public static class ControlPipe
{
    public sealed record Request(string[] Args);
    public sealed record Response(int Code, string Text);

    /// <summary>管道名包含用户 SID 和数据目录的哈希：不同用户、不同数据目录的实例互不干扰。</summary>
    public static string NameFor(string dataDir)
    {
        string sid = WindowsIdentity.GetCurrent().User?.Value ?? "";
        string full = Path.GetFullPath(dataDir).TrimEnd('\\').ToLowerInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sid + "|" + full));
        return "TaskRoom.Control." + Convert.ToHexString(hash, 0, 8);
    }

    public static NamedPipeServerStream CreateServer(string name)
    {
        var security = new PipeSecurity();
        var me = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, System.Security.AccessControl.AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Deny));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security); // 权限表本身就只允许当前用户
    }

    public static Request? ReadRequest(Stream s) => ReadLine<Request>(s);
    public static void Write<T>(Stream s, T value)
    {
        s.Write(ToLine(value));
        s.Flush();
    }

    private static byte[] ToLine<T>(T value) => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value) + "\n");

    private static T? ReadLine<T>(Stream s)
    {
        var buf = new MemoryStream();
        while (buf.Length < 1 << 20)
        {
            int b = s.ReadByte();
            if (b is -1 or '\n') break;
            buf.WriteByte((byte)b);
        }
        return buf.Length == 0 ? default : JsonSerializer.Deserialize<T>(buf.ToArray());
    }

    /// <summary>客户端：发一条命令，等待结果。TaskRoom 没在运行时返回 null，超过时间没有回应就抛出 <see cref="TimeoutException"/>。</summary>
    public static Response? Send(string dataDir, string[] args, TimeSpan timeout)
    {
        // 要用异步方式打开，才能在写到一半时取消：TaskRoom 整个冻结时没人读管道，写入会一直等下去。
        using var client = new NamedPipeClientStream(".", NameFor(dataDir), PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        try
        {
            client.Connect(1000);
        }
        catch (TimeoutException)
        {
            return null;
        }
        using var limit = new CancellationTokenSource(timeout);
        try
        {
            return Exchange(client, new Request(args), limit.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException("TaskRoom Free 没有在规定时间内回应。");
        }
    }

    private static async Task<Response?> Exchange(Stream s, Request request, CancellationToken limit)
    {
        await s.WriteAsync(ToLine(request), limit).ConfigureAwait(false);
        var all = new MemoryStream();
        var part = new byte[4096];
        while (all.Length < 1 << 20)
        {
            int n = await s.ReadAsync(part, limit).ConfigureAwait(false);
            if (n == 0) break;
            all.Write(part, 0, n);
            if (part[n - 1] == '\n') break; // 一条连接只有一行回应
        }
        return all.Length == 0 ? null : JsonSerializer.Deserialize<Response>(all.ToArray());
    }
}
