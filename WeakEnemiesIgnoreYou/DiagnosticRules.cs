using System.Globalization;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Shared formatting helpers for the optional diagnostic log categories and
/// the method-agnostic context passed to per-method diagnostic formatters.
/// </summary>
internal static class DiagnosticRules
{
    public const string Prefix = "WeakEnemiesIgnoreYou diagnostic: ";

    public struct Context
    {
        public string EnemyName { get; set; }
        public string EnemyBiome { get; set; }
        public int EnemyRank { get; set; }
        public string PlayerName { get; set; }
        public string PlayerBiome { get; set; }
        public int PlayerRank { get; set; }
        public int Margin { get; set; }
        public FearRules.Decision Decision { get; set; }
        public string Reason { get; set; }
    }

    internal static string FormatDecision(FearRules.Decision decision)
    {
        return decision switch
        {
            FearRules.Decision.Fear => "fear",
            FearRules.Decision.Retaliation => "retaliation",
            _ => "vanilla aggressive",
        };
    }

    internal static string FormatEnemyBiome(string biome)
    {
        return string.IsNullOrEmpty(biome) ? "Unknown" : biome;
    }

    internal static string FormatPlayerBiome(string biome)
    {
        return string.IsNullOrEmpty(biome) ? "none" : biome;
    }

    internal static string FormatReason(string reason)
    {
        return string.IsNullOrEmpty(reason) ? "none" : reason;
    }

    internal static string FormatScore(float score)
    {
        return score.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
