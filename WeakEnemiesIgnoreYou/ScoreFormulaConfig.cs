using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Owns the [Scoring] ScoreFormula and EnemyScoreFormula options and removes
/// the old General ScoreFormula entry.
/// </summary>
internal static class ScoreFormulaConfig
{
    public const string Section = "Scoring";
    public const string Key = "ScoreFormula";
    public const string EnemyKey = "EnemyScoreFormula";
    public const string LegacySection = "General";
    private const string PlaceholderLines =
        "Placeholders:\n"
        + "{armor} (sum of armor pieces)\n"
        + "{weapon} (best weapon damage)\n"
        + "{health} (total health)\n"
        + "{stamina} (total stamina)\n"
        + "{eitr} (total Eitr).";
    private const string EnemyPlaceholderLines =
        "Placeholders:\n"
        + "{armor} (sum of armor pieces)\n"
        + "{weapon} (best weapon damage)\n"
        + "{level} (star level, 1 for no stars)\n"
        + "{health} (total health).";
    public const string Description =
        "Formula used to compute the gear score of players when ScoreMethod is ScoreFormula. "
        + "The formula uses +, -, *, /, %, parentheses and functions such as Round, Pow, Max, "
        + "Min, Abs, Sqrt, Floor and Ceiling.\n"
        + PlaceholderLines;
    public const string EnemyDescription =
        "Formula used to compute the gear score of enemies when ScoreMethod is ScoreFormula. "
        + "Cannot be empty; an empty or invalid value logs a warning and uses the default formula. "
        + "Enemies have no stamina or Eitr, so {stamina} and {eitr} are not allowed. "
        + "The formula uses +, -, *, /, %, parentheses and functions such as Round, Pow, Max, "
        + "Min, Abs, Sqrt, Floor and Ceiling.\n"
        + EnemyPlaceholderLines;

    public static ConfigEntry<string> Entry { get; private set; }
    public static ConfigEntry<string> EnemyEntry { get; private set; }

    public static void Bind(ConfigFile config)
    {
        string legacyFormula = TakeLegacyFormula(config);
        string defaultValue = string.IsNullOrWhiteSpace(legacyFormula)
            ? FormulaRules.DefaultFormula
            : legacyFormula;
        Entry = config.Bind(Section, Key, defaultValue, Description);
        EnemyEntry = config.Bind(
            Section,
            EnemyKey,
            FormulaRules.DefaultEnemyFormula,
            EnemyDescription
        );
    }

    /// <summary>
    /// Moves ScoreFormula created by older versions from the General section
    /// to the Scoring section. Returns the legacy formula value, or an empty
    /// string when none exists. The legacy entry is removed so the config
    /// file has no duplicate ScoreFormula keys.
    /// </summary>
    private static string TakeLegacyFormula(ConfigFile config)
    {
        if (!LegacyConfigMigration.TryTake(config, LegacySection, Key, "", out string formula))
            return "";
        return formula;
    }
}
