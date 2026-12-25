namespace TaskRoom.Core;

/// <summary>
/// 项目管理的两种实现：<see cref="DesktopSpace"/>（每个项目是一个 Windows 虚拟桌面）和
/// <see cref="Workspace"/>（切换时把别的项目的窗口藏起来）。程序只用第一种，从不藏窗口。所有方法线程安全。
/// </summary>
public interface IProjectSpace
{
    /// <summary>true = 项目就是 Windows 桌面，切换项目 = 切换桌面，窗口不会被藏起。</summary>
    bool UsesDesktops { get; }
    string? LoadProblem { get; }
    string CurrentProjectId { get; }
    string CurrentProjectName { get; }

    /// <summary>所有项目，当前的在前，其余按最近使用。</summary>
    IReadOnlyList<ProjectView> ListProjects();
    /// <summary>项目的固定顺序（上一个/下一个按这个走）。</summary>
    IReadOnlyList<string> ProjectNamesInOrder { get; }
    string? FindIdByName(string name);
    string? ProjectOf(WindowKey key);

    SwitchResult SwitchTo(string projectId);
    SwitchResult CreateAndSwitch(string name);
    /// <summary>按固定顺序往前（负）或往后（正）切几个，首尾相接。只有一个项目时为 null。</summary>
    SwitchResult? SwitchAdjacent(int steps);
    /// <summary>按固定顺序排在当前项目前面（-1）或后面（+1）的项目；只有一个项目时为 null。</summary>
    string? AdjacentProjectId(int direction);
    /// <summary>回到上一次用的项目（连按就在两个项目之间来回）。只有一个项目时为 null。</summary>
    SwitchResult? SwitchBack();
    /// <summary>上一次用的项目（<see cref="SwitchBack"/> 会去的那个）；只有一个项目时为 null。</summary>
    string? BackProjectId { get; }
    /// <summary>按固定顺序切到第几个项目（从 1 开始）；没有那么多项目时为 null。</summary>
    SwitchResult? SwitchToNumber(int number);
    /// <summary>项目的固定顺序和当前项目的位置，一次取全。</summary>
    ProjectOrder Order();

    string CreateProject(string name);
    void Rename(string projectId, string newName);
    void SetNote(string projectId, string note);
    /// <summary>删除项目，它的窗口移到当前项目，不会被关闭。返回移过来的窗口数。</summary>
    int Delete(string projectId);

    /// <summary>把窗口移到另一个项目。返回 true 表示它已经离开当前屏幕（或本来就在目标项目）。</summary>
    bool MoveWindow(WindowKey key, string projectId);
    IReadOnlyList<ManagedWindow> CurrentProjectWindows();
    MoveResult MoveWindows(IReadOnlyCollection<WindowKey> keys, string projectId);

    bool IsAlwaysVisible(string exe);
    IReadOnlyList<string> AlwaysVisibleExes { get; }
    bool ToggleAlwaysVisible(string exe);

    // 收起窗口（见 AsideKeeper）
    /// <summary>所有桌面上的窗口，包括已经收起来的。</summary>
    IReadOnlyList<SpaceWindow> AllWindows();
    /// <summary>把窗口收到一边，返回收成了的。常显的也能收。收起来的窗口不属于任何列出来的桌面，切换时不会出现。</summary>
    IReadOnlyCollection<WindowKey> PutAside(IReadOnlyCollection<WindowKey> keys);
    /// <summary>放回各自的桌面（null = 所有桌面都显示；桌面已经删掉的放到当前桌面）。用户已经自己挪走的不动。返回放回了的。</summary>
    IReadOnlyCollection<WindowKey> TakeBack(IReadOnlyCollection<(WindowKey Key, string? ProjectId)> windows);
    /// <summary>没有收着的窗口了，清理收窗口用的地方。那里还有别的窗口时，它们到当前桌面来。</summary>
    void CloseAside();
    /// <summary>这是收窗口的地方，不是用户的桌面。</summary>
    bool IsAside(string projectId);

    /// <summary>急救：放回所有藏起的窗口，返回数量。</summary>
    int Rescue();
}
