using TaskRoom.Core;
using TaskRoom.Win32;

namespace TaskRoom.App;

/// <summary>窗口便签：贴在某个程序上，那个程序在最前面时出现。都在界面线程上做。</summary>
internal sealed partial class AppController
{
    private readonly AppNotes _notes;
    private NoteWindow? _noteWindow;

    private NoteWindow NoteWindow
    {
        get
        {
            if (_noteWindow is { } open) return open;
            var w = _noteWindow = new NoteWindow(SaveNote) { Avoid = () => _keysCard?.PixelArea };
            UiText.Apply(w);
            return w;
        }
    }

    private void SaveNote(AppNote note)
    {
        try
        {
            _notes.Put(note);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Write($"note: cannot save ({e.GetType().Name})");
            _toast.Show(T("便签没有存上"), e.Message, kind: Toast.Kind.Warning, seconds: 6);
        }
    }

    /// <summary>最前面的窗口换了：它的程序有便签就贴上去，没有就收起来。</summary>
    private void FollowWithNote(IntPtr front)
    {
        if (_exiting) return;
        if (_notes.Count == 0 && _noteWindow is null) return; // 没用过便签，什么都不做
        if (!ShareOn && NoteTarget(front) is var (target, exe, path) && _notes.Of(exe) is { } note)
            NoteWindow.ShowOn(target, note, ProgramLook.Name(path, exe));
        else _noteWindow?.Leave();
    }

    /// <summary>可以贴便签的窗口和它的程序。点的是对话框时，贴在它所属的窗口上。</summary>
    private static (IntPtr Target, string Exe, string Path)? NoteTarget(IntPtr front)
    {
        if (front == IntPtr.Zero) return null;
        var h = WindowApi.RootOwner(front);
        if (!WindowApi.HasOrdinaryShape(h) || WindowApi.ProgramPath(h) is not { } path) return null;
        return (h, Path.GetFileName(path), path);
    }

    /// <summary>快捷键：给最前面的程序写便签；已经在写时，写完回到程序。</summary>
    public void WriteNote() => _ui.BeginInvoke(() =>
    {
        if (_exiting) return;
        if (_noteWindow is { IsVisible: true, IsActive: true } writing)
        {
            writing.Finish();
            return;
        }
        if (_switcher.IsVisible) _switcher.Close();
        if (NoteTarget(WindowApi.Foreground()) is not var (target, exe, path))
        {
            _toast.Show(T("便签要贴在一个窗口上"), T("先点一下那个窗口，再按快捷键。"), seconds: 4);
            return;
        }
        WriteNoteOn(target, exe, path);
    });

    internal void WriteNoteOn(IntPtr target, string exe, string path)
    {
        NoteWindow.ShowOn(target, _notes.Of(exe) ?? new AppNote { Exe = exe }, ProgramLook.Name(path, exe));
        NoteWindow.Write();
        _log.Write("note: write");
    }
}
