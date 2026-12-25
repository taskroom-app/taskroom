using System.Text;
using TaskRoom.Win32;

// taskroomctl：在命令行或脚本（例如 AutoHotkey）里控制正在运行的 TaskRoom。
// 退出码：0 成功，1 部分完成，2 用法错误，3 做不到，4 TaskRoom 没有运行。

Console.OutputEncoding = Encoding.UTF8;
string dataDir = DataDir.Resolve();

try
{
    var resp = ControlPipe.Send(dataDir, args, TimeSpan.FromSeconds(30));
    if (resp is not null)
    {
        (resp.Code == 0 ? Console.Out : Console.Error).WriteLine(resp.Text);
        return resp.Code;
    }
}
catch (TimeoutException e)
{
    Console.Error.WriteLine(e.Message);
    return 3;
}
catch (IOException e)
{
    Console.Error.WriteLine("和 TaskRoom Free 的连接断了：" + e.Message);
    return 3;
}

// TaskRoom 没在运行。急救不需要它：直接按记录放回窗口。
if (args.Length > 0 && args[0].Equals("rescue", StringComparison.OrdinalIgnoreCase))
{
    var hider = new WindowHider(new HiddenWindowStore(dataDir), new OperationLog(dataDir), TimeSpan.FromMilliseconds(2000));
    try
    {
        var results = hider.ShowAll();
        int shown = results.Count(r => r.Success && r.Owner == IntPtr.Zero && WindowApi.IsVisible(r.Handle));
        int left = results.Count(r => !r.Success && r.Owner == IntPtr.Zero);
        Console.WriteLine(shown == 0 && left == 0 ? "没有藏起的窗口。" : $"已放回 {shown} 个窗口。");
        if (left > 0) Console.Error.WriteLine($"还有 {left} 个没能放回（程序可能没响应），稍后再试一次。");
        return left == 0 ? 0 : 1;
    }
    catch (HiddenStoreUnreadableException)
    {
        Console.Error.WriteLine($"隐藏记录无法读取：{Path.Combine(dataDir, HiddenWindowStore.FileName)}");
        return 3;
    }
}

Console.Error.WriteLine("TaskRoom Free 没有在运行。先打开 TaskRoomFree.exe。");
Console.Error.WriteLine("（不用启动也能急救：taskroomctl rescue）");
return 4;
