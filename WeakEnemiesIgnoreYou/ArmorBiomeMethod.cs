using System;
using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// ArmorBiome scoring method adapter: compares equipped armor biome ranks
/// from ArmorBiomeScore and formats the ArmorBiome diagnostic line.
/// </summary>
internal sealed class ArmorBiomeMethod : IScoringMethod
{
    public static readonly ArmorBiomeMethod Instance = new ArmorBiomeMethod();

    private ArmorBiomeMethod() { }

    public string Name => ScoringMethodRules.ArmorBiomeMethod;

    public void BindConfig(ConfigFile config, string[] knownBiomes)
    {
        ArmorBiomeConfig.Bind(config, knownBiomes);
    }

    public void BindDiagnostics(ConfigFile config)
    {
        ArmorBiomeConfig.BindDiagnostics(config);
    }

    public ScoringEvaluation Evaluate(MonsterAI ai, Character self, Player player)
    {
        int playerRank = ArmorBiomeScore.GetPlayerRank(player);
        int enemyRank = ArmorBiomeScore.GetEnemyRank(ai);
        int margin = ArmorBiomeConfig.GetMargin();
        string failureReason = ArmorBiomeRules.GetFailureReason(playerRank, enemyRank, margin);
        return new ScoringEvaluation(failureReason == null, failureReason);
    }

    public string FormatDiagnostic(
        MonsterAI ai,
        Character self,
        Player player,
        in DiagnosticRules.Context context
    )
    {
        return ArmorBiomeDiagnosticRules.Format(in context);
    }

    public void GetDiagnosticScores(
        MonsterAI ai,
        Character self,
        Player player,
        out float playerScore,
        out float enemyScore
    )
    {
        playerScore = 0f;
        enemyScore = 0f;
    }

    public string FormatLogFields()
    {
        string order = string.Join(", ", ArmorBiomeConfig.ActiveOrder ?? Array.Empty<string>());
        return $"ArmorBiomeMargin={ArmorBiomeConfig.GetMargin()}, BiomeOrder={order}, "
            + $"ArmorBiomeChangeMessage={ArmorBiomeConfig.IsChangeMessageEnabled()}, "
            + $"ArmorBiomePauseMessage={ArmorBiomeConfig.IsPauseMessageEnabled()}, "
            + $"ArmorBiomeLocalizedNames={ArmorBiomeConfig.GetBiomeNamesMode()}, "
            + $"ArmorIngredientLogs={ArmorBiomeConfig.IsArmorLogsEnabled()}";
    }
}
