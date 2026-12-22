using System;
using System.IO;
using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Helpers for legacy config entry migration. They inspect the config file
/// text first, so a missing legacy entry is neither bound nor saved.
/// </summary>
internal static class LegacyConfigMigration
{
    /// <summary>
    /// Reads and removes a legacy entry when it exists in the config file and
    /// returns true, saving the config once. Returns false without touching
    /// or saving the config when the entry is absent.
    /// </summary>
    public static bool TryTake<T>(
        ConfigFile config,
        string section,
        string key,
        T defaultValue,
        out T value
    )
    {
        value = defaultValue;
        if (config == null || !HasEntry(config, section, key))
            return false;
        ConfigEntry<T> entry = config.Bind(section, key, defaultValue);
        value = entry.Value;
        config.Remove(new ConfigDefinition(section, key));
        config.Save();
        return true;
    }

    /// <summary>
    /// Removes a legacy entry when it exists in the config file and returns
    /// true, saving the config once. Returns false without saving when the
    /// entry is absent.
    /// </summary>
    public static bool RemoveIfExists(ConfigFile config, string section, string key)
    {
        return RemoveEntriesIfExist(config, section, key);
    }

    /// <summary>
    /// Removes every listed legacy entry that exists in the config file,
    /// binding each one first so BepInEx can remove it, and saves once when
    /// at least one entry was found. Returns true when the config was saved.
    /// </summary>
    public static bool RemoveEntriesIfExist(ConfigFile config, string section, params string[] keys)
    {
        if (config == null || keys == null)
            return false;
        bool changed = false;
        foreach (string key in keys)
        {
            if (!HasEntry(config, section, key))
                continue;
            config.Bind(section, key, "");
            config.Remove(new ConfigDefinition(section, key));
            changed = true;
        }
        if (changed)
            config.Save();
        return changed;
    }

    /// <summary>
    /// True when the raw config file contains the section and key. BepInEx
    /// only adds an entry to ContainsKey after it is bound, so the file text
    /// is checked directly to detect an unbound legacy entry.
    /// </summary>
    public static bool HasEntry(ConfigFile config, string section, string key)
    {
        if (config == null || string.IsNullOrEmpty(section) || string.IsNullOrEmpty(key))
            return false;
        try
        {
            string path = config.ConfigFilePath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return false;
            string currentSection = null;
            foreach (string line in File.ReadLines(path))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed[0] == ';')
                    continue;
                if (trimmed[0] == '[')
                {
                    int end = trimmed.IndexOf(']');
                    if (end > 0)
                        currentSection = trimmed.Substring(1, end - 1).Trim();
                    continue;
                }
                if (!string.Equals(currentSection, section, StringComparison.OrdinalIgnoreCase))
                    continue;
                int equals = trimmed.IndexOf('=');
                if (equals < 0)
                    continue;
                string lineKey = trimmed.Substring(0, equals).Trim();
                if (string.Equals(lineKey, key, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }
}
