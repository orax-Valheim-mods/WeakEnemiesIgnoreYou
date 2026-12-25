using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Reads biome names from the running game instead of hardcoding them. Mods
/// can add new biomes to Heightmap.Biome through Harmony patches on
/// Enum.GetNames, Enum.Parse and Enum.GetName (for example Expand World Data
/// or BiomesJungle), and BiomeManager-style mods keep custom biomes in their
/// own registry, so the catalog reads both the enum and the BiomeManager list.
/// </summary>
internal static class BiomeCatalog
{
    private const string BiomeManagerListKey = "BiomeManager_List_v3";
    private const string BiomeManagerTypeName = "BiomeManager.BiomeManager";
    private const string LocalizationAssetName = "localization";
    private const string EnglishLanguageName = "English";
    private const string BiomeKeyPrefix = "biome_";
    private static Type _biomeManagerType;
    private static Type _biomeDataFieldType;
    private static FieldInfo _biomeDataField;
    private static bool _biomeDataFieldResolved;
    private static Dictionary<string, string> _englishBiomeNames;
    private static Dictionary<Heightmap.Biome, string> _biomeManagerDisplayNames;
    private static bool _biomeManagerDisplayNamesResolved;

    /// <summary>
    /// Returns the named single-bit biomes of Heightmap.Biome, sorted by name.
    /// Composite flags such as All and Land and the empty None value are
    /// excluded. Custom biomes exposed by BiomeManager mods (for example the
    /// Jungle biome from BiomesJungle) are added with their display name. A
    /// name returned by Enum.GetNames that Enum.Parse cannot parse is kept
    /// because a mod exposed it as a biome name.
    /// </summary>
    public static string[] GetKnownBiomeNames()
    {
        // The catalog refresh also invalidates the BiomeManager display-name
        // cache, so a biome registered or renamed by another mod is picked up
        // on the next refresh.
        _biomeManagerDisplayNames = null;
        _biomeManagerDisplayNamesResolved = false;
        List<string> names = new List<string>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Enum.GetNames(typeof(Heightmap.Biome)))
        {
            if (string.IsNullOrWhiteSpace(name) || !IsSingleBiome(name))
                continue;
            if (seen.Add(name))
                names.Add(name);
        }
        foreach (string name in GetBiomeManagerCustomBiomeNames())
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            if (seen.Add(name))
                names.Add(name);
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names.ToArray();
    }

    /// <summary>
    /// Resolves the name of a biome flag through BiomeManager's custom biome
    /// data first (so display names such as Jungle are used), then
    /// Enum.GetName, which mods can patch to return custom biome names, and
    /// falls back to the numeric enum text when the value has no name.
    /// </summary>
    public static string GetBiomeName(Heightmap.Biome biome)
    {
        string displayName = GetBiomeManagerDisplayName(biome);
        if (!string.IsNullOrWhiteSpace(displayName))
            return displayName.Trim();

        string name = Enum.GetName(typeof(Heightmap.Biome), biome);
        if (
            !string.IsNullOrEmpty(name)
            && !(
                string.Equals(name, "None", StringComparison.OrdinalIgnoreCase)
                && biome != Heightmap.Biome.None
            )
        )
            return name;
        return biome.ToString();
    }

    /// <summary>
    /// Returns the display name of a biome in the current game language through
    /// Valheim's Localization lookup, using the $biome_&lt;lowercase name&gt; key
    /// (for example $biome_blackforest). Returns the original name when
    /// Localization is unavailable or has no translation for the biome; missing
    /// keys come back as [biome_&lt;name&gt;].
    /// </summary>
    public static string GetLocalizedBiomeName(string biomeName)
    {
        if (string.IsNullOrWhiteSpace(biomeName))
            return biomeName;
        Localization localization = Localization.instance;
        if (localization == null)
            return biomeName;
        string biomeKey = "biome_" + biomeName.Trim().ToLowerInvariant();
        string key = "$" + biomeKey;
        string localized;
        try
        {
            localized = localization.Localize(key);
        }
        catch (Exception)
        {
            return biomeName;
        }
        if (
            string.IsNullOrWhiteSpace(localized)
            || string.Equals(localized, key, StringComparison.Ordinal)
            || string.Equals(localized, "[" + biomeKey + "]", StringComparison.Ordinal)
        )
            return biomeName;
        return localized;
    }

    /// <summary>
    /// Returns the English display name of a biome from Valheim's localization
    /// asset, using the biome_&lt;lowercase name&gt; key (for example
    /// biome_blackforest). Returns the original name when the localization asset
    /// is unavailable or has no English name for the biome.
    /// </summary>
    public static string GetEnglishBiomeName(string biomeName)
    {
        if (string.IsNullOrWhiteSpace(biomeName))
            return biomeName;
        string key = BiomeKeyPrefix + biomeName.Trim().ToLowerInvariant();
        Dictionary<string, string> names = GetEnglishBiomeNames();
        if (names.TryGetValue(key, out string english) && !string.IsNullOrWhiteSpace(english))
            return english;
        return biomeName;
    }

    private static Dictionary<string, string> GetEnglishBiomeNames()
    {
        if (_englishBiomeNames != null)
            return _englishBiomeNames;
        Dictionary<string, string> names = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase
        );
        try
        {
            TextAsset asset = Resources.Load<TextAsset>(LocalizationAssetName);
            if (asset != null && !string.IsNullOrEmpty(asset.text))
                ParseEnglishBiomeNames(asset.text, names);
        }
        catch (Exception) { }
        _englishBiomeNames = names;
        return _englishBiomeNames;
    }

    private static void ParseEnglishBiomeNames(string csv, Dictionary<string, string> names)
    {
        if (string.IsNullOrEmpty(csv) || names == null)
            return;
        List<string> row = new List<string>();
        string field = "";
        bool inQuotes = false;
        bool firstRow = true;
        int englishColumn = 1;
        for (int i = 0; i <= csv.Length; i++)
        {
            char c = i < csv.Length ? csv[i] : '\n';
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        field += '"';
                        i++;
                    }
                    else
                        inQuotes = false;
                }
                else
                    field += c;
                continue;
            }
            if (c == '"')
            {
                inQuotes = true;
                continue;
            }
            if (c == ',')
            {
                row.Add(field);
                field = "";
                continue;
            }
            if (c == '\r')
                continue;
            if (c != '\n')
            {
                field += c;
                continue;
            }
            if (field.Length == 0 && row.Count == 0)
                continue;
            row.Add(field);
            field = "";
            if (firstRow)
            {
                englishColumn = FindEnglishColumn(row);
                firstRow = false;
            }
            else
                AddEnglishBiomeName(row, englishColumn, names);
            row = new List<string>();
        }
    }

    private static int FindEnglishColumn(List<string> header)
    {
        for (int i = 0; i < header.Count; i++)
        {
            if (
                string.Equals(
                    header[i].Trim(),
                    EnglishLanguageName,
                    StringComparison.OrdinalIgnoreCase
                )
            )
                return i;
        }
        return 1;
    }

    private static void AddEnglishBiomeName(
        List<string> row,
        int englishColumn,
        Dictionary<string, string> names
    )
    {
        if (row.Count == 0 || row.Count <= englishColumn)
            return;
        string key = row[0].Trim();
        if (!key.StartsWith(BiomeKeyPrefix, StringComparison.OrdinalIgnoreCase))
            return;
        string english = row[englishColumn].Trim();
        if (string.IsNullOrWhiteSpace(english) || names.ContainsKey(key))
            return;
        names[key] = english;
    }

    private static bool IsSingleBiome(string name)
    {
        Heightmap.Biome biome;
        try
        {
            biome = (Heightmap.Biome)Enum.Parse(typeof(Heightmap.Biome), name, false);
        }
        catch (ArgumentException)
        {
            return true;
        }
        return BiomeRules.IsSingleBiome((uint)biome);
    }

    private static List<string> GetBiomeManagerCustomBiomeNames()
    {
        List<string> names = new List<string>();
        try
        {
            object sharedList = AppDomain.CurrentDomain.GetData(BiomeManagerListKey);
            if (sharedList is IEnumerable entries)
            {
                foreach (object entry in entries)
                    AddCustomBiomeName(names, entry);
            }
        }
        catch (Exception) { }

        FieldInfo dataField = GetBiomeDataField();
        if (dataField != null)
        {
            try
            {
                if (dataField.GetValue(null) is IDictionary data)
                {
                    foreach (DictionaryEntry entry in data)
                        AddCustomBiomeName(names, entry.Value);
                }
            }
            catch (Exception) { }
        }
        return names;
    }

    private static string GetBiomeManagerDisplayName(Heightmap.Biome biome)
    {
        if (!_biomeManagerDisplayNamesResolved)
            ResolveBiomeManagerDisplayNames();
        if (
            _biomeManagerDisplayNames != null
            && _biomeManagerDisplayNames.TryGetValue(biome, out string displayName)
        )
            return displayName;
        return null;
    }

    /// <summary>
    /// Reads the BiomeManager BiomeData dictionary once through reflection and
    /// caches each custom biome display name by biome flag, so GetBiomeName no
    /// longer walks the whole dictionary on every call. An installed manager
    /// with data that is not built yet is retried on the next call; an absent
    /// manager is remembered until the next catalog refresh.
    /// </summary>
    private static void ResolveBiomeManagerDisplayNames()
    {
        FieldInfo dataField = GetBiomeDataField();
        if (dataField == null)
        {
            _biomeManagerDisplayNames = null;
            _biomeManagerDisplayNamesResolved = true;
            return;
        }
        Dictionary<Heightmap.Biome, string> names = new Dictionary<Heightmap.Biome, string>();
        try
        {
            if (dataField.GetValue(null) is IDictionary data)
            {
                foreach (DictionaryEntry entry in data)
                {
                    if (!(entry.Key is Heightmap.Biome candidate) || names.ContainsKey(candidate))
                        continue;
                    string displayName = GetCustomBiomeName(entry.Value);
                    if (!string.IsNullOrWhiteSpace(displayName))
                        names[candidate] = displayName;
                }
            }
        }
        catch (Exception) { }
        if (names.Count == 0)
            return;
        _biomeManagerDisplayNames = names;
        _biomeManagerDisplayNamesResolved = true;
    }

    /// <summary>
    /// Returns the cached static BiomeData dictionary field of the
    /// BiomeManager type, or null when the mod is not installed. The field
    /// lookup runs once per manager type instead of on every biome name query.
    /// </summary>
    private static FieldInfo GetBiomeDataField()
    {
        Type managerType = GetBiomeManagerType();
        if (managerType == null)
            return null;
        if (_biomeDataFieldResolved && ReferenceEquals(_biomeDataFieldType, managerType))
            return _biomeDataField;
        FieldInfo dataField = null;
        try
        {
            dataField = managerType.GetField(
                "BiomeData",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
            );
        }
        catch (Exception) { }
        _biomeDataFieldType = managerType;
        _biomeDataField = dataField;
        _biomeDataFieldResolved = true;
        return dataField;
    }

    private static Type GetBiomeManagerType()
    {
        if (_biomeManagerType != null)
            return _biomeManagerType;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                Type type = assembly.GetType(BiomeManagerTypeName, false);
                if (type != null)
                {
                    _biomeManagerType = type;
                    return type;
                }
            }
            catch (Exception) { }
        }
        return null;
    }

    private static void AddCustomBiomeName(List<string> names, object customBiome)
    {
        string name = GetCustomBiomeName(customBiome);
        if (!string.IsNullOrWhiteSpace(name))
            names.Add(name);
    }

    private static string GetCustomBiomeName(object customBiome)
    {
        if (customBiome == null)
            return null;
        try
        {
            Type type = customBiome.GetType();
            string displayName = ReadStringField(type, customBiome, "DisplayName");
            if (!string.IsNullOrWhiteSpace(displayName))
                return displayName.Trim();
            string id = ReadStringField(type, customBiome, "Id");
            return string.IsNullOrWhiteSpace(id) ? null : id.Trim();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string ReadStringField(Type type, object instance, string fieldName)
    {
        FieldInfo field = type.GetField(
            fieldName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        );
        return field?.GetValue(instance) as string;
    }
}
