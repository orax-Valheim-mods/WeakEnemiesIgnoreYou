using System.Collections.Generic;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Bounded per-character cache maintenance shared by the GearScore,
/// CrownEquipment and ArmorBiomeScore caches: entries are keyed on a Unity
/// Character and store the time they were written.
/// </summary>
internal static class CharacterCache
{
    public const int MaxEntries = 256;

    /// <summary>
    /// Cache entry that exposes the time it was written through the shared
    /// interface. Implementing types keep their own Time field for their
    /// object initializers.
    /// </summary>
    internal interface IEntry
    {
        float Time { get; set; }
    }

    /// <summary>
    /// Keeps the cache bounded before a new entry is inserted. When the cache
    /// has reached MaxEntries, entries whose Unity key is destroyed and
    /// entries whose delay expired are dropped, the dictionary is rebuilt with
    /// the survivors, and the oldest entries are evicted only when too many
    /// live, fresh entries remain. This replaces a full Clear() so a busy
    /// world with more than 256 evaluated characters no longer thrashes the
    /// cache.
    /// </summary>
    public static void Trim<T>(Dictionary<Character, T> cache, float now, float maxAge)
        where T : struct, IEntry
    {
        if (cache.Count < MaxEntries)
            return;
        List<KeyValuePair<Character, T>> alive = new List<KeyValuePair<Character, T>>(cache.Count);
        foreach (KeyValuePair<Character, T> entry in cache)
        {
            // The Unity null-equals overload treats destroyed objects as null.
            if (entry.Key == null)
                continue;
            if (now - entry.Value.Time >= maxAge)
                continue;
            alive.Add(entry);
        }
        while (alive.Count >= MaxEntries)
        {
            int oldest = 0;
            for (int i = 1; i < alive.Count; i++)
            {
                if (alive[i].Value.Time < alive[oldest].Value.Time)
                    oldest = i;
            }
            alive.RemoveAt(oldest);
        }
        cache.Clear();
        for (int i = 0; i < alive.Count; i++)
            cache[alive[i].Key] = alive[i].Value;
    }
}
