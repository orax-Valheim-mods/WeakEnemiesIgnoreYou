using System;
using System.Collections.Generic;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Valheim adapter for FearRules: reads the live characters and config into a
/// FearRules.Input, keeps feared players out of the enemy target, and makes
/// attacked enemies fight back. The class is split by concern across partial
/// files: this file builds the fear input and reads the mod and crown state,
/// EnemyFear.Dungeon.cs handles dungeon exclusion, EnemyFear.Diagnostics.cs
/// writes the optional decision log, EnemyFear.Retaliation.cs handles target
/// control and retaliation and EnemyFear.Biome.cs resolves the enemy origin
/// biome.
/// </summary>
internal static partial class EnemyFear
{
    /// <summary>
    /// Mod switch and target crown state read once per decision. Passing this
    /// value instead of separate booleans keeps the two flags from being
    /// swapped by a caller.
    /// </summary>
    internal readonly struct TargetGate
    {
        public TargetGate(bool enabled, bool crown)
        {
            Enabled = enabled;
            Crown = crown;
        }

        public bool Enabled { get; }

        public bool Crown { get; }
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

    private static bool _hasUncrownedPlayerCache;
    private static float _hasUncrownedPlayerCacheTime = float.NegativeInfinity;
    private static Player[] _hasUncrownedPlayers = Array.Empty<Player>();
    private static int _hasUncrownedPlayerCount;

    /// <summary>
    /// Returns true when the player is hostile to the enemy, does not wear the
    /// Crown of Valheim and has strictly stronger equipment. Excluded bosses,
    /// excluded dungeon enemies and tamed creatures are never feared.
    /// </summary>
    public static bool ShouldFear(MonsterAI ai, Character self, Character target)
    {
        if (ai == null || self == null || target is not Player player)
            return false;
        FearRules.Input input = ReadInput(ai, self, player);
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
        FearRules.Input input = ReadInput(ai, self, player);
        LogDiagnosticIfEnabled(ai, self, player, in input);
        return FearRules.IsFeared(in input);
    }

    /// <summary>
    /// Same as IsFeared(MonsterAI, Character, Character) when the caller
    /// already read the mod switch and the crown state, for example through
    /// IsActiveFor(Character, bool, out TargetGate).
    /// </summary>
    public static bool IsFeared(MonsterAI ai, Character self, Character target, in TargetGate gate)
    {
        if (ai == null || self == null || target is not Player player)
            return false;
        return IsFearedCore(ai, self, player, in gate, BeginSearch(ai, self).InDungeon);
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
        TargetGate gate = ReadGate(player);
        return IsFearedCore(ai, self, player, in gate, context.InDungeon);
    }

    private static bool IsFearedCore(
        MonsterAI ai,
        Character self,
        Player player,
        in TargetGate gate,
        bool selfInDungeon
    )
    {
        FearRules.Input input = BuildInput(ai, self, player, in gate, selfInDungeon);
        LogDiagnosticIfEnabled(ai, self, player, in input);
        return FearRules.IsFeared(in input);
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
    /// Outputs the gate with the crown state so the caller can pass it to the
    /// matching IsFeared overload without reading them again.
    /// </summary>
    public static bool IsActiveFor(Character player, bool enabled, out TargetGate gate)
    {
        gate = new TargetGate(enabled, player != null && CrownEquipment.IsEquipped(player));
        return enabled && player != null && !gate.Crown;
    }

    /// <summary>
    /// Reads the mod switch and the target crown state once into a TargetGate.
    /// </summary>
    private static TargetGate ReadGate(Character player)
    {
        return new TargetGate(
            WeakEnemiesIgnoreYou.Enabled.Value,
            player != null && CrownEquipment.IsEquipped(player)
        );
    }

    /// <summary>
    /// Reads the mod switch, the crown state and the per-enemy dungeon state,
    /// then builds the fear input for one target.
    /// </summary>
    private static FearRules.Input ReadInput(MonsterAI ai, Character self, Player player)
    {
        TargetGate gate = ReadGate(player);
        return BuildInput(ai, self, player, in gate, BeginSearch(ai, self).InDungeon);
    }

    /// <summary>
    /// True when at least one loaded player does not wear the Crown of
    /// Valheim. FindEnemy uses it to fall back to vanilla behavior when every
    /// player is excluded by the crown rule. The result is cached for
    /// ScoringConfig.GetCacheDuration seconds, is recomputed at once when the
    /// loaded player list changes, and is dropped at once by
    /// CrownEquipment.Invalidate.
    /// </summary>
    public static bool HasUncrownedPlayer()
    {
        List<Player> players = Player.GetAllPlayers();
        float now = Time.time;
        if (
            now - _hasUncrownedPlayerCacheTime < ScoringConfig.GetCacheDuration()
            && SameUncrownedPlayers(players)
        )
            return _hasUncrownedPlayerCache;
        if (_hasUncrownedPlayers.Length < players.Count)
            _hasUncrownedPlayers = new Player[players.Count];
        bool result = false;
        for (int i = 0; i < players.Count; i++)
        {
            Player player = players[i];
            _hasUncrownedPlayers[i] = player;
            if (!result && player != null && !CrownEquipment.IsEquipped(player))
                result = true;
        }
        _hasUncrownedPlayerCount = players.Count;
        _hasUncrownedPlayerCache = result;
        _hasUncrownedPlayerCacheTime = now;
        return result;
    }

    /// <summary>
    /// True when the loaded player list holds the same references in the same
    /// order as the snapshot taken with the cached HasUncrownedPlayer result,
    /// so a player joining, leaving, being replaced or moving drops the cache
    /// without a new hook.
    /// </summary>
    private static bool SameUncrownedPlayers(List<Player> players)
    {
        if (players.Count != _hasUncrownedPlayerCount)
            return false;
        for (int i = 0; i < players.Count; i++)
        {
            if (!ReferenceEquals(players[i], _hasUncrownedPlayers[i]))
                return false;
        }
        return true;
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

    private static FearRules.Input BuildInput(
        MonsterAI ai,
        Character self,
        Player player,
        in TargetGate gate,
        bool selfInDungeon
    )
    {
        bool excludeDungeons = WeakEnemiesIgnoreYou.ExcludeDungeons.Value;
        bool enabled = gate.Enabled;
        bool crown = gate.Crown;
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
}
