using System;
using System.Collections.Generic;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure formatting rules for the on-screen biome aggression message shown
/// when the local player's equipped armor changes while ArmorBiome is
/// selected.
/// </summary>
internal static class ArmorBiomeMessageRules
{
    public const string BiomeListPlaceholder = "{biomes}";
    public const string DefaultNonAggressiveTemplate = "Non-aggressive biomes: {biomes}";
    public const string DefaultAggressiveTemplate = "Aggressive biomes: {biomes}";

    /// <summary>
    /// Formats the two-line message listing the biomes where enemies are not
    /// aggressive and the biomes where enemies are aggressive. Empty lists use
    /// "none".
    /// </summary>
    public static string FormatBiomeMessage(int playerBiomeRank, int margin, string[] order)
    {
        return FormatBiomeMessage(playerBiomeRank, margin, order, null);
    }

    /// <summary>
    /// Formats the two-line message and optionally maps each canonical biome
    /// name for display through localizeBiome. The partition and ranks always
    /// use the canonical names in order; a null, empty or blank localized name
    /// falls back to the canonical name.
    /// </summary>
    public static string FormatBiomeMessage(
        int playerBiomeRank,
        int margin,
        string[] order,
        Func<string, string> localizeBiome
    )
    {
        return FormatBiomeMessage(
            playerBiomeRank,
            margin,
            order,
            localizeBiome,
            DefaultNonAggressiveTemplate,
            DefaultAggressiveTemplate
        );
    }

    /// <summary>
    /// Formats the two-line message with configurable line templates. Each
    /// template replaces the {biomes} placeholder with the formatted biome
    /// list. A null, empty or blank template uses the default template for
    /// that line; a template without the placeholder is shown as configured.
    /// </summary>
    public static string FormatBiomeMessage(
        int playerBiomeRank,
        int margin,
        string[] order,
        Func<string, string> localizeBiome,
        string nonAggressiveTemplate,
        string aggressiveTemplate
    )
    {
        ArmorBiomeRules.PartitionBiomes(
            order,
            playerBiomeRank,
            margin,
            out string[] nonAggressive,
            out string[] aggressive
        );
        string nonAggressiveLine = FormatMessageLine(
            nonAggressiveTemplate,
            FormatBiomeList(nonAggressive, localizeBiome),
            DefaultNonAggressiveTemplate
        );
        string aggressiveLine = FormatMessageLine(
            aggressiveTemplate,
            FormatBiomeList(aggressive, localizeBiome),
            DefaultAggressiveTemplate
        );
        return nonAggressiveLine + "\n" + aggressiveLine;
    }

    /// <summary>
    /// Builds the armor-change message state signature from the final biome,
    /// sorted piece names and biomes, and the live message settings signature.
    /// The message is shown again when any of those values change.
    /// </summary>
    public static string GetArmorMessageSignature(
        string biome,
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] pieces,
        string settingsSignature
    )
    {
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] entries =
            pieces ?? Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>();
        List<string> parts = new List<string>(entries.Length + 2);
        parts.Add(biome ?? "");
        for (int i = 0; i < entries.Length; i++)
            parts.Add($"{entries[i].Piece ?? ""}={entries[i].Biome ?? ""}");
        parts.Add(settingsSignature ?? "");
        return string.Join("|", parts);
    }

    private static string FormatMessageLine(string template, string biomes, string defaultTemplate)
    {
        string effective = string.IsNullOrWhiteSpace(template) ? defaultTemplate : template;
        return effective.IndexOf(BiomeListPlaceholder, StringComparison.Ordinal) >= 0
            ? effective.Replace(BiomeListPlaceholder, biomes)
            : effective;
    }

    private static string FormatBiomeList(string[] biomes, Func<string, string> localizeBiome)
    {
        if (biomes == null || biomes.Length == 0)
            return "none";
        string result = "";
        for (int i = 0; i < biomes.Length; i++)
        {
            if (i > 0)
                result += ", ";
            string biome = biomes[i];
            if (string.IsNullOrWhiteSpace(biome))
            {
                result += "none";
                continue;
            }
            string localized = localizeBiome != null ? localizeBiome(biome) : null;
            result += string.IsNullOrWhiteSpace(localized) ? biome : localized;
        }
        return result;
    }
}
