using System.Collections.Generic;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Valheim adapter for the Crown of Valheim rule: when a player has
/// HelmetCrownofValheim equipped, the mod behaves as if Enabled is false for
/// that player. Reads the equipped items of the local player or the
/// replicated helmet hash of a remote player.
/// </summary>
internal static class CrownEquipment
{
    private static readonly Dictionary<Character, CachedCrown> Cache =
        new Dictionary<Character, CachedCrown>();

    private struct CachedCrown : CharacterCache.IEntry
    {
        public float Time;
        public bool Equipped;

        float CharacterCache.IEntry.Time
        {
            get => Time;
            set => Time = value;
        }
    }

    /// <summary>
    /// Returns true when the character is a player wearing
    /// HelmetCrownofValheim. The result is cached for
    /// ScoringConfig.GetCacheDuration seconds (default 1 s).
    /// </summary>
    public static bool IsEquipped(Character character)
    {
        if (character is not Player player)
            return false;
        float now = Time.time;
        if (
            Cache.TryGetValue(character, out CachedCrown cached)
            && now - cached.Time < ScoringConfig.GetCacheDuration()
        )
            return cached.Equipped;

        bool equipped = Compute(player);
        CharacterCache.Trim(Cache, now, ScoringConfig.GetCacheDuration());
        Cache[character] = new CachedCrown { Time = now, Equipped = equipped };
        return equipped;
    }

    /// <summary>
    /// Drops the cached crown state of the character and the cached
    /// HasUncrownedPlayer result so the next calls read the current
    /// equipment. Called by ArmorBiomeScore.NotifyLocalArmorChanged so
    /// equipping or unequipping the Crown of Valheim updates the mod active
    /// state without waiting for the scoring cache delay.
    /// </summary>
    public static void Invalidate(Character character)
    {
        if (character != null)
            Cache.Remove(character);
        EnemyFear.InvalidateUncrownedPlayerCache();
    }

    private static bool Compute(Player player)
    {
        if (player != Player.m_localPlayer)
            return ComputeFromZdo(player);

        Inventory inventory = player.GetInventory();
        if (inventory == null)
            return false;
        foreach (ItemDrop.ItemData item in inventory.GetEquippedItems())
        {
            if (item != null && IsCrownPrefab(item.m_dropPrefab))
                return true;
        }
        return false;
    }

    private static bool ComputeFromZdo(Player player)
    {
        ZNetView nview = player.GetComponent<ZNetView>();
        ZDO zdo = nview != null ? nview.GetZDO() : null;
        ObjectDB db = ObjectDB.instance;
        if (zdo == null || !zdo.IsValid() || db == null)
            return false;
        int hash = zdo.GetInt(ZDOVars.s_helmetItem);
        if (hash == 0)
            return false;
        return IsCrownPrefab(db.GetItemPrefab(hash));
    }

    private static bool IsCrownPrefab(GameObject prefab)
    {
        return prefab != null && CrownRules.IsCrownPrefabName(prefab.name);
    }
}
