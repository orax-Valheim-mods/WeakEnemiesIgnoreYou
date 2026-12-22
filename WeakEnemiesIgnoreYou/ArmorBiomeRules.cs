using System;
using System.Collections.Generic;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure rules for the ArmorBiome scoring method. Equipped armor recipes give
/// their ingredient prefab names, the dynamic ingredient index resolves each
/// ingredient to the lowest biome where it is obtained, and the highest biome
/// among the equipped pieces is compared with the enemy origin biome through
/// BiomeOrder. No Unity or Valheim type is referenced here.
/// </summary>
internal readonly struct ArmorBiomeRecipeRequirement
{
    public ArmorBiomeRecipeRequirement(string itemName, bool isUpgrader)
    {
        ItemName = itemName;
        IsUpgrader = isUpgrader;
    }

    public string ItemName { get; }
    public bool IsUpgrader { get; }
}

internal sealed class ArmorBiomeEquippedItem
{
    public string PieceName;
    public GearRules.ItemCategory Category;
    public string[] Ingredients;
}

internal static class ArmorBiomeRules
{
    // Ingredients whose only vanilla sources are dungeon or location prefabs.
    // Those prefabs are SoftReference assets loaded on demand, so their drops
    // are not in the always loaded vegetation, spawn, plant or conversion data.
    // The value is the main progression biome where the ingredient is obtained.
    private static readonly Dictionary<string, string> LocationFallbackBiomes = new Dictionary<
        string,
        string
    >(StringComparer.OrdinalIgnoreCase)
    {
        { "BoneFragments", "Meadows" },
        { "CrownJewel", "DeepNorth" },
        { "Fish4_cave", "Ocean" },
        { "GoldOre", "DeepNorth" },
        { "TrophyCultist", "Mountain" },
        { "WolfHairBundle", "Mountain" },
    };

    /// <summary>
    /// Trims a prefab name and removes a trailing (Clone) suffix, or returns
    /// null when the result is empty.
    /// </summary>
    public static string NormalizePrefabName(string prefabName)
    {
        if (string.IsNullOrWhiteSpace(prefabName))
            return null;
        string name = prefabName.Trim();
        if (name.EndsWith("(Clone)", StringComparison.Ordinal))
            name = name.Substring(0, name.Length - 7).Trim();
        return name.Length == 0 ? null : name;
    }

    /// <summary>
    /// Returns the fallback biome for an ingredient whose only sources are
    /// dungeon or location prefabs, or null when it is not a fallback item.
    /// </summary>
    public static string GetLocationFallbackBiome(string prefabName)
    {
        string name = NormalizePrefabName(prefabName);
        if (name == null)
            return null;
        return LocationFallbackBiomes.TryGetValue(name, out string biome) ? biome : null;
    }

    /// <summary>
    /// Returns the lowest biome from biomes according to order, or null when
    /// no biome has a rank in order.
    /// </summary>
    public static string GetLowestBiome(IEnumerable<string> biomes, string[] order)
    {
        if (biomes == null || order == null || order.Length == 0)
            return null;
        string best = null;
        int bestRank = int.MaxValue;
        foreach (string biome in biomes)
        {
            int rank = BiomeRules.GetRank(order, biome);
            if (rank < 0 || rank >= bestRank)
                continue;
            bestRank = rank;
            best = order[rank] ?? biome;
        }
        return best;
    }

    /// <summary>
    /// Returns the highest biome from biomes according to order, or null when
    /// no biome has a rank in order.
    /// </summary>
    public static string GetHighestBiome(IEnumerable<string> biomes, string[] order)
    {
        if (biomes == null || order == null || order.Length == 0)
            return null;
        string best = null;
        int bestRank = -1;
        foreach (string biome in biomes)
        {
            int rank = BiomeRules.GetRank(order, biome);
            if (rank > bestRank)
            {
                bestRank = rank;
                best = order[rank] ?? biome;
            }
        }
        return best;
    }

    /// <summary>
    /// True when the player severity rank is at least margin tiers above the
    /// enemy biome rank. Unknown ranks (-1) never count; negative margins are
    /// treated as 0.
    /// </summary>
    public static bool IsStronger(int playerBiomeRank, int enemyBiomeRank, int margin)
    {
        if (playerBiomeRank < 0 || enemyBiomeRank < 0)
            return false;
        if (margin < 0)
            margin = 0;
        return playerBiomeRank - enemyBiomeRank >= margin;
    }

    /// <summary>
    /// Splits the biomes in order into the biomes where enemies are not
    /// aggressive and the biomes where enemies are aggressive for the given
    /// player armor rank and margin.
    /// </summary>
    public static void PartitionBiomes(
        string[] order,
        int playerBiomeRank,
        int margin,
        out string[] nonAggressive,
        out string[] aggressive
    )
    {
        if (order == null || order.Length == 0)
        {
            nonAggressive = Array.Empty<string>();
            aggressive = Array.Empty<string>();
            return;
        }
        List<string> nonAggressiveList = new List<string>();
        List<string> aggressiveList = new List<string>();
        for (int i = 0; i < order.Length; i++)
        {
            if (IsStronger(playerBiomeRank, i, margin))
                nonAggressiveList.Add(order[i]);
            else
                aggressiveList.Add(order[i]);
        }
        nonAggressive = nonAggressiveList.ToArray();
        aggressive = aggressiveList.ToArray();
    }

    /// <summary>
    /// Returns the ArmorBiome diagnostic failure reason when the player is
    /// not stronger, or null when the player is stronger.
    /// </summary>
    public static string GetFailureReason(int playerBiomeRank, int enemyBiomeRank, int margin)
    {
        if (playerBiomeRank < 0)
            return "unknown armor biome";
        if (enemyBiomeRank < 0)
            return "unknown enemy origin biome";
        if (!IsStronger(playerBiomeRank, enemyBiomeRank, margin))
            return "armor margin not reached";
        return null;
    }

    /// <summary>
    /// Adds the non-upgrader recipe requirement names to ingredients. Null,
    /// empty and upgrader requirements are skipped and names are normalized.
    /// </summary>
    public static void AddRecipeIngredients(
        HashSet<string> ingredients,
        IEnumerable<ArmorBiomeRecipeRequirement> requirements
    )
    {
        if (ingredients == null || requirements == null)
            return;
        foreach (ArmorBiomeRecipeRequirement requirement in requirements)
        {
            if (requirement.IsUpgrader)
                continue;
            string name = NormalizePrefabName(requirement.ItemName);
            if (name != null)
                ingredients.Add(name);
        }
    }

    /// <summary>
    /// Records a product recipe in the ingredient index, skipping null,
    /// empty and upgrader requirements and normalizing prefab names.
    /// </summary>
    public static void AddRecipeToIndex(
        IngredientBiomeIndex index,
        string productName,
        IEnumerable<ArmorBiomeRecipeRequirement> requirements
    )
    {
        string product = NormalizePrefabName(productName);
        if (index == null || product == null || requirements == null)
            return;
        HashSet<string> ingredients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddRecipeIngredients(ingredients, requirements);
        foreach (string ingredient in ingredients)
            index.AddRecipeIngredient(product, ingredient);
    }

    /// <summary>
    /// Resolves one equipped armor piece: each ingredient goes to its lowest
    /// biome in order and the piece keeps the highest biome of its ingredients.
    /// </summary>
    public static ArmorBiomeDiagnosticRules.ArmorPieceEntry ResolveArmorPiece(
        string pieceName,
        IEnumerable<string> ingredients,
        IngredientBiomeIndex index,
        string[] order
    )
    {
        List<string> ingredientNames = new List<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (ingredients != null)
        {
            foreach (string ingredient in ingredients)
            {
                string name = NormalizePrefabName(ingredient);
                if (name != null && seen.Add(name))
                    ingredientNames.Add(name);
            }
        }
        ingredientNames.Sort(StringComparer.OrdinalIgnoreCase);
        ArmorBiomeDiagnosticRules.ArmorIngredientEntry[] ingredientEntries =
            new ArmorBiomeDiagnosticRules.ArmorIngredientEntry[ingredientNames.Count];
        HashSet<string> pieceBiomes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < ingredientNames.Count; i++)
        {
            string ingredientName = ingredientNames[i];
            string biome = index != null ? index.ResolvePrimaryBiome(ingredientName, order) : null;
            ingredientEntries[i] = new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
            {
                Ingredient = ingredientName,
                Biome = biome,
            };
            if (!string.IsNullOrEmpty(biome))
                pieceBiomes.Add(biome);
        }
        return new ArmorBiomeDiagnosticRules.ArmorPieceEntry
        {
            Piece = pieceName,
            Biome = GetHighestBiome(pieceBiomes, order),
            Ingredients = ingredientEntries,
        };
    }

    /// <summary>
    /// Builds the sorted armor piece entries for the equipped items and
    /// returns the highest piece biome. Only items whose category is Armor are
    /// kept; other equipped items are ignored.
    /// </summary>
    public static ArmorBiomeDiagnosticRules.ArmorPieceEntry[] BuildArmorPieces(
        IEnumerable<ArmorBiomeEquippedItem> equippedItems,
        IngredientBiomeIndex index,
        string[] order,
        out string biome
    )
    {
        List<ArmorBiomeDiagnosticRules.ArmorPieceEntry> pieces =
            new List<ArmorBiomeDiagnosticRules.ArmorPieceEntry>();
        if (equippedItems != null)
        {
            foreach (ArmorBiomeEquippedItem item in equippedItems)
            {
                if (item == null || item.Category != GearRules.ItemCategory.Armor)
                    continue;
                string pieceName = NormalizePrefabName(item.PieceName) ?? "Unknown";
                pieces.Add(ResolveArmorPiece(pieceName, item.Ingredients, index, order));
            }
        }
        pieces.Sort(
            (left, right) =>
                StringComparer.OrdinalIgnoreCase.Compare(left.Piece ?? "", right.Piece ?? "")
        );
        HashSet<string> armorBiomes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ArmorBiomeDiagnosticRules.ArmorPieceEntry piece in pieces)
        {
            if (!string.IsNullOrEmpty(piece.Biome))
                armorBiomes.Add(piece.Biome);
        }
        biome = GetHighestBiome(armorBiomes, order);
        return pieces.ToArray();
    }
}
