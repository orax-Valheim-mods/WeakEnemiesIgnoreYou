using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Binds the [Scoring] ScoreMethod selector and delegates the per-method
/// configuration and diagnostics bindings to each registered scoring method.
/// </summary>
internal static class ScoringConfig
{
    public const string Section = "Scoring";
    public const string MethodKey = "ScoreMethod";
    public const string MethodDescription =
        "Scoring method used to decide whether an enemy fears the player. ArmorBiome "
        + "(default) ignores ScoreFormula and uses the highest biome among the recipes "
        + "of the equipped armor pieces, BiomeOrder and ArmorBiomeMargin. ScoreFormula "
        + "compares the gear scores computed by ScoreFormula for players and EnemyScoreFormula "
        + "for enemies.";

    public static ConfigEntry<string> Method { get; private set; }

    public static void Bind(ConfigFile config, string[] knownBiomes)
    {
        Method = config.Bind(
            Section,
            MethodKey,
            ScoringMethodRules.DefaultMethod,
            new ConfigDescription(
                MethodDescription,
                new AcceptableValueList<string>(ScoringMethodRules.MethodNames)
            )
        );
        for (int i = 0; i < ScoringMethods.All.Length; i++)
            ScoringMethods.All[i].BindConfig(config, knownBiomes);
        for (int i = 0; i < ScoringMethods.All.Length; i++)
            ScoringMethods.All[i].BindDiagnostics(config);
    }

    public static IScoringMethod ResolveCurrentMethod()
    {
        return ScoringMethods.Resolve(Method != null ? Method.Value : null);
    }

    public static string FormatLogFields()
    {
        string result = "";
        for (int i = 0; i < ScoringMethods.All.Length; i++)
        {
            if (i > 0)
                result += ", ";
            result += ScoringMethods.All[i].FormatLogFields();
        }
        return result;
    }
}
