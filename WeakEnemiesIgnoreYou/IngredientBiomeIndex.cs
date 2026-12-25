using System;
using System.Collections.Generic;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Dynamic ingredient origin graph built from the running game data. Direct
/// sources store the biomes of open-world resources (vegetation, spawns,
/// plants and beehives), conversion sources store smelter, fermenter and
/// cooking station inputs, and recipe sources store recipe requirements.
/// Resolving an ingredient walks conversions and recipes and unions the direct
/// biomes and the location fallback biomes. No Unity or Valheim type is
/// referenced here.
/// </summary>
internal sealed class IngredientBiomeIndex
{
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

    private readonly Dictionary<string, HashSet<string>> _directBiomes = new Dictionary<
        string,
        HashSet<string>
    >(NameComparer);

    private readonly Dictionary<string, HashSet<string>> _conversionSources = new Dictionary<
        string,
        HashSet<string>
    >(NameComparer);

    private readonly Dictionary<string, HashSet<string>> _recipeIngredients = new Dictionary<
        string,
        HashSet<string>
    >(NameComparer);

    private readonly Dictionary<string, HashSet<string>> _resolved = new Dictionary<
        string,
        HashSet<string>
    >(NameComparer);

    /// <summary>
    /// Adds a biome where an item is directly obtained in the open world.
    /// </summary>
    public void AddDirectSource(string itemName, string biome)
    {
        AddLink(_directBiomes, itemName, biome);
    }

    /// <summary>
    /// Adds all biomes where an item is directly obtained in the open world.
    /// </summary>
    public void AddDirectSources(string itemName, IEnumerable<string> biomes)
    {
        if (biomes == null)
            return;
        foreach (string biome in biomes)
            AddDirectSource(itemName, biome);
    }

    /// <summary>
    /// Records that a station conversion produces outputName from inputName,
    /// for example Iron from IronOre or IronScrap.
    /// </summary>
    public void AddConversionSource(string outputName, string inputName)
    {
        AddLink(_conversionSources, outputName, inputName);
    }

    /// <summary>
    /// Records that a recipe for productName requires ingredientName.
    /// </summary>
    public void AddRecipeIngredient(string productName, string ingredientName)
    {
        AddLink(_recipeIngredients, productName, ingredientName);
    }

    /// <summary>
    /// Returns a copy of every biome where an ingredient can be obtained,
    /// following recipes and station conversions recursively, or an empty set
    /// when the ingredient is unknown. The result is cached until a source is
    /// added; callers get a copy so they cannot modify the cache.
    /// </summary>
    public HashSet<string> ResolveBiomes(string ingredientName)
    {
        string start = ArmorBiomeRules.NormalizePrefabName(ingredientName);
        if (start == null)
            return new HashSet<string>(NameComparer);
        return new HashSet<string>(ResolveCached(start), NameComparer);
    }

    /// <summary>
    /// Returns the lowest biome in order where an ingredient can be obtained,
    /// or null when the ingredient is unknown or absent from the order. Reads
    /// the cached set directly without copying it; callers must not modify it.
    /// </summary>
    public string ResolvePrimaryBiome(string ingredientName, string[] order)
    {
        string start = ArmorBiomeRules.NormalizePrefabName(ingredientName);
        if (start == null)
            return null;
        return ArmorBiomeRules.GetLowestBiome(ResolveCached(start), order);
    }

    /// <summary>
    /// Returns the cached biome set of a normalized ingredient name, walking
    /// conversions and recipes once when the entry is missing. The returned
    /// set belongs to the cache and must only be read.
    /// </summary>
    private HashSet<string> ResolveCached(string start)
    {
        if (_resolved.TryGetValue(start, out HashSet<string> cached))
            return cached;
        HashSet<string> result = new HashSet<string>(NameComparer);
        HashSet<string> visited = new HashSet<string>(NameComparer);
        Stack<string> pending = new Stack<string>();
        pending.Push(start);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            if (!visited.Add(current))
                continue;
            string fallback = ArmorBiomeRules.GetLocationFallbackBiome(current);
            if (fallback != null)
                result.Add(fallback);
            if (_directBiomes.TryGetValue(current, out HashSet<string> direct))
                result.UnionWith(direct);
            if (_conversionSources.TryGetValue(current, out HashSet<string> conversionInputs))
            {
                foreach (string input in conversionInputs)
                    pending.Push(input);
            }
            if (_recipeIngredients.TryGetValue(current, out HashSet<string> recipeInputs))
            {
                foreach (string input in recipeInputs)
                    pending.Push(input);
            }
        }
        _resolved[start] = result;
        return result;
    }

    private void AddLink(
        Dictionary<string, HashSet<string>> links,
        string keyName,
        string valueName
    )
    {
        string key = ArmorBiomeRules.NormalizePrefabName(keyName);
        string value = ArmorBiomeRules.NormalizePrefabName(valueName);
        if (key == null || value == null)
            return;
        if (!links.TryGetValue(key, out HashSet<string> values))
        {
            values = new HashSet<string>(NameComparer);
            links[key] = values;
        }
        if (values.Add(value))
            _resolved.Clear();
    }
}
