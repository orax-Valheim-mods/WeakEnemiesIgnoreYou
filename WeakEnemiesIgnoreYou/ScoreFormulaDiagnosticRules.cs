namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure formatting rules for the ScoreFormula decision diagnostic line.
/// </summary>
internal static class ScoreFormulaDiagnosticRules
{
    public static string Format(
        in DiagnosticRules.Context context,
        float playerScore,
        float enemyScore
    )
    {
        string enemyBiome = DiagnosticRules.FormatEnemyBiome(context.EnemyBiome);
        string playerBiome = DiagnosticRules.FormatPlayerBiome(context.PlayerBiome);
        string decision = DiagnosticRules.FormatDecision(context.Decision);
        string reason = DiagnosticRules.FormatReason(context.Reason);
        return $"{DiagnosticRules.Prefix}{context.PlayerName} armor biome={playerBiome} rank={context.PlayerRank}"
            + $" score={DiagnosticRules.FormatScore(playerScore)} vs {context.EnemyName} origin={enemyBiome} rank={context.EnemyRank}"
            + $" score={DiagnosticRules.FormatScore(enemyScore)} margin={context.Margin} method=ScoreFormula"
            + $" decision={decision} reason={reason}.";
    }
}
