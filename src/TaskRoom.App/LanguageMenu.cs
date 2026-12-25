using System.Drawing;
using Forms = System.Windows.Forms;

namespace TaskRoom.App;

/// <summary>托盘菜单里的「Languages」：点开就是各种语言，不用进设置里找。</summary>
internal sealed class LanguageMenu
{
    public Forms.ToolStripMenuItem Item { get; } = new();

    /// <param name="font">菜单本来的字体。</param>
    /// <param name="pick">选了一种：en、zh……空 = 跟着 Windows。</param>
    public LanguageMenu(Font font, Action<string> pick)
    {
        Item.Font = new Font(font, FontStyle.Bold);
        foreach (var (code, name) in Lang.All.Select(l => (l.Code, l.Name)).Prepend(("", "")))
        {
            var item = new Forms.ToolStripMenuItem(name) { Tag = code, Font = font }; // 不写字体会跟着上一级一起加粗
            item.Click += (_, _) => pick(code);
            Item.DropDownItems.Add(item);
        }
        Relabel();
    }

    /// <summary>界面语言变了。始终带着英语的 Languages：选错成看不懂的语言，也找得到地方换回来。</summary>
    public void Relabel()
    {
        Item.Text = Current == "en" ? "Languages" : $"{T("语言")} (Languages)";
        Item.DropDownItems[0].Text = T("自动");
    }

    /// <summary>给正在用的打勾。wanted 是 settings.json 里的 language；空的或不认识的，就是跟着 Windows。</summary>
    public void Check(string? wanted)
    {
        string code = Known(wanted) ?? "";
        foreach (Forms.ToolStripMenuItem item in Item.DropDownItems) item.Checked = (string)item.Tag! == code;
    }
}
