using System.Runtime.CompilerServices;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Dungeon exclusion part of EnemyFear: decides whether an enemy is inside a
/// loaded Valheim dungeon interior, once per FindEnemy call, with a short
/// per-enemy cache for the 20 Hz UpdateTarget path.
/// </summary>
internal static partial class EnemyFear
{
    // A creature stays on the same layer (surface or dungeon interior) well
    // within this window; the cache keeps the 20 Hz UpdateTarget path from
    // rescanning the loaded locations every tick.
    private const float DungeonCacheDuration = 1f;

    private sealed class DungeonCache
    {
        public bool InDungeon;
        public float Time;
    }

    private static readonly ConditionalWeakTable<MonsterAI, DungeonCache> DungeonCaches =
        new ConditionalWeakTable<MonsterAI, DungeonCache>();

    /// <summary>
    /// True when the enemy can fear at least one player: it is alive, wild,
    /// not an excluded boss and not excluded as a dungeon enemy. When it
    /// returns false, FindEnemy lets the vanilla method run unchanged.
    /// </summary>
    public static bool CanEverFear(MonsterAI ai, Character self)
    {
        if (self == null || self.IsDead() || self.IsTamed())
            return false;
        if (WeakEnemiesIgnoreYou.ExcludeBosses.Value && self.IsBoss())
            return false;
        return !BeginSearch(ai, self).InDungeon;
    }

    /// <summary>
    /// Computes the per-enemy state shared by every candidate of one FindEnemy
    /// search. The dungeon lookup runs only when ExcludeDungeons is enabled
    /// and reuses the short-lived per-enemy cache.
    /// </summary>
    public static SearchContext BeginSearch(MonsterAI ai, Character self)
    {
        bool excludeDungeons = WeakEnemiesIgnoreYou.ExcludeDungeons.Value;
        return new SearchContext(excludeDungeons && IsInDungeonCached(ai, self));
    }

    /// <summary>
    /// True when the character is inside a Valheim dungeon interior: its
    /// position is on the interior layer and the zone resolves through
    /// Location.GetLocation to a loaded Location with m_hasInterior.
    /// </summary>
    private static bool IsInDungeon(Character self)
    {
        if (self == null || !self.InInterior())
            return false;
        Location location = Location.GetLocation(self.transform.position);
        return location != null && location.m_hasInterior;
    }

    /// <summary>
    /// Caches IsInDungeon per enemy for DungeonCacheDuration seconds so the
    /// 20 Hz UpdateTarget path does not rescan the loaded locations every tick.
    /// The entry lives in a ConditionalWeakTable keyed on the enemy, so it dies
    /// with the enemy object.
    /// </summary>
    private static bool IsInDungeonCached(MonsterAI ai, Character self)
    {
        if (ai == null)
            return IsInDungeon(self);
        float now = Time.time;
        if (
            DungeonCaches.TryGetValue(ai, out DungeonCache cached)
            && now - cached.Time < DungeonCacheDuration
        )
            return cached.InDungeon;
        bool inDungeon = IsInDungeon(self);
        DungeonCache entry = DungeonCaches.GetOrCreateValue(ai);
        entry.InDungeon = inDungeon;
        entry.Time = now;
        return inDungeon;
    }
}
