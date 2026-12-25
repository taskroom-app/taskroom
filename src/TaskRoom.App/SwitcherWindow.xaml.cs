using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TaskRoom.Core;

namespace TaskRoom.App;

/// <summary>切换框要做的事，由 AppController 实现。返回字符串的方法：null 表示成功，否则是要显示给用户的错误。</summary>
internal interface ISwitcherActions
{
    IReadOnlyList<ProjectView> ListProjects();
    void Switch(string projectId);
    void CreateAndSwitch(string name);
    void MoveForegroundWindow(string? projectId, string? newProjectName);
    string? Rename(string projectId, string newName);
    string? SetNote(string projectId, string note);
    string? Delete(string projectId, out int movedWindows);
    /// <summary>切换前台窗口所属程序的「所有项目都显示」，返回给用户看的结果。</summary>
    string ToggleAlwaysVisible(string exe);
    /// <summary>打开切换框之前用户在用的窗口。</summary>
    WindowKey? ForegroundAtOpen { get; }
    /// <summary>项目的编号（从 1 开始），和角标、数字快捷键一致；0 = 不知道。</summary>
    int NumberOf(string projectId);
    void OpenSettings();
    /// <summary>项目是 Windows 桌面（挪窗口 = 挪到那个桌面），还是藏窗口。</summary>
    bool UsesDesktops { get; }
    /// <summary>当前项目里可见的窗口，用来挑选后归到别的项目。</summary>
    IReadOnlyList<ManagedWindow> CurrentProjectWindows();
    /// <summary>把挑好的窗口归到 projectId；它为 null 时按 newName 新建。成功时 message 是给用户看的结果。</summary>
    string? MoveWindows(IReadOnlyList<WindowKey> keys, string? projectId, string? newName, out string message);
}

/// <summary>打开切换框之前，用户正在用的窗口。</summary>
internal sealed record ForegroundInfo(string Description, string Exe, string ExeDisplay, bool AlwaysVisible);

/// <summary>底部的一条按键说明。</summary>
public sealed record KeyHint(string Key, string What);

/// <summary>切换框：一个输入框加一个项目列表，全部操作都能用键盘完成。底部显示最常用的按键，F1 展开全部。</summary>
public partial class SwitcherWindow : Window
{
    public sealed class Item
    {
        public required string Title { get; init; }
        /// <summary>行首小方块里的字：项目编号、勾、加号。null = 不显示方块。</summary>
        public string? Chip { get; init; }
        public string Info { get; init; } = "";
        public string Note { get; init; } = "";
        public ProjectView? Project { get; init; }
        public string? CreateName { get; init; }
        public ManagedWindow? Window { get; init; }
    }

    /// <summary>PickWindows：勾选当前项目的窗口；PickTarget：给勾好的窗口选（或新建）项目。</summary>
    private enum EditMode { None, Rename, Note, PickWindows, PickTarget }

    private ISwitcherActions? _actions;
    private IReadOnlyList<ProjectView> _projects = [];
    private ForegroundInfo? _fg;
    private string _rescueKey = "";
    private IReadOnlyList<KeyHint> _shortcuts = [];
    private bool _allKeys;
    private readonly Look _look;
    private EditMode _mode;
    private ProjectView? _editing;
    private string? _pendingDeleteId;
    private IReadOnlyList<ManagedWindow> _windows = [];
    private readonly HashSet<WindowKey> _checked = new();
    private string _pickFilter = "";

    public SwitcherWindow()
    {
        InitializeComponent();
        _look = new Look(this, clickThrough: false);
        Input.TextChanged += (_, _) => OnInputChanged();
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Close();
        List.PreviewMouseLeftButtonUp += OnItemClick;
        // Alt+F4 之类的真正关闭会让窗口无法再次打开，改成隐藏。
        Closing += (_, e) =>
        {
            if (AllowRealClose) return;
            e.Cancel = true;
            Hide();
        };
    }

    /// <summary>退出程序时设为 true，允许窗口真正关闭。</summary>
    internal bool AllowRealClose { get; set; }

    internal void Open(ISwitcherActions actions, ForegroundInfo? foreground, string rescueKey, IReadOnlyList<KeyHint>? shortcuts = null)
    {
        _actions = actions;
        _fg = foreground;
        _rescueKey = rescueKey;
        _shortcuts = shortcuts ?? [];
        _allKeys = false;
        _mode = EditMode.None;
        _editing = null;
        _pendingDeleteId = null;
        _checked.Clear();
        ClearMessage();
        Reload();
        Input.Text = "";
        OnInputChanged();

        var work = SystemParameters.WorkArea;
        Left = work.Left + (work.Width - Width) / 2;
        Top = work.Top + work.Height * 0.18;
        if (Win32WindowHost.TestQuiet)
        {
            Left = Top = -20000; // 后台测试时放在屏幕外，也不抢焦点
            ShowActivated = false;
            _look.Reveal(Show);
            return;
        }
        _look.Reveal(() =>
        {
            Show();
            DesktopFollow.Bring(this);
            TakeFocus(); // 还没露出来就先接住键盘，马上打字也不会丢
        }, revealed: () =>
        {
            if (IsVisible && !IsActive) TakeFocus();
        });
    }

    private void TakeFocus()
    {
        Activate();
        Input.Focus();
        Keyboard.Focus(Input);
    }

    public new void Close() => Hide(); // 复用同一个窗口，打开更快

    private void Reload()
    {
        _projects = _actions!.ListProjects();
        var current = _projects.FirstOrDefault(p => p.IsCurrent);
        CurrentText.Text = current is null ? "" : F($"当前：{current.Name}");
    }

    private void OnInputChanged()
    {
        Placeholder.Text = _mode switch
        {
            EditMode.PickWindows => T("输入文字筛选窗口（按标题或程序名）"),
            EditMode.PickTarget => T("输入新桌面名，或选下面已有的桌面"),
            _ => T("搜索或新建桌面"),
        };
        Placeholder.Visibility = Input.Text.Length == 0 && _mode is EditMode.None or EditMode.PickWindows or EditMode.PickTarget
            ? Visibility.Visible : Visibility.Collapsed;
        _pendingDeleteId = null;
        if (_mode == EditMode.PickWindows)
        {
            ShowWindowItems(keepIndex: false);
            return;
        }
        if (_mode is EditMode.Rename or EditMode.Note)
        {
            UpdateHints();
            return;
        }

        string q = Input.Text.Trim();
        // 给窗口选项目时，当前项目不用列出来（窗口本来就在这里）。
        var source = _mode == EditMode.PickTarget ? _projects.Where(p => !p.IsCurrent).ToList() : _projects;
        var items = Workspace.Filter(source, q).Select(ToItem).ToList();
        bool exact = _projects.Any(p => p.Name.Equals(q, StringComparison.OrdinalIgnoreCase));
        if (q.Length > 0 && !exact)
            items.Add(new Item { Chip = "+", Title = F($"新建桌面「{q}」"), Info = "Enter", CreateName = q });

        List.ItemsSource = items;
        // 输入了内容时选中第一个匹配项；没输入时选中「上一个项目」（第二个），方便来回切换。
        List.SelectedIndex = items.Count == 0 ? -1 : (q.Length == 0 && items.Count > 1 && _mode == EditMode.None ? 1 : 0);
        if (List.SelectedItem is not null) List.ScrollIntoView(List.SelectedItem);
        UpdateHints();
    }

    private Item ToItem(ProjectView p)
    {
        int number = _actions!.NumberOf(p.Id);
        return new Item
        {
            Chip = number > 0 ? number.ToString() : "",
            Title = p.Name,
            Note = p.Note,
            Project = p,
            Info = (p.IsCurrent ? T("当前 · ") : "") + (p.WindowCount == 0 ? T("没有窗口") : F($"{p.WindowCount} 个窗口")),
        };
    }

    private void MoveSelection(int by)
    {
        if (List.Items.Count == 0) return;
        List.SelectedIndex = Math.Clamp(List.SelectedIndex + by, 0, List.Items.Count - 1);
        List.ScrollIntoView(List.SelectedItem);
    }

    // ---------------- 挑窗口归为项目 ----------------

    private void StartPick()
    {
        _windows = _actions!.CurrentProjectWindows();
        if (_windows.Count == 0)
        {
            ShowMessage(T("当前桌面里没有可以挑的窗口。"), error: true);
            return;
        }
        _mode = EditMode.PickWindows;
        _checked.IntersectWith(_windows.Select(w => w.Key));
        ClearMessage();
        Input.Text = _pickFilter = "";
        OnInputChanged();
    }

    private void ShowWindowItems(bool keepIndex)
    {
        int old = List.SelectedIndex;
        _pickFilter = Input.Text.Trim();
        var fg = _actions!.ForegroundAtOpen;
        var items = _windows
            .Where(w => _pickFilter.Length == 0
                || w.Title.Contains(_pickFilter, StringComparison.OrdinalIgnoreCase)
                || w.Exe.Contains(_pickFilter, StringComparison.OrdinalIgnoreCase))
            .Select(w => new Item
            {
                Chip = _checked.Contains(w.Key) ? "✓" : "",
                Title = w.Title.Length > 0 ? w.Title : T("（无标题）"),
                Info = Path.GetFileNameWithoutExtension(w.Exe) + (w.Key == fg ? T(" · 刚才在用") : "") + (w.Minimized ? T(" · 最小化") : ""),
                Window = w,
            })
            .ToList();
        List.ItemsSource = items;
        List.SelectedIndex = items.Count == 0 ? -1 : keepIndex ? Math.Clamp(old, 0, items.Count - 1) : 0;
        if (List.SelectedItem is not null) List.ScrollIntoView(List.SelectedItem);
        UpdateHints();
    }

    private void ToggleChecked()
    {
        if (Selected?.Window is not { } w) return;
        if (!_checked.Remove(w.Key)) _checked.Add(w.Key);
        ShowWindowItems(keepIndex: true);
    }

    private void PickNext()
    {
        // 一个都没勾时，把选中的这一个当作要挑的窗口。
        if (_checked.Count == 0 && Selected?.Window is { } w) _checked.Add(w.Key);
        if (_checked.Count == 0)
        {
            ShowMessage(T("先用空格勾选窗口。"), error: true);
            return;
        }
        _mode = EditMode.PickTarget;
        ClearMessage();
        Input.Text = "";
        OnInputChanged();
    }

    private void BackToPick()
    {
        _mode = EditMode.PickWindows;
        Input.Text = _pickFilter;
        Input.CaretIndex = Input.Text.Length;
        OnInputChanged();
    }

    private void CommitPick()
    {
        var item = Selected;
        if (item is null)
        {
            ShowMessage(T("输入一个桌面名。"), error: true);
            return;
        }
        var keys = _checked.ToList();
        string? err = _actions!.MoveWindows(keys, item.Project?.Id, item.CreateName, out string message);
        if (err is not null)
        {
            ShowMessage(err, error: true);
            return;
        }
        // 留在挑窗口的界面，方便接着挑下一组。
        _checked.Clear();
        Reload();
        _windows = _actions.CurrentProjectWindows();
        if (_windows.Count == 0)
        {
            EndEdit(Say(message, T("当前桌面已经没有窗口了。")));
            return;
        }
        _mode = EditMode.PickWindows;
        Input.Text = _pickFilter = "";
        OnInputChanged();
        ShowMessage(Say(message, T("可以接着挑下一组，或按 Esc 返回。")), error: false);
    }

    private void UpdateHints()
    {
        string heading = "", note = "";
        KeyHint[] keys;
        switch (_mode)
        {
            case EditMode.Rename:
                heading = F($"重命名「{_editing!.Name}」");
                keys = [new("Enter", T("确认")), new("Esc", T("取消"))];
                break;
            case EditMode.Note:
                heading = F($"给「{_editing!.Name}」写留言");
                keys = [new("Enter", T("保存（清空后按 = 删除留言）")), new("Esc", T("取消"))];
                note = T("写下停在哪、下一步做什么。切回这个桌面时，留言会在屏幕右下角显示几秒。");
                break;
            case EditMode.PickWindows:
                string cur = _projects.FirstOrDefault(p => p.IsCurrent)?.Name ?? "";
                heading = _checked.Count == 0 ? F($"从「{cur}」挑窗口，归为一个桌面") : F($"从「{cur}」挑窗口：已选 {_checked.Count} 个");
                keys = [new(T("空格"), T("勾选/取消")), new("Enter", T("下一步：选桌面")), new("Esc", T("返回"))];
                note = _actions!.UsesDesktops
                    ? T("勾选的窗口会挪到下一步选的桌面（Windows 桌面）上；你留在当前桌面，可以接着挑下一组。")
                    : T("勾选的窗口会归到下一步选的桌面并藏起来；你留在当前桌面，可以接着挑下一组。");
                break;
            case EditMode.PickTarget:
                heading = F($"把 {_checked.Count} 个窗口归到哪个桌面？");
                keys = [new("Enter", T("确认")), new("Esc", T("返回重选窗口"))];
                note = T("输入新名字 = 新建桌面，或用 ↑↓ 选已有的桌面。");
                break;
            default:
                keys = _allKeys ? AllKeys() : _fg is { AlwaysVisible: false }
                    ? [new("Enter", T("切换")), new("Shift+Enter", F($"把「{Short(_fg.ExeDisplay)}」移过去"))]
                    : [new("Enter", T("切换")), new("Tab", T("挑窗口归为桌面"))];
                if (_allKeys) note = (_fg is { } now ? F($"当前窗口：{now.Description}") : T("当前窗口：无（桌面图标，或 TaskRoom Free 不管的窗口）")) + "\n" + F($"窗口找不到了？按 {_rescueKey} 放回全部窗口。");
                break;
        }
        // 平时像一个搜索框，不用标题；做别的事时才说明在做什么。
        HeadingText.Text = _mode == EditMode.None ? T("切换桌面") : heading;
        HeadingText.Visibility = _mode == EditMode.None ? Visibility.Collapsed : Visibility.Visible;
        CurrentText.Visibility = _mode == EditMode.None ? Visibility.Visible : Visibility.Collapsed;
        Hints.ItemsSource = keys;
        MoreHint.Content = _mode == EditMode.None ? new KeyHint("F1", _allKeys ? T("收起") : T("全部按键")) : null;
        MoreHint.Visibility = _mode == EditMode.None ? Visibility.Visible : Visibility.Collapsed;
        HintNote.Text = note;
        HintNote.Visibility = note.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Short(string name) => name.Length > 16 ? name[..15] + "…" : name;

    private KeyHint[] AllKeys()
    {
        var keys = new List<KeyHint>
        {
            new("↑↓", T("选择")), new("Enter", T("切换")), new("Tab", T("挑窗口归为桌面")),
            new("Ctrl+N", T("写留言")), new("F2", T("重命名")), new("Ctrl+Del", T("删除")), new("Ctrl+,", T("设置")), new("Esc", T("关闭")),
        };
        if (_fg is { } fg)
        {
            string name = Short(fg.ExeDisplay);
            if (fg.AlwaysVisible) keys.Add(new("Ctrl+P", F($"取消「{name}」在所有桌面都显示")));
            else
            {
                keys.Add(new("Shift+Enter", F($"把「{name}」移过去")));
                keys.Add(new("Ctrl+P", F($"「{name}」在所有桌面都显示")));
            }
        }
        keys.AddRange(_shortcuts);
        return [.. keys];
    }

    private Item? Selected => List.SelectedItem as Item;

    private void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is not (Key.Delete or Key.LeftCtrl or Key.RightCtrl)) _pendingDeleteId = null;

        if (key == Key.F1)
        {
            e.Handled = true;
            _allKeys = !_allKeys;
            UpdateHints();
            return;
        }

        if (_mode is EditMode.PickWindows or EditMode.PickTarget)
        {
            OnPickKey(e, key);
            return;
        }

        if (_mode != EditMode.None)
        {
            if (key == Key.Escape)
            {
                EndEdit(null);
                e.Handled = true;
            }
            else if (key == Key.Enter)
            {
                CommitEdit();
                e.Handled = true;
            }
            return;
        }

        switch (key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;

            case Key.Down or Key.Up:
                MoveSelection(key == Key.Down ? 1 : -1);
                e.Handled = true;
                break;

            case Key.Enter:
                e.Handled = true;
                if (shift) MoveHere();
                else Go();
                break;

            case Key.Tab:
                e.Handled = true;
                StartPick();
                break;

            case Key.F2:
                e.Handled = true;
                StartEdit(EditMode.Rename);
                break;

            case Key.N when ctrl:
                e.Handled = true;
                StartEdit(EditMode.Note);
                break;

            case Key.P when ctrl:
                e.Handled = true;
                TogglePin();
                break;

            case Key.E or Key.O when ctrl: // 完整版里打开、编辑清单的键
                e.Handled = true;
                ShowMessage(FullVersion.ListText, error: false);
                break;

            case Key.OemComma when ctrl:
                e.Handled = true;
                _actions!.OpenSettings();
                break;

            case Key.Delete when ctrl:
                e.Handled = true;
                DeleteSelected();
                break;
        }
    }

    private void OnPickKey(KeyEventArgs e, Key key)
    {
        bool picking = _mode == EditMode.PickWindows;
        switch (key)
        {
            case Key.Escape:
                e.Handled = true;
                if (picking) EndEdit(null);
                else BackToPick();
                break;
            case Key.Tab when picking:
                e.Handled = true;
                EndEdit(null);
                break;
            case Key.Tab:
                e.Handled = true;
                break;
            case Key.Down or Key.Up:
                e.Handled = true;
                MoveSelection(key == Key.Down ? 1 : -1);
                break;
            case Key.Space when picking:
                e.Handled = true; // 空格用来勾选，不输入到筛选框
                ToggleChecked();
                break;
            case Key.Enter:
                e.Handled = true;
                if (picking) PickNext();
                else CommitPick();
                break;
        }
    }

    private void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        if (_mode is EditMode.Rename or EditMode.Note) return;
        if (ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) is ListBoxItem li)
        {
            List.SelectedItem = li.DataContext;
            if (_mode == EditMode.PickWindows) ToggleChecked();
            else if (_mode == EditMode.PickTarget) CommitPick();
            else Go();
            Input.Focus();
        }
    }

    private void Go()
    {
        var item = Selected;
        if (item is null)
        {
            ShowMessage(T("先输入一个桌面名。"), error: true);
            return;
        }
        Close();
        if (item.CreateName is not null) _actions!.CreateAndSwitch(item.CreateName);
        else _actions!.Switch(item.Project!.Id);
    }

    private void MoveHere()
    {
        var item = Selected;
        if (item is null) return;
        if (_fg is null)
        {
            ShowMessage(T("没有可移动的窗口。先切到要移动的窗口，再打开切换框。"), error: true);
            return;
        }
        if (_fg.AlwaysVisible)
        {
            ShowMessage(F($"「{_fg.ExeDisplay}」设成了在所有桌面都显示，先按 Ctrl+P 取消再移动。"), error: true);
            return;
        }
        if (item.Project?.IsCurrent == true)
        {
            ShowMessage(T("这个窗口已经在当前桌面里了。"), error: true);
            return;
        }
        Close();
        _actions!.MoveForegroundWindow(item.Project?.Id, item.CreateName);
    }

    private void TogglePin()
    {
        if (_fg is null)
        {
            ShowMessage(T("没有选中的窗口。先切到那个程序的窗口（例如微信），再打开切换框按 Ctrl+P。"), error: true);
            return;
        }
        string result = _actions!.ToggleAlwaysVisible(_fg.Exe);
        _fg = _fg with { AlwaysVisible = !_fg.AlwaysVisible };
        Reload();
        OnInputChanged();
        ShowMessage(result, error: false);
    }

    private void StartEdit(EditMode mode)
    {
        if (Selected?.Project is not { } p)
        {
            ShowMessage(mode == EditMode.Rename ? T("先选中一个桌面，再按 F2 重命名。") : T("先选中一个桌面，再按 Ctrl+N 写留言。"), error: true);
            return;
        }
        _mode = mode;
        _editing = p;
        ClearMessage();
        Input.Text = mode == EditMode.Rename ? p.Name : p.Note;
        Input.SelectAll();
        UpdateHints();
    }

    private void CommitEdit()
    {
        string text = Input.Text.Trim();
        string? err = _mode == EditMode.Rename
            ? _actions!.Rename(_editing!.Id, text)
            : _actions!.SetNote(_editing!.Id, text);
        if (err is not null)
        {
            ShowMessage(err, error: true);
            return;
        }
        string done = _mode == EditMode.Rename ? F($"已重命名为「{text}」")
            : text.Length == 0 ? F($"已删除「{_editing.Name}」的留言") : F($"已保存「{_editing.Name}」的留言");
        EndEdit(done);
    }

    private void EndEdit(string? message)
    {
        if (_mode == EditMode.PickWindows) _checked.Clear();
        _mode = EditMode.None;
        _editing = null;
        Reload();
        Input.Text = "";
        OnInputChanged();
        if (message is null) ClearMessage();
        else ShowMessage(message, error: false);
    }

    private void DeleteSelected()
    {
        if (Selected?.Project is not { } p)
        {
            ShowMessage(T("先选中一个桌面，再按 Ctrl+Del 删除。"), error: true);
            return;
        }
        if (p.IsCurrent)
        {
            ShowMessage(T("不能删除当前桌面。先切到别的桌面，再删除它。"), error: true);
            return;
        }
        if (_pendingDeleteId != p.Id)
        {
            _pendingDeleteId = p.Id;
            string what = p.WindowCount == 0 ? "" : F($"它的 {p.WindowCount} 个窗口会显示出来，移到当前桌面，不会被关闭。");
            ShowMessage(F($"再按一次 Ctrl+Del 删除「{p.Name}」。{what}"), error: true);
            return;
        }
        _pendingDeleteId = null;
        string? err = _actions!.Delete(p.Id, out int moved);
        if (err is not null)
        {
            ShowMessage(err, error: true);
            return;
        }
        Reload();
        OnInputChanged();
        ShowMessage(moved == 0 ? F($"已删除「{p.Name}」。") : F($"已删除「{p.Name}」，{moved} 个窗口移到了当前桌面。"), error: false);
    }

    private void ShowMessage(string text, bool error)
    {
        MessageText.Text = text;
        MessageText.SetResourceReference(ForegroundProperty, error ? "Bad" : "Good");
        MessageBar.Visibility = Visibility.Visible;
    }

    private void ClearMessage() => MessageBar.Visibility = Visibility.Collapsed;
}
