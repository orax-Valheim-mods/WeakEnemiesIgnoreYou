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
    }

    private static readonly ConditionalWeakTable<MonsterAI, Retaliation> Retaliations =
        new ConditionalWeakTable<MonsterAI, Retaliation>();

    private static readonly ConditionalWeakTable<
        MonsterAI,
        ConditionalWeakTable<Player, DiagnosticState>
    > DiagnosticStates =
        new ConditionalWeakTable<MonsterAI, ConditionalWeakTable<Player, DiagnosticState>>();

    private static bool _diagnosticsWereEnabled;
    private static int _diagnosticGeneration;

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
        FearRules.Input input = BuildInput(ai, self, player);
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
        FearRules.Input input = BuildInput(ai, self, player);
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
        ConditionalWeakTable<Player, DiagnosticState> perPlayer = DiagnosticStates.GetOrCreateValue(
            ai
        );
        DiagnosticState state = perPlayer.GetOrCreateValue(player);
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
    /// True when at least one loaded player does not wear the Crown of
    /// Valheim. FindEnemy uses it to fall back to vanilla behavior when every
    /// player is excluded by the crown rule.
    /// </summary>
    public static bool HasUncrownedPlayer()
    {
        foreach (Player player in Player.GetAllPlayers())
        {
            if (player != null && !CrownEquipment.IsEquipped(player))
                return true;
        }
        return false;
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

    private static FearRules.Input BuildInput(MonsterAI ai, Character self, Player player)
    {
        // Read the mod switch and the crown state once so the retaliation
        // check reuses them instead of calling IsActiveFor again.
        bool enabled = WeakEnemiesIgnoreYou.Enabled.Value;
        bool crown = CrownEquipment.IsEquipped(player);
        FearRules.Input input = new FearRules.Input
        {
            Enabled = enabled,
            ExcludeBosses = WeakEnemiesIgnoreYou.ExcludeBosses.Value,
            ExcludeDungeons = WeakEnemiesIgnoreYou.ExcludeDungeons.Value,
            SelfDead = self.IsDead(),
            SelfTamed = self.IsTamed(),
            TargetIsPlayer = true,
            TargetDead = player.IsDead(),
            SelfIsBoss = self.IsBoss(),
            SelfInDungeon = IsInDungeon(self),
            HostileToTarget = BaseAI.IsEnemy(self, player),
            IsRetaliating = enabled && !crown && IsRetaliatingCore(ai, player),
            TargetWearsCrown = crown,
        };
        IScoringMethod scoringMethod = ScoringConfig.ResolveCurrentMethod();
        ScoringEvaluation evaluation = scoringMethod.Evaluate(ai, self, player);
        input.PlayerStronger = evaluation.PlayerStronger;
        input.ScoringFailureReason = evaluation.FailureReason;
        return input;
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
