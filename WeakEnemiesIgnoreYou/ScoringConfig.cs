using System;
using System.Globalization;
using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Binds the [Scoring] ScoreMethod selector and the shared scoring cache delay,
/// and delegates the per-method configuration and diagnostics bindings to each
/// registered scoring method.
/// </summary>
internal static class ScoringConfig
{
    public const string Section = "Scoring";
    public const string MethodKey = "ScoreMethod";
    public const string CacheDurationKey = "ScoringCacheDuration";
    public const float DefaultCacheDuration = 1f;
    public const float MinCacheDuration = 0.05f;
    public const float MaxCacheDuration = 10f;
    public const string CacheDurationDescription =
        "Time in seconds a cached scoring result is kept before the mod reads equipment and "
        + "character stats again. Applies to gear scores (ScoreFormula), armor biome results "
        + "(ArmorBiome), Crown of Valheim state and the cached check for an uncrowned loaded "
        + "player. Equipping or unequipping an item on the local player refreshes the local player "
        + "at once; a change in the loaded players drops that check at once; other changes, such "
        + "as another mod changing equipped items directly, enemy health or replicated remote "
        + "equipment, apply after at most this delay. Lower values update faster and do more "
        + "work. Default 1. Shown as a 0.05 to 10 slider; values outside the range are clamped.";
    public const string MethodDescription =
        "Scoring method used to decide whether an enemy fears the player. ArmorBiome "
        + "(default) ignores ScoreFormula and uses the highest biome among the recipes "
        + "of the equipped armor pieces, BiomeOrder and ArmorBiomeMargin. ScoreFormula "
        + "compares the gear scores computed by ScoreFormula for players and EnemyScoreFormula "
        + "for enemies.";

    public static ConfigEntry<string> Method { get; private set; }
    public static ConfigEntry<float> CacheDuration { get; private set; }

    private static string _resolvedMethodText;
    private static IScoringMethod _resolvedMethod;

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
        CacheDuration = config.Bind(
            Section,
            CacheDurationKey,
            DefaultCacheDuration,
            new ConfigDescription(
                CacheDurationDescription,
                new AcceptableValueRange<float>(MinCacheDuration, MaxCacheDuration)
            )
        );
        for (int i = 0; i < ScoringMethods.All.Length; i++)
            ScoringMethods.All[i].BindConfig(config, knownBiomes);
        for (int i = 0; i < ScoringMethods.All.Length; i++)
            ScoringMethods.All[i].BindDiagnostics(config);
    }

    public static IScoringMethod ResolveCurrentMethod()
    {
        string configured = Method != null ? Method.Value : null;
        if (
            _resolvedMethod != null
            && string.Equals(configured, _resolvedMethodText, StringComparison.Ordinal)
        )
            return _resolvedMethod;
        _resolvedMethodText = configured;
        _resolvedMethod = ScoringMethods.Resolve(configured);
        return _resolvedMethod;
    }

    /// <summary>
    /// Returns how long a scoring cache entry stays valid before the mod
    /// reads equipment and character stats again. Falls back to the default
    /// when the config entry is absent and clamps manual or invalid values to
    /// the slider range.
    /// </summary>
    public static float GetCacheDuration()
    {
        float value = CacheDuration != null ? CacheDuration.Value : DefaultCacheDuration;
        if (float.IsNaN(value))
            return DefaultCacheDuration;
        if (value < MinCacheDuration)
            return MinCacheDuration;
        if (value > MaxCacheDuration)
            return MaxCacheDuration;
        return value;
    }

    public static string FormatLogFields()
    {
        string result =
            $"ScoringCacheDuration={GetCacheDuration().ToString("0.###", CultureInfo.InvariantCulture)}";
        for (int i = 0; i < ScoringMethods.All.Length; i++)
            result += $", {ScoringMethods.All[i].FormatLogFields()}";
        return result;
    }
}
