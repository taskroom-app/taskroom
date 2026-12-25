using System.Reflection;
using TaskRoom.Core;

namespace TaskRoom.Tests;

// 极简测试运行器：执行 WorkspaceTests 里所有 public static void 方法，任何异常都算失败。
internal static class Program
{
    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var tests = typeof(WorkspaceTests).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Concat(typeof(DesktopSpaceTests).GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(ExtrasTests).GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(AsideTests).GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(PlaceTests).GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(NumberKeysTests).GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Concat(typeof(LanguageTests).GetMethods(BindingFlags.Public | BindingFlags.Static))
            .ToArray();
        Localization.Lang.Use("zh"); // 测试里比的是中文
        int failed = 0;
        foreach (var t in tests)
        {
            try
            {
                t.Invoke(null, null);
                Console.WriteLine($"  通过  {t.Name}");
            }
            catch (TargetInvocationException e)
            {
                failed++;
                Console.WriteLine($"  失败  {t.Name}\n        {e.InnerException?.Message}");
            }
        }
        Console.WriteLine(failed == 0 ? $"全部 {tests.Length} 个测试通过。" : $"{failed}/{tests.Length} 个测试失败。");
        return failed == 0 ? 0 : 1;
    }
}

internal static class Assert
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{what}：期望 {expected}，实际 {actual}");
    }

    public static void Throws<TEx>(Action action, string what) where TEx : Exception
    {
        try
        {
            action();
        }
        catch (TEx)
        {
            return;
        }
        throw new Exception($"{what}：期望抛出 {typeof(TEx).Name}");
    }
}
