using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// ScoreFormula scoring method adapter: compares gear scores from GearScore
/// and formats the ScoreFormula diagnostic line.
/// </summary>
internal sealed class ScoreFormulaMethod : IScoringMethod
{
    public static readonly ScoreFormulaMethod Instance = new ScoreFormulaMethod();

    private ScoreFormulaMethod() { }

    public string Name => ScoringMethodRules.ScoreFormulaMethod;

    public void BindConfig(ConfigFile config, string[] knownBiomes)
    {
        ScoreFormulaConfig.Bind(config);
    }

    public void BindDiagnostics(ConfigFile config) { }

    public ScoringEvaluation Evaluate(MonsterAI ai, Character self, Player player)
    {
        float playerScore = GearScore.Get(player);
        float enemyScore = GearScore.Get(self);
        string failureReason = GearRules.GetFailureReason(playerScore, enemyScore);
        return new ScoringEvaluation(failureReason == null, failureReason);
    }

    public string FormatDiagnostic(
        MonsterAI ai,
        Character self,
        Player player,
        in DiagnosticRules.Context context
    )
    {
        return ScoreFormulaDiagnosticRules.Format(
            in context,
            GearScore.Get(player),
            GearScore.Get(self)
        );
    }

    public void GetDiagnosticScores(
        MonsterAI ai,
        Character self,
        Player player,
        out float playerScore,
        out float enemyScore
    )
    {
        playerScore = GearScore.Get(player);
        enemyScore = GearScore.Get(self);
    }

    public string FormatLogFields()
    {
        return $"ScoreFormula={ScoreFormulaConfig.Entry?.Value}";
    }
}
