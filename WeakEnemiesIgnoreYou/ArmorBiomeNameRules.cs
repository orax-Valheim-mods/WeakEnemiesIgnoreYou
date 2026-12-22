using System;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure mode names and normalization for ArmorBiomeLocalizedNames, which
/// selects how biome names are shown in the on-screen ArmorBiome messages.
/// </summary>
internal static class ArmorBiomeNameRules
{
    public const string BiomeOrderMode = "BiomeOrder";
    public const string EnglishMode = "English";
    public const string LocalizedMode = "Localized";
    public const string DefaultMode = LocalizedMode;

    public static readonly string[] ModeNames = { BiomeOrderMode, EnglishMode, LocalizedMode };

    /// <summary>
    /// Returns the canonical mode name for a configured value, ignoring case
    /// and outer spaces. The legacy boolean values true and false map to
    /// Localized and BiomeOrder. Missing or unknown values use Localized.
    /// </summary>
    public static string NormalizeMode(string configuredMode)
    {
        string value = configuredMode != null ? configuredMode.Trim() : "";
        if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
            return LocalizedMode;
        if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
            return BiomeOrderMode;
        for (int i = 0; i < ModeNames.Length; i++)
        {
            if (string.Equals(value, ModeNames[i], StringComparison.OrdinalIgnoreCase))
                return ModeNames[i];
        }
        return DefaultMode;
    }

    /// <summary>
    /// True when the configured value is a legacy boolean from the old
    /// checkbox option.
    /// </summary>
    public static bool IsLegacyBoolean(string configuredMode)
    {
        string value = configuredMode != null ? configuredMode.Trim() : "";
        return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase);
    }
}
