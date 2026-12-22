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
    private const float CacheDuration = 0.25f;

    private static readonly Dictionary<Character, CachedCrown> Cache =
        new Dictionary<Character, CachedCrown>();

    private struct CachedCrown
    {
        public float Time;
        public bool Equipped;
    }

    /// <summary>
    /// Returns true when the character is a player wearing
    /// HelmetCrownofValheim. The result is cached for a quarter second.
    /// </summary>
    public static bool IsEquipped(Character character)
    {
        if (character is not Player player)
            return false;
        float now = Time.time;
        if (
            Cache.TryGetValue(character, out CachedCrown cached)
            && now - cached.Time < CacheDuration
        )
            return cached.Equipped;

        bool equipped = Compute(player);
        if (Cache.Count > 256)
            Cache.Clear();
        Cache[character] = new CachedCrown { Time = now, Equipped = equipped };
        return equipped;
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
