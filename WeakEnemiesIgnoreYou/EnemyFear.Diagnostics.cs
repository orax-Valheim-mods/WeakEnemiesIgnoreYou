using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Optional decision-log part of EnemyFear: writes one diagnostic line per
/// enemy/player pair when DetailedLogs is enabled and the displayed state
/// changes. It only reads state and logs; it never changes targeting.
/// </summary>
internal static partial class EnemyFear
{
    // Minimum delay between two diagnostic recomputations of the same
    // enemy/player pair while DetailedLogs is enabled.
    private const float DiagnosticThrottleSeconds = 0.25f;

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

    private static readonly ConditionalWeakTable<
        MonsterAI,
        ConditionalWeakTable<Player, DiagnosticState>
    > DiagnosticStates =
        new ConditionalWeakTable<MonsterAI, ConditionalWeakTable<Player, DiagnosticState>>();

    private static bool _diagnosticsWereEnabled;
    private static int _diagnosticGeneration;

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
}
