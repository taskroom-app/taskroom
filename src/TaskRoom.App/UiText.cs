using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace TaskRoom.App;

/// <summary>把 XAML 里写的中文换成现在的语言，并选好字体。换语言后可以再调用一次。</summary>
internal static class UiText
{
    /// <summary>每个控件原来写的中文。</summary>
    private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, string>> Written = new();

    public static void Apply(Window w)
    {
        // 汉字在中文、日语里写法有差别，英语界面里也会有中文的桌面名，所以每种语言都排好后备字体。
        w.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, " + Current switch
        {
            "ja" => "Yu Gothic UI, Meiryo UI, Microsoft YaHei UI, Malgun Gothic, Leelawadee UI",
            "ko" => "Malgun Gothic, Microsoft YaHei UI, Yu Gothic UI, Leelawadee UI",
            "th" => "Leelawadee UI, Microsoft YaHei UI, Yu Gothic UI, Malgun Gothic",
            _ => "Microsoft YaHei UI, Yu Gothic UI, Malgun Gothic, Leelawadee UI",
        });
        w.Language = XmlLanguage.GetLanguage(Culture);
        Walk(w);
    }

    private static void Walk(DependencyObject o)
    {
        Put(o, Window.TitleProperty);
        Put(o, TextBlock.TextProperty);
        Put(o, ContentControl.ContentProperty);
        Put(o, FrameworkElement.ToolTipProperty);
        Put(o, AutomationProperties.NameProperty);
        foreach (var child in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().ToList()) Walk(child);
    }

    private static void Put(DependencyObject o, DependencyProperty p)
    {
        var keys = Written.GetOrCreateValue(o);
        if (!keys.TryGetValue(p, out string? zh))
        {
            if (o.ReadLocalValue(p) is not string s || !s.Any(c => c is >= '\u4e00' and <= '\u9fff')) return;
            keys[p] = zh = s;
        }
        o.SetValue(p, T(zh));
    }
}
