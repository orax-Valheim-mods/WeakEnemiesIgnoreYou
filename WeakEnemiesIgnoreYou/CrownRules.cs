using System;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure rule for the HelmetCrownofValheim exception: a player wearing the
/// Crown of Valheim makes the mod behave as if Enabled is false.
/// </summary>
internal static class CrownRules
{
    public const string CrownPrefabName = "HelmetCrownofValheim";

    /// <summary>
    /// True when the prefab name is the Crown of Valheim helmet, ignoring a
    /// trailing "(Clone)" suffix, case and outer spaces.
    /// </summary>
    public static bool IsCrownPrefabName(string prefabName)
    {
        if (string.IsNullOrWhiteSpace(prefabName))
            return false;
        string name = prefabName.Trim();
        if (name.EndsWith("(Clone)", StringComparison.Ordinal))
            name = name.Substring(0, name.Length - 7).Trim();
        return string.Equals(name, CrownPrefabName, StringComparison.OrdinalIgnoreCase);
    }
}
