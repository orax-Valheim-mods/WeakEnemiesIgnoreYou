using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Valheim adapter for FearRules: reads the live characters and config into a
/// FearRules.Input, keeps feared players out of the enemy target, and remembers
/// when an enemy was attacked by a player so that it can fight back.
/// </summary>
internal static class EnemyFear
{
    /// <summary>
    /// Biome value returned when the world generator or spawn biome is not
    /// available yet.
    /// </summary>
    public const string UnknownBiome = "Unknown";

    // A creature stays on the same layer (surface or dungeon interior) well
    // within this window; the cache keeps the 20 Hz UpdateTarget path from
    // rescanning the loaded locations every tick.
    private const float DungeonCacheDuration = 1f;

    // Minimum delay between two diagnostic recomputations of the same
    // enemy/player pair while DetailedLogs is enabled.
    private const float DiagnosticThrottleSeconds = 0.25f;

    private sealed class DungeonCache
    {
        public bool InDungeon;
        public float Time;
    }

    /// <summary>
    /// Per-enemy state computed once per FindEnemy call so the dungeon check
    /// runs once per search instead of once per candidate player.
    /// </summary>
    internal readonly struct SearchContext
    {
        public SearchContext(bool inDungeon)
        {
            InDungeon = inDungeon;
        }

        public bool InDungeon { get; }
    }

    private sealed class Retaliation
    {
        public Character Attacker;
        public float LastHitTime;
        public int AttackCount;
    }

    private sealed class DiagnosticState
    {
        public string Line;
        public int Generation;
        public IScoringMethod Method;
        public string EnemyName;
        public string PlayerName;
        public string PlayerBiome;
        public string EnemyBiome;
        public int PlayerRank;
        public int EnemyRank;
        public int Margin;
        public FearRules.Decision Decision;
        public string Reason;
        public float PlayerScore;
        public float EnemyScore;
        public float LastCheckTime;
    }

    private static readonly ConditionalWeakTable<MonsterAI, Retaliation> Retaliations =
        new ConditionalWeakTable<MonsterAI, Retaliation>();

    private static readonly ConditionalWeakTable<MonsterAI, DungeonCache> DungeonCaches =
        new ConditionalWeakTable<MonsterAI, DungeonCache>();

    private static readonly ConditionalWeakTable<
        MonsterAI,
        ConditionalWeakTable<Player, DiagnosticState>
    > DiagnosticStates =
        new ConditionalWeakTable<MonsterAI, ConditionalWeakTable<Player, DiagnosticState>>();

    private static bool _diagnosticsWereEnabled;
    private static int _diagnosticGeneration;
    private static bool _hasUncrownedPlayerCache;
    private static float _hasUncrownedPlayerCacheTime = float.NegativeInfinity;

    private static readonly AccessTools.FieldRef<MonsterAI, Character> TargetCreatureRef =
        AccessTools.FieldRefAccess<MonsterAI, Character>("m_targetCreature");

    private static readonly AccessTools.FieldRef<MonsterAI, StaticTarget> TargetStaticRef =
        AccessTools.FieldRefAccess<MonsterAI, StaticTarget>("m_targetStatic");

    private static readonly MethodInfo SetAlertedMethod = AccessTools.Method(
        typeof(BaseAI),
        "SetAlerted"
    );

    private static readonly MethodInfo SetTargetMethod = AccessTools.Method(
        typeof(MonsterAI),
        "SetTarget"
    );

    /// <summary>
    /// Forces the reflection cache to initialize at plugin load so a missing
    /// game field or method fails visibly instead of during combat.
    /// </summary>
    public static void Initialize()
    {
        if (SetAlertedMethod == null || SetTargetMethod == null)
            throw new InvalidOperationException("Required MonsterAI methods were not found.");
    }

    /// <summary>
    /// Returns true when the player is hostile to the enemy, does not wear the
    /// Crown of Valheim and has strictly stronger equipment. Excluded bosses,
    /// excluded dungeon enemies and tamed creatures are never feared.
    /// </summary>
    public static bool ShouldFear(MonsterAI ai, Character self, Character target)
    {
        if (ai == null || self == null || target is not Player player)
            return false;
        bool enabled = WeakEnemiesIgnoreYou.Enabled.Value;
        bool crown = CrownEquipment.IsEquipped(player);
        FearRules.Input input = BuildInput(
            ai,
            self,
            player,
            enabled,
            crown,
            BeginSearch(ai, self).InDungeon
        );
        return FearRules.ShouldFear(in input);
    }

    /// <summary>
    /// Returns true when the enemy should ignore the target right now, taking
    /// an active retaliation against the attacker into account.
    /// </summary>
    public static bool IsFeared(MonsterAI ai, Character self, Character target)
    {
        if (ai == null || self == null || target is not Player player)
            return false;
        bool enabled = WeakEnemiesIgnoreYou.Enabled.Value;
        bool crown = CrownEquipment.IsEquipped(player);
        FearRules.Input input = BuildInput(
            ai,
            self,
            player,
            enabled,
            crown,
            BeginSearch(ai, self).InDungeon
        );
        LogDiagnosticIfEnabled(ai, self, player, in input);
        return FearRules.IsFeared(in input);
    }

    /// <summary>
    /// Same as IsFeared(MonsterAI, Character, Character) when the caller
    /// already read the mod switch and the crown state for the target, so
    /// they are not read a second time for the same decision.
    /// </summary>
    public static bool IsFeared(
        MonsterAI ai,
        Character self,
        Character target,
        bool enabled,
        bool crown
    )
    {
        if (ai == null || self == null || target is not Player player)
            return false;
        return IsFearedCore(ai, self, player, enabled, crown, BeginSearch(ai, self).InDungeon);
    }

    /// <summary>
    /// Same as IsFeared(MonsterAI, Character, Character) when FindEnemy already
    /// computed the per-enemy dungeon state for the current search.
    /// </summary>
    public static bool IsFeared(
        MonsterAI ai,
        Character self,
        Character target,
        in SearchContext context
    )
    {
        if (ai == null || self == null || target is not Player player)
            return false;
        bool enabled = WeakEnemiesIgnoreYou.Enabled.Value;
        bool crown = CrownEquipment.IsEquipped(player);
        return IsFearedCore(ai, self, player, enabled, crown, context.InDungeon);
    }

    private static bool IsFearedCore(
        MonsterAI ai,
        Character self,
        Player player,
        bool enabled,
        bool crown,
        bool selfInDungeon
    )
    {
        FearRules.Input input = BuildInput(ai, self, player, enabled, crown, selfInDungeon);
        LogDiagnosticIfEnabled(ai, self, player, in input);
        return FearRules.IsFeared(in input);
    }

    /// <summary>
    /// Writes one diagnostic line per enemy/player pair when DetailedLogs is
    /// enabled and the displayed state changes. Never changes targeting and
    /// stays silent when DetailedLogs is false.
    /// </summary>
    private static void LogDiagnosticIfEnabled(
        MonsterAI ai,
        Character self,
        Player player,
        in FearRules.Input input
    )
    {
        if (DiagnosticConfig.DetailedLogs == null || !DiagnosticConfig.DetailedLogs.Value)
        {
            _diagnosticsWereEnabled = false;
            return;
        }
        if (!_diagnosticsWereEnabled)
        {
            _diagnosticsWereEnabled = true;
            _diagnosticGeneration++;
        }

        ConditionalWeakTable<Player, DiagnosticState> perPlayer = DiagnosticStates.GetOrCreateValue(
            ai
        );
        DiagnosticState state = perPlayer.GetOrCreateValue(player);
        // Recompute biomes, ranks and scores at most every 0.25 s per pair so
        // the diagnostic option does not multiply the targeting work.
        float now = Time.unscaledTime;
        if (
            state.Generation == _diagnosticGeneration
            && now - state.LastCheckTime < DiagnosticThrottleSeconds
        )
            return;
        state.LastCheckTime = now;

        string playerBiome = ArmorBiomeScore.GetPlayerBiome(player);
        string enemyBiome = ArmorBiomeScore.GetEnemyBiome(ai);
        string enemyName = ai.name;
        string playerName = player.name;
        string[] order = ArmorBiomeConfig.ActiveOrder;
        int playerRank = BiomeRules.GetRank(order, playerBiome);
        int enemyRank = BiomeRules.GetRank(order, enemyBiome);
        int margin = ArmorBiomeConfig.GetMargin();
        FearRules.Decision decision = FearRules.GetDecision(in input);
        string reason = FearRules.GetReason(in input);
        IScoringMethod scoringMethod = ScoringConfig.ResolveCurrentMethod();
        scoringMethod.GetDiagnosticScores(
            ai,
            self,
            player,
            out float playerScore,
            out float enemyScore
        );
        // Skip building the log line when every displayed value is unchanged.
        if (
            state.Generation == _diagnosticGeneration
            && ReferenceEquals(state.Method, scoringMethod)
            && string.Equals(state.EnemyName, enemyName, StringComparison.Ordinal)
            && string.Equals(state.PlayerName, playerName, StringComparison.Ordinal)
            && state.Decision == decision
            && state.Margin == margin
            && state.PlayerRank == playerRank
            && state.EnemyRank == enemyRank
            && state.PlayerScore == playerScore
            && state.EnemyScore == enemyScore
            && string.Equals(state.PlayerBiome, playerBiome, StringComparison.Ordinal)
            && string.Equals(state.EnemyBiome, enemyBiome, StringComparison.Ordinal)
            && string.Equals(state.Reason, reason, StringComparison.Ordinal)
        )
            return;
        DiagnosticRules.Context context = new DiagnosticRules.Context
        {
            EnemyName = enemyName,
            EnemyBiome = enemyBiome,
            EnemyRank = enemyRank,
            PlayerName = playerName,
            PlayerBiome = playerBiome,
            PlayerRank = playerRank,
            Margin = margin,
            Decision = decision,
            Reason = reason,
        };
        string line = scoringMethod.FormatDiagnostic(ai, self, player, in context);
        state.Generation = _diagnosticGeneration;
        state.Line = line;
        state.Method = scoringMethod;
        state.EnemyName = enemyName;
        state.PlayerName = playerName;
        state.PlayerBiome = playerBiome;
        state.EnemyBiome = enemyBiome;
        state.PlayerRank = playerRank;
        state.EnemyRank = enemyRank;
        state.Margin = margin;
        state.Decision = decision;
        state.Reason = reason;
        state.PlayerScore = playerScore;
        state.EnemyScore = enemyScore;
        WeakEnemiesIgnoreYou.Log?.LogInfo(line);
    }

    /// <summary>
    /// True when the mod is enabled and the player does not wear the Crown of
    /// Valheim. Enabled-gated behavior uses this check so a crown wearer is
    /// treated exactly like Enabled=false.
    /// </summary>
    public static bool IsActiveFor(Character player)
    {
        return player != null
            && WeakEnemiesIgnoreYou.Enabled.Value
            && !CrownEquipment.IsEquipped(player);
    }

    /// <summary>
    /// Same as IsActiveFor(Character) when the caller already read Enabled.
    /// Outputs the crown state so the caller can pass both values to the
    /// matching IsFeared overload without reading them again.
    /// </summary>
    public static bool IsActiveFor(Character player, bool enabled, out bool crown)
    {
        crown = player != null && CrownEquipment.IsEquipped(player);
        return enabled && player != null && !crown;
    }

    /// <summary>
    /// True when at least one loaded player does not wear the Crown of
    /// Valheim. FindEnemy uses it to fall back to vanilla behavior when every
    /// player is excluded by the crown rule. The result is cached for
    /// ScoringConfig.GetCacheDuration seconds and dropped at once by
    /// CrownEquipment.Invalidate.
    /// </summary>
    public static bool HasUncrownedPlayer()
    {
        float now = Time.time;
        if (now - _hasUncrownedPlayerCacheTime < ScoringConfig.GetCacheDuration())
            return _hasUncrownedPlayerCache;
        bool result = false;
        foreach (Player player in Player.GetAllPlayers())
        {
            if (player != null && !CrownEquipment.IsEquipped(player))
            {
                result = true;
                break;
            }
        }
        _hasUncrownedPlayerCache = result;
        _hasUncrownedPlayerCacheTime = now;
        return result;
    }

    /// <summary>
    /// Drops the cached HasUncrownedPlayer result so the next FindEnemy call
    /// scans the loaded players again. Called by CrownEquipment.Invalidate
    /// when the local player equips or unequips an item.
    /// </summary>
    public static void InvalidateUncrownedPlayerCache()
    {
        _hasUncrownedPlayerCacheTime = float.NegativeInfinity;
    }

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

    private static FearRules.Input BuildInput(
        MonsterAI ai,
        Character self,
        Player player,
        bool enabled,
        bool crown,
        bool selfInDungeon
    )
    {
        bool excludeDungeons = WeakEnemiesIgnoreYou.ExcludeDungeons.Value;
        FearRules.Input input = new FearRules.Input
        {
            Enabled = enabled,
            ExcludeBosses = WeakEnemiesIgnoreYou.ExcludeBosses.Value,
            ExcludeDungeons = excludeDungeons,
            SelfDead = self.IsDead(),
            SelfTamed = self.IsTamed(),
            TargetIsPlayer = true,
            TargetDead = player.IsDead(),
            SelfIsBoss = self.IsBoss(),
            SelfInDungeon = excludeDungeons && selfInDungeon,
            HostileToTarget = BaseAI.IsEnemy(self, player),
            IsRetaliating = enabled && !crown && IsRetaliatingCore(ai, player),
            TargetWearsCrown = crown,
        };
        if (!ShouldEvaluateScores(in input))
            return input;
        IScoringMethod scoringMethod = ScoringConfig.ResolveCurrentMethod();
        ScoringEvaluation evaluation = scoringMethod.Evaluate(ai, self, player);
        input.PlayerStronger = evaluation.PlayerStronger;
        input.ScoringFailureReason = evaluation.FailureReason;
        return input;
    }

    /// <summary>
    /// True when the scoring comparison can change the result: every cheap
    /// gate passed, or DetailedLogs needs the scores for the diagnostic line.
    /// </summary>
    private static bool ShouldEvaluateScores(in FearRules.Input input)
    {
        if (DiagnosticConfig.DetailedLogs != null && DiagnosticConfig.DetailedLogs.Value)
            return true;
        return FearRules.PassesCheapGates(in input);
    }

    public static Character GetTarget(MonsterAI ai)
    {
        if (ai == null)
            return null;
        return TargetCreatureRef(ai);
    }

    public static void ClearTarget(MonsterAI ai)
    {
        if (ai == null)
            return;
        TargetCreatureRef(ai) = null;
        TargetStaticRef(ai) = null;
    }

    /// <summary>
    /// Resets the alerted state of the enemy through BaseAI.SetAlerted(false),
    /// which clears the alert animation and the replicated alert flag. The
    /// vanilla AI keeps ownership of its own aggro timers.
    /// </summary>
    public static void CalmDown(BaseAI ai)
    {
        if (ai == null || !ai.IsAlerted())
            return;
        SetAlertedMethod.Invoke(ai, new object[] { false });
    }

    /// <summary>
    /// Makes the attacker the current target of the enemy, replacing any
    /// other target that would otherwise block MonsterAI.SetTarget. Called
    /// once when the hit lands; the vanilla AI then keeps or loses the target
    /// with its normal distance, sight, hearing and combat timers.
    /// </summary>
    public static void EnsureTarget(MonsterAI ai, Character attacker)
    {
        if (ai == null || attacker == null)
            return;
        if (GetTarget(ai) == attacker)
            return;
        ClearTarget(ai);
        SetTargetMethod.Invoke(ai, new object[] { attacker });
    }

    /// <summary>
    /// True while the enemy still targets its retaliation attacker. When the
    /// vanilla game clears or replaces the target (distance, sight, hearing or
    /// combat timers), the retaliation ends with it.
    /// </summary>
    public static bool IsRetaliating(MonsterAI ai, Character attacker)
    {
        if (ai == null || attacker == null || !IsActiveFor(attacker))
            return false;
        return IsRetaliatingCore(ai, attacker);
    }

    private static bool IsRetaliatingCore(MonsterAI ai, Character attacker)
    {
        if (ai == null || attacker == null)
            return false;
        if (!Retaliations.TryGetValue(ai, out Retaliation retaliation))
            return false;
        return retaliation.Attacker == attacker && GetTarget(ai) == attacker;
    }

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

    /// <summary>
    /// Records the player who damaged the enemy. The enemy is not feared while
    /// it targets that attacker; the vanilla AI decides when the target is
    /// lost. A new retaliation starts when the attacker changes or when the
    /// enemy no longer targets them.
    /// </summary>
    public static void RecordRetaliation(MonsterAI ai, Character attacker)
    {
        if (ai == null || attacker == null || !IsActiveFor(attacker))
            return;
        bool announce = !IsRetaliating(ai, attacker);
        Retaliation retaliation = Retaliations.GetOrCreateValue(ai);
        retaliation.Attacker = attacker;
        retaliation.LastHitTime = Time.time;
        if (announce)
        {
            retaliation.AttackCount = 0;
            WeakEnemiesIgnoreYou.Log?.LogInfo(
                $"{ai.name} [{GetOriginBiome(ai)}] will retaliate against {attacker.name}."
            );
        }
    }

    /// <summary>
    /// Logs a successful attack against the attacker while the enemy still
    /// targets them. The logged delay is measured from the latest player hit
    /// on the enemy.
    /// </summary>
    public static void LogRetaliationAttack(MonsterAI ai, Character attacker)
    {
        if (ai == null || attacker == null || !IsRetaliating(ai, attacker))
            return;
        if (!Retaliations.TryGetValue(ai, out Retaliation retaliation))
            return;
        retaliation.AttackCount++;
        float elapsed = Time.time - retaliation.LastHitTime;
        string elapsedText = elapsed.ToString("0.0", CultureInfo.InvariantCulture);
        WeakEnemiesIgnoreYou.Log?.LogInfo(
            $"{ai.name} [{GetOriginBiome(ai)}] attacked {attacker.name} during retaliation "
                + $"(attack {retaliation.AttackCount}, {elapsedText} s after hit)."
        );
    }
}
