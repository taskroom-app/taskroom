using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TaskRoom.App;

/// <param name="Path">程序的位置，用来取图标；不知道时为 null。</param>
internal sealed record PickItem(string Key, string? Path, string Name, string Note, bool On);

/// <summary>一张可以勾选的单子要显示什么、勾了做什么。文字用函数给，换语言后能重新取。</summary>
internal sealed record PickSpec(
    Func<string> Title,
    Func<string> Lead,
    Func<string> Empty,
    /// <summary>勾了几个 → 按钮上的字。</summary>
    Func<int, string> Button,
    /// <summary>取单子，在后台线程上调用。</summary>
    Func<IReadOnlyList<PickItem>> Items,
    /// <summary>勾选马上生效的话在这里做；返回错误说明，null = 成功。</summary>
    Func<string, bool, string?>? Changed,
    Action<IReadOnlyList<string>> Go);

/// <summary>选程序或选窗口：不想让别人看到的程序、共享屏幕时要留下的窗口。</summary>
public partial class PickWindow : Window
{
    internal sealed class Row(PickItem item, ImageSource? icon)
    {
        public string Key => item.Key;
        public string Name => item.Name;
        public string Note => item.Note;
        public ImageSource? Icon => icon;
        public bool On { get; set; } = item.On;
    }

    private readonly PickSpec _spec;
    private readonly Look _look;
    private List<Row> _rows = [];
    private bool _loading, _loaded;

    internal PickWindow(PickSpec spec)
    {
        _spec = spec;
        InitializeComponent();
        _look = new Look(this, clickThrough: false, solid: true);
        Icon = TrayIconArt.Image();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        Activated += (_, _) =>
        {
            _look.Refresh();
            if (_loaded) Fill(); // 可能刚去打开了要找的程序
        };
        Relabel();
    }

    /// <summary>换了语言。</summary>
    internal void Relabel()
    {
        UiText.Apply(this);
        Title = _spec.Title();
        LeadText.Text = _spec.Lead();
        EmptyText.Text = _spec.Empty();
        ShowButton();
    }

    /// <summary>先取好单子再打开，窗口不会先空着再跳一下。</summary>
    internal async void Open()
    {
        await FillAsync();
        Scroller.MaxHeight = Math.Max(160, SystemParameters.WorkArea.Height - 320);
        _look.OpenCentered();
    }

    internal void BringUp()
    {
        if (Win32WindowHost.TestQuiet) return;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private async void Fill() => await FillAsync();

    private async Task FillAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            var rows = await Task.Run(() => _spec.Items().Select(i => new Row(i, ProgramLook.Icon(i.Path))).ToList());
            // 已经在单子上的保留刚才的勾选；勾选马上生效的以实际为准。
            if (_loaded && _spec.Changed is null)
                foreach (var r in rows)
                    if (_rows.FirstOrDefault(x => x.Key == r.Key) is { } before) r.On = before.On;
            bool same = _loaded && rows.Select(r => (r.Key, r.Name, r.Note, r.On)).SequenceEqual(_rows.Select(r => (r.Key, r.Name, r.Note, r.On)));
            _loaded = true;
            if (same) return; // 没有变化就不重建，键盘焦点留在原来的行上
            _rows = rows;
            List.ItemsSource = rows;
            EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowButton();
        }
        finally { _loading = false; }
    }

    private void ShowButton() => GoButton.Content = _spec.Button(_rows.Count(r => r.On));

    private void OnRow(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        var row = (Row)box.Tag;
        bool on = box.IsChecked == true;
        string? error = _spec.Changed?.Invoke(row.Key, on);
        MessageText.Text = error ?? "";
        MessageText.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        if (error is null) row.On = on;
        else box.IsChecked = row.On;
        ShowButton();
    }

    private void OnGo(object sender, RoutedEventArgs e)
    {
        var keys = _rows.Where(r => r.On).Select(r => r.Key).ToList();
        Close();
        _spec.Go(keys);
    }
}
