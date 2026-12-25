using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Enemy origin biome part of EnemyFear: resolves the replicated spawn point
/// through the world generator so an enemy keeps its spawn biome.
/// </summary>
internal static partial class EnemyFear
{
    /// <summary>
    /// Biome value returned when the world generator or spawn biome is not
    /// available yet.
    /// </summary>
    public const string UnknownBiome = "Unknown";

    /// <summary>
    /// Returns the biome where the enemy spawned: reads the spawn position
    /// stored in the replicated ZDO "spawnpoint" key and resolves it with the
    /// world generator, so an enemy that walked to another biome keeps its
    /// origin biome. Falls back to the current position when the ZDO has no
    /// valid spawn point, and to UnknownBiome when the world is not available.
    /// </summary>
    public static string GetOriginBiome(MonsterAI ai)
    {
        if (ai == null)
            return UnknownBiome;

        Vector3 spawnPoint = ai.transform.position;
        ZNetView nview = ai.GetComponent<ZNetView>();
        ZDO zdo = nview != null ? nview.GetZDO() : null;
        if (zdo != null && zdo.IsValid())
            spawnPoint = zdo.GetVec3(ZDOVars.s_spawnPoint, spawnPoint);

        WorldGenerator world = WorldGenerator.instance;
        if (world == null)
            return UnknownBiome;

        Heightmap.Biome biome = world.GetBiome(spawnPoint);
        if (biome == Heightmap.Biome.None)
            return UnknownBiome;
        return BiomeCatalog.GetBiomeName(biome);
    }

    /// <summary>
    /// Returns true when the enemy ZDO stores the replicated spawn point
    /// written by BaseAI.Awake, which keeps the origin biome fixed for the
    /// enemy lifetime. Returns false when the origin lookup falls back to
    /// the current position.
    /// </summary>
    public static bool HasFixedSpawnPoint(MonsterAI ai)
    {
        if (ai == null)
            return false;
        ZNetView nview = ai.GetComponent<ZNetView>();
        ZDO zdo = nview != null ? nview.GetZDO() : null;
        return zdo != null && zdo.IsValid() && zdo.GetVec3(ZDOVars.s_spawnPoint, out _);
    }
}
