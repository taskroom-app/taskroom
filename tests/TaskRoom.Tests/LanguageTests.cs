using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using TaskRoom.Localization;

namespace TaskRoom.Tests;

/// <summary>界面文字的翻译：代码里的每一句都要有五种语言，占位符和首尾空格要对得上。</summary>
internal static class LanguageTests
{
    private static readonly string[] Others = ["en", "ja", "ko", "th"];

    public static void 每一句界面文字都翻译了()
    {
        var used = Used(out var loose);
        Assert.True(used.Count > 300, $"只找到 {used.Count} 句，可能没找对源代码");
        Assert.True(loose.Count == 0, "这些中文没有用 T(…) 或 F(…) 包起来：\n" + string.Join("\n", loose.Take(20)));
        foreach (string code in Others)
        {
            var texts = Lang.Read(code);
            var missing = used.Where(k => !texts.ContainsKey(k)).ToList();
            Assert.True(missing.Count == 0, $"{code} 缺 {missing.Count} 句：\n" + string.Join("\n", missing.Take(20)));
        }
    }

    public static void 翻译里没有用不到的句子()
    {
        var used = Used(out _);
        var extra = Lang.Read("en").Keys.Where(k => !used.Contains(k)).ToList();
        Assert.True(extra.Count == 0, $"多了 {extra.Count} 句：\n" + string.Join("\n", extra.Take(20)));
    }

    public static void 翻译的占位符和空格对得上()
    {
        var bad = new List<string>();
        foreach (string code in Others)
        {
            foreach (var (zh, text) in Lang.Read(code))
            {
                if (!Holes(zh).SetEquals(Holes(text))) bad.Add($"{code} 占位符：{zh} → {text}");
                // 真的填一遍：括号写错的，要到显示那句话时才会出错。
                try
                {
                    foreach (int n in new[] { 1, 2 }) _ = string.Format(Lang.Plural(text, [n, n, n, n, n, n]), n, n, n, n, n, n);
                }
                catch (FormatException)
                {
                    if (Holes(zh).Count > 0) bad.Add($"{code} 填不进内容：{zh} → {text}");
                }
                if (zh.EndsWith(' ') && !text.EndsWith(' ') || zh.StartsWith('\n') != text.StartsWith('\n')) bad.Add($"{code} 首尾：{zh} → {text}");
                if (code is "en" or "ko" or "th" && text.Any(c => c is >= '\u4e00' and <= '\u9fff')) bad.Add($"{code} 还有汉字：{text}");
                if (text.Any(c => c is >= '\u0e00' and <= '\u0e7f') != (code == "th") && text.Any(char.IsLetter) && code != "th") bad.Add($"{code} 混进了泰文：{text}");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(20)));
    }

    public static void 选语言()
    {
        Assert.Equal("en", Lang.Pick(null, "en-US"), "英文 Windows");
        Assert.Equal("ja", Lang.Pick("", "ja-JP"), "日文 Windows");
        Assert.Equal("th", Lang.Pick(null, "th-TH"), "泰文 Windows");
        Assert.Equal("zh", Lang.Pick(null, "zh-Hans-CN"), "中文 Windows");
        Assert.Equal("en", Lang.Pick(null, "fr-FR"), "没有的语言用英语");
        Assert.Equal("ko", Lang.Pick("ko", "zh-CN"), "设置里选了就用选的");
        Assert.Equal("en", Lang.Pick("xx", "fr-FR"), "设置写错");
    }

    public static void 填进内容和单复数()
    {
        try
        {
            Lang.Use("en");
            Assert.Equal("Restored 1 window.", Lang.F($"已放回 {1} 个窗口。"), "一个");
            Assert.Equal("Restored 3 windows.", Lang.F($"已放回 {3} 个窗口。"), "三个");
            Assert.Equal("A. B.", Lang.Say("A.", "", "B."), "英语句子之间空一格");
            Assert.Equal("代码里没翻译的原样显示", Lang.T("代码里没翻译的原样显示"), "没有翻译");
        }
        finally { Lang.Use("zh"); }
        Assert.Equal("已放回 3 个窗口。", Lang.F($"已放回 {3} 个窗口。"), "中文");
        Assert.Equal("甲。乙。", Lang.Say("甲。", "乙。"), "中文直接接");
    }

    private static HashSet<string> Holes(string s) => Regex.Matches(s, @"\{(\d)(:[^}#]*)?\}").Select(m => m.Value).ToHashSet();

    // ---------------- 从源代码里找界面文字 ----------------

    private static HashSet<string> Used(out List<string> loose, [CallerFilePath] string here = "")
    {
        string src = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src"));
        var used = new HashSet<string>();
        loose = [];
        foreach (string file in Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories))
        {
            if (Regex.IsMatch(file, @"\\(bin|obj|TaskRoom\.Localization)\\")) continue;
            string s = File.ReadAllText(file), name = Path.GetFileName(file);
            if (file.EndsWith(".xaml"))
            {
                foreach (Match m in Regex.Matches(Regex.Replace(s, "<!--.*?-->", "", RegexOptions.Singleline), "\"([^\"]*[\u4e00-\u9fff][^\"]*)\"")) used.Add(m.Groups[1].Value);
            }
            else if (file.EndsWith(".cs"))
            {
                new Scanner(s, name, used, loose).Run();
            }
        }
        return used;
    }

    /// <summary>够用的 C# 扫描器：跳过注释，找出 T("…")、F($"…") 里的键，和没包起来的中文。</summary>
    private sealed class Scanner(string s, string file, HashSet<string> used, List<string> loose)
    {
        // 只写进日志、只给命令行工具和测试看的，不翻译。
        private static readonly string[] NotShown = ["WindowHider.cs", "ControlPipe.cs", "AppController.Control.cs", "KeyState.cs"];

        public void Run()
        {
            for (int i = 0; i < s.Length;) i = Next(i);
        }

        private int Next(int i)
        {
            if (At(i, "//")) return End("\n", i);
            if (At(i, "/*")) return End("*/", i);
            if (s[i] == '\'' && i + 2 < s.Length) return s[i + 1] == '\\' ? s.IndexOf('\'', i + 3) + 1 : s[i + 2] == '\'' ? i + 3 : i + 1;
            if (At(i, "\"\"\"")) return End("\"\"\"", i + 3);
            if (At(i, "@\"") || At(i, "$@\"")) return End("\"", s.IndexOf('"', i) + 1);
            if (At(i, "$\""))
            {
                int end = Interpolated(i + 2, out string key);
                Take(i, "F(", key);
                return end;
            }
            if (s[i] == '"')
            {
                int end = i + 1;
                while (s[end] != '"') end += s[end] == '\\' ? 2 : 1;
                Take(i, "T(", s[(i + 1)..end]);
                return end + 1;
            }
            return i + 1;
        }

        private int Interpolated(int i, out string key)
        {
            var b = new StringBuilder();
            int n = 0;
            while (s[i] != '"')
            {
                if (s[i] == '\\') { b.Append(s, i, 2); i += 2; continue; }
                if (s[i] != '{') { b.Append(s[i++]); continue; }
                int depth = 0, format = -1;
                for (; ; )
                {
                    if (s[i] is '"' or '$' && (s[i] == '"' || At(i, "$\""))) { i = Next(i); continue; }
                    if (s[i] is '{' or '(' or '[') depth++;
                    if (s[i] is '}' or ')' or ']' && --depth == 0) break;
                    if (s[i] == ':' && depth == 1 && format < 0) format = i;
                    i++;
                }
                b.Append('{').Append(n++).Append(format > 0 ? s[format..i] : "").Append('}');
                i++;
            }
            key = b.ToString();
            return i + 1;
        }

        private void Take(int at, string wrap, string raw)
        {
            string key = Lang.Unescape(raw);
            if (at >= 2 && s.AsSpan(at - 2, 2).SequenceEqual(wrap))
            {
                if (key.Any(c => c > 0x2000)) used.Add(key); // 全是英文的不用翻译
                return;
            }
            if (!key.Any(c => c is >= '\u4e00' and <= '\u9fff') || NotShown.Contains(file)) return;
            int line = s.LastIndexOf('\n', at) + 1, stop = s.IndexOf('\n', at);
            string text = s[line..stop];
            if (text.Contains("_log") || text.Contains("new RadioButton") || text.Contains("Prepend((Code") || text.Contains("Choice") || text.Contains("Culture")) return;
            loose.Add($"{file}: {text.Trim()}");
        }

        private bool At(int i, string what) => string.CompareOrdinal(s, i, what, 0, what.Length) == 0;
        private int End(string what, int from) => s.IndexOf(what, from, StringComparison.Ordinal) is >= 0 and var i ? i + what.Length : s.Length;
    }
}
