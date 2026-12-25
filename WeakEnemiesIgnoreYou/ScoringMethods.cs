using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

internal readonly struct ScoringEvaluation
{
    public ScoringEvaluation(bool playerStronger, string failureReason)
    {
        PlayerStronger = playerStronger;
        FailureReason = failureReason;
    }

    public bool PlayerStronger { get; }
    public string FailureReason { get; }
}

/// <summary>
/// One scoring method: its configuration, live comparison calculation and
/// diagnostic formatting. Adding a method means adding an implementation,
/// registering it in ScoringMethods and adding its name in ScoringMethodRules.
/// </summary>
internal interface IScoringMethod
{
    string Name { get; }
    void BindConfig(ConfigFile config, string[] knownBiomes);
    void BindDiagnostics(ConfigFile config);
    ScoringEvaluation Evaluate(MonsterAI ai, Character self, Player player);
    string FormatDiagnostic(
        MonsterAI ai,
        Character self,
        Player player,
        in DiagnosticRules.Context context
    );
    void GetDiagnosticScores(
        MonsterAI ai,
        Character self,
        Player player,
        out float playerScore,
        out float enemyScore
    );
    string FormatLogFields();
}

internal static class ScoringMethods
{
    public static readonly IScoringMethod[] All =
    {
        ScoreFormulaMethod.Instance,
        ArmorBiomeMethod.Instance,
    };

    /// <summary>
    /// Returns the implementation for a configured method name. Matching
    /// ignores case and outer spaces; an unknown or empty value uses the
    /// default ArmorBiome method.
    /// </summary>
    public static IScoringMethod Resolve(string configuredMethod)
    {
        for (int i = 0; i < All.Length; i++)
        {
            if (ScoringMethodRules.NameMatches(configuredMethod, All[i].Name))
                return All[i];
        }
        return ArmorBiomeMethod.Instance;
    }
}
