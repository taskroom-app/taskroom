using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TaskRoom.Localization;

/// <summary>
/// 界面语言。代码里写中文，中文就是 strings.txt 里的键；<see cref="T"/> 和 <see cref="F"/> 换成现在的语言。
/// 默认跟着 Windows 的显示语言；不是中文、日语、韩语、泰语时用英语。
/// </summary>
public static class Lang
{
    public sealed record Choice(string Code, string Name, string Culture);

    public static readonly IReadOnlyList<Choice> All =
    [
        new("en", "English", "en-US"), new("zh", "中文", "zh-CN"), new("ja", "日本語", "ja-JP"), new("ko", "한국어", "ko-KR"), new("th", "ไทย", "th-TH"),
    ];

    private sealed record State(string Code, IReadOnlyDictionary<string, string>? Texts);

    private static volatile State _now = Load(Pick(null, CultureInfo.CurrentUICulture.Name));

    /// <summary>现在的语言：en、zh、ja、ko、th。</summary>
    public static string Current => _now.Code;

    public static string Culture => All.First(l => l.Code == Current).Culture;

    /// <summary>换语言，返回有没有变。wanted 是 settings.json 里的 language；空 = 跟着 Windows。可以从任何线程调用。</summary>
    public static bool Use(string? wanted)
    {
        string code = Pick(wanted, CultureInfo.CurrentUICulture.Name);
        if (code == Current) return false;
        _now = Load(code);
        return true;
    }

    /// <summary>按数据文件夹里的设置选语言。设置文件没有或写错时跟着 Windows。</summary>
    public static void UseSettingsIn(string dataDir)
    {
        string? wanted = null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "settings.json")),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("language", out var l) && l.ValueKind == JsonValueKind.String)
                wanted = l.GetString();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        Use(wanted);
    }

    /// <summary>选哪种语言。windows 是 Windows 的显示语言，例如 zh-CN。</summary>
    public static string Pick(string? wanted, string windows) => Known(wanted) ?? Known(windows) ?? "en";

    /// <summary>zh、zh-CN 这样的写法对应哪种语言；空的或没有这种语言时为 null。</summary>
    public static string? Known(string? name)
    {
        string code = (name ?? "").Trim().ToLowerInvariant().Split('-', '_')[0];
        return All.Any(l => l.Code == code) ? code : null;
    }

    /// <summary>一句固定的文字。</summary>
    public static string T(string zh) => Find(zh);

    /// <summary>带内容的文字：F($"已切换到「{name}」")，键是「已切换到「{0}」」。</summary>
    public static string F(FormattableString zh) => string.Format(CultureInfo.CurrentCulture, Plural(Find(zh.Format), zh.GetArguments()), zh.GetArguments());

    /// <summary>英语的单复数：{0#window|windows}，第 0 个内容是 1 时用前一个。</summary>
    public static string Plural(string text, object?[] values) => !text.Contains('#') ? text
        : PluralForm.Replace(text, m => values[int.Parse(m.Groups[1].Value)] is 1 or 1L ? m.Groups[2].Value : m.Groups[3].Value);

    private static readonly Regex PluralForm = new(@"\{(\d)#([^|{}]*)\|([^|{}]*)\}");

    /// <summary>把几句话接成一段。中文和日语直接接，英语、韩语和泰语中间空一格。空的跳过。</summary>
    public static string Say(params IEnumerable<string> sentences) =>
        string.Join(Current is "zh" or "ja" ? "" : " ", sentences.Where(s => s.Length > 0));

    private static string Find(string zh)
    {
        var texts = _now.Texts;
        return texts is not null && texts.TryGetValue(zh, out var s) ? s : zh;
    }

    private static State Load(string code) => new(code, code == "zh" ? null : Read(code));

    /// <summary>一种语言的全部翻译，键是中文。</summary>
    public static IReadOnlyDictionary<string, string> Read(string code)
    {
        using var reader = new StreamReader(typeof(Lang).Assembly.GetManifestResourceStream("strings.txt")!, Encoding.UTF8);
        return Parse(reader.ReadToEnd(), code);
    }

    private static Dictionary<string, string> Parse(string file, string code)
    {
        var found = new Dictionary<string, string>();
        string? key = null;
        foreach (string line in file.Split('\n'))
        {
            string l = line.TrimEnd('\r');
            if (l.StartsWith("zh: ", StringComparison.Ordinal)) key = Unescape(l[4..]);
            else if (key is not null && l.StartsWith(code + ":", StringComparison.Ordinal)) found[key] = l.Length > 4 ? Unescape(l[4..]) : "";
        }
        return found;
    }

    /// <summary>\n 是换行，\\ 是反斜杠，\" 是引号，和 C# 里的写法一样。</summary>
    public static string Unescape(string s)
    {
        if (!s.Contains('\\')) return s;
        var b = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '\\' || i + 1 == s.Length) { b.Append(s[i]); continue; }
            b.Append(s[++i] switch { 'n' => '\n', var c => c });
        }
        return b.ToString();
    }
}
