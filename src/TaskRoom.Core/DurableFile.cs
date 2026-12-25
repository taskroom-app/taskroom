namespace TaskRoom.Core;

/// <summary>
/// 存一个小文件，断电也不会坏：先写到旁边的临时文件，等数据真的进了硬盘，再一下子换掉旧的。
/// 任何时候断电，留下的要么是完整的旧文件，要么是完整的新文件。
/// （不等的话，换上去的可能是一份全是 0 的空文件，旧的也没了。）
/// </summary>
public static class DurableFile
{
    /// <summary>写不进去时照常抛 IOException 或 UnauthorizedAccessException，旧文件不动。</summary>
    public static void WriteText(string path, string text)
    {
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            fs.Write(System.Text.Encoding.UTF8.GetBytes(text));
            fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
    }
}
