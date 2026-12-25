namespace TaskRoom.Core;

/// <summary>按固定顺序排好的项目，以及当前项目排第几（从 0 开始）。</summary>
public sealed record ProjectOrder(IReadOnlyList<ProjectRef> Projects, int CurrentIndex)
{
    public ProjectRef Current => Projects[CurrentIndex];
}

public sealed record ProjectRef(string Id, string Name);

/// <summary>两种项目管理方式共用的部分。调用方负责加锁。</summary>
internal static class ProjectExtras
{
    /// <summary>用户的桌面，按固定顺序。收窗口用的那个不算，除非用户自己走进去了。</summary>
    public static List<Project> Listed(ProjectsFile data) =>
        data.Projects.Where(p => !p.Aside || p.Id == data.CurrentProjectId).ToList();

    public static ProjectOrder Order(ProjectsFile data)
    {
        var listed = Listed(data);
        return new(listed.Select(p => new ProjectRef(p.Id, p.Name)).ToList(), Math.Max(0, listed.FindIndex(p => p.Id == data.CurrentProjectId)));
    }

    /// <summary>上一次用的项目：除当前项目外，最近用过的那个。只有一个项目时为 null。</summary>
    public static Project? LastUsedOther(ProjectsFile data) =>
        data.Projects.Where(p => p.Id != data.CurrentProjectId && !p.Aside).MaxBy(p => p.LastUsedAt);
}
