using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Binds the method-agnostic Diagnostics options. Method-specific diagnostic
/// options are bound by each scoring method implementation.
/// </summary>
internal static class DiagnosticConfig
{
    public const string Section = "Diagnostics";
    public const string DetailedLogsKey = "DetailedLogs";
    public const string DetailedLogsDescription =
        "When enabled, logs each change of the fear or retaliation decision for a player target. "
        + "The line shows the player's armor biome and rank, the enemy origin biome and rank, "
        + "ArmorBiomeMargin, the scoring method and the decision: fear, retaliation or vanilla "
        + "aggressive, with the reason. It does not change targeting; use it to tune BiomeOrder "
        + "and ArmorBiomeMargin. Only candidates the enemy can sense are evaluated in FindEnemy, "
        + "enemies that can never fear anyone (dead, tamed, excluded boss or excluded dungeon "
        + "enemy) are not logged there, and each enemy/player pair is rechecked at most every "
        + "0.25 s, so a shorter state can be skipped.";

    public static ConfigEntry<bool> DetailedLogs { get; private set; }

    public static void Bind(ConfigFile config)
    {
        DetailedLogs = config.Bind(Section, DetailedLogsKey, false, DetailedLogsDescription);
    }
}
