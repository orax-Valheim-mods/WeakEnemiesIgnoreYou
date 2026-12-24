using System;
using System.Collections.Generic;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure biome progression rules, free of Unity and Valheim types so they can be
/// tested from the command line. The order goes from the weakest biome to the
/// strongest and can be changed through the BiomeOrder setting. Accepted biome
/// names come from the game's live biome list so modded biomes are included.
/// </summary>
internal static class BiomeRules
{
    public const string DefaultOrder =
        "Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth";

    /// <summary>
    /// Returns true when a Heightmap.Biome value is exactly one non-zero bit.
    /// This accepts real biomes, including custom bits added by mods, and
    /// excludes None (0) and composite flags such as All and Land.
    /// </summary>
    public static bool IsSingleBiome(uint value)
    {
        return value != 0 && (value & (value - 1)) == 0;
    }

    /// <summary>
    /// Parses a comma-separated biome order from weakest to strongest. Names
    /// must be present in acceptedBiomes; case, spaces, hyphens and
    /// underscores are ignored. Unknown names, empty entries and duplicates
    /// are rejected.
    /// </summary>
    public static bool TryParseOrder(
        string text,
        IEnumerable<string> acceptedBiomes,
        out string[] order,
        out string error
    )
    {
        order = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "the biome order is empty.";
            return false;
        }

        Dictionary<string, string> accepted = BuildAcceptedMap(acceptedBiomes);
        string[] parts = text.Split(',');
        List<string> result = new List<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string rawPart in parts)
        {
            string part = rawPart.Trim();
            if (part.Length == 0)
            {
                error = "the biome order contains an empty name.";
                return false;
            }

            string key = NormalizeKey(part);
            if (!accepted.TryGetValue(key, out string canonical))
            {
                error = $"unknown biome '{part}'.";
                return false;
            }
            if (!seen.Add(key))
            {
                error = $"duplicate biome '{canonical}'.";
                return false;
            }
            result.Add(canonical);
        }

        order = result.ToArray();
        return true;
    }

    /// <summary>
    /// Returns the position of a biome in the order, 0 for the weakest biome,
    /// or -1 when the biome is unknown or not part of the order. Matching
    /// ignores case, spaces, hyphens and underscores.
    /// </summary>
    public static int GetRank(string[] order, string biomeName)
    {
        if (order == null || !HasNameText(biomeName))
            return -1;
        // Allocation-free comparison per call: biome lookups run on every
        // targeting check, so NormalizeKey must not create strings here.
        for (int i = 0; i < order.Length; i++)
        {
            if (order[i] != null && NormalizedEquals(order[i], biomeName))
                return i;
        }
        return -1;
    }

    private static bool HasNameText(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        for (int i = 0; i < name.Length; i++)
        {
            if (!char.IsWhiteSpace(name[i]) && !IsNameSeparator(name[i]))
                return true;
        }
        return false;
    }

    private static bool NormalizedEquals(string left, string right)
    {
        if (left == null || right == null)
            return false;
        int leftIndex = 0;
        int leftEnd = left.Length - 1;
        while (leftIndex <= leftEnd && char.IsWhiteSpace(left[leftIndex]))
            leftIndex++;
        while (leftEnd >= leftIndex && char.IsWhiteSpace(left[leftEnd]))
            leftEnd--;
        int rightIndex = 0;
        int rightEnd = right.Length - 1;
        while (rightIndex <= rightEnd && char.IsWhiteSpace(right[rightIndex]))
            rightIndex++;
        while (rightEnd >= rightIndex && char.IsWhiteSpace(right[rightEnd]))
            rightEnd--;
        while (true)
        {
            while (leftIndex <= leftEnd && IsNameSeparator(left[leftIndex]))
                leftIndex++;
            while (rightIndex <= rightEnd && IsNameSeparator(right[rightIndex]))
                rightIndex++;
            bool leftDone = leftIndex > leftEnd;
            bool rightDone = rightIndex > rightEnd;
            if (leftDone || rightDone)
                return leftDone && rightDone;
            if (char.ToUpperInvariant(left[leftIndex]) != char.ToUpperInvariant(right[rightIndex]))
                return false;
            leftIndex++;
            rightIndex++;
        }
    }

    private static bool IsNameSeparator(char value)
    {
        return value == ' ' || value == '-' || value == '_';
    }

    private static Dictionary<string, string> BuildAcceptedMap(IEnumerable<string> acceptedBiomes)
    {
        Dictionary<string, string> accepted = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase
        );
        if (acceptedBiomes == null)
            return accepted;
        foreach (string biome in acceptedBiomes)
        {
            if (string.IsNullOrWhiteSpace(biome))
                continue;
            string canonical = biome.Trim();
            string key = NormalizeKey(canonical);
            if (key.Length == 0 || accepted.ContainsKey(key))
                continue;
            accepted[key] = canonical;
        }
        return accepted;
    }

    private static string NormalizeKey(string name)
    {
        if (string.IsNullOrEmpty(name))
            return "";
        return name.Trim().Replace(" ", "").Replace("-", "").Replace("_", "");
    }
}
