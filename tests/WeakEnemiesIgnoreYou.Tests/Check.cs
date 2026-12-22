namespace WeakEnemiesIgnoreYou.Tests;

internal static class Check
{
    private static int _passed;
    private static int _failed;

    public static void True(string name, bool condition, string detail = null)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"PASS  {name}");
            return;
        }

        _failed++;
        Console.WriteLine($"FAIL  {name}" + (detail != null ? $" -- {detail}" : string.Empty));
    }

    public static void Info(string message)
    {
        Console.WriteLine($"INFO  {message}");
    }

    public static void Equal<T>(string name, T expected, T actual)
    {
        bool ok = EqualityComparer<T>.Default.Equals(expected, actual);
        True(name, ok, ok ? null : $"expected <{expected}>, got <{actual}>");
    }

    public static void Near(string name, float expected, float actual, float tolerance = 0.0001f)
    {
        bool ok = Math.Abs(expected - actual) <= tolerance;
        True(name, ok, ok ? null : $"expected <{expected}>, got <{actual}>");
    }

    public static void Group(string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            True($"{name} completed", false, ex.GetType().Name + ": " + ex.Message);
        }
    }

    public static int Finish()
    {
        Console.WriteLine();
        Console.WriteLine($"{_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }
}
