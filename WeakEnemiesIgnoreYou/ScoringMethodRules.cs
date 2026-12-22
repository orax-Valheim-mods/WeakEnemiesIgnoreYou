using System;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure names and selection rules for the scoring methods. Adding a method
/// adds its name here and its adapter in ScoringMethods.
/// </summary>
internal static class ScoringMethodRules
{
    public const string ScoreFormulaMethod = "ScoreFormula";
    public const string ArmorBiomeMethod = "ArmorBiome";
    public const string DefaultMethod = ArmorBiomeMethod;

    public static readonly string[] MethodNames = { ArmorBiomeMethod, ScoreFormulaMethod };

    /// <summary>
    /// True when the configured method name matches a registered method name.
    /// Matching ignores case and outer spaces.
    /// </summary>
    public static bool NameMatches(string configuredMethod, string methodName)
    {
        return string.Equals(
            configuredMethod?.Trim(),
            methodName,
            StringComparison.OrdinalIgnoreCase
        );
    }
}
