using System;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure equipment score rules shared by the game adapters and the command line
/// tests. No Unity or Valheim type is referenced here.
/// </summary>
internal static class GearRules
{
    public const float LevelDamageStep = 0.5f;

    public const int UnsyncedArmorQuality = 1;

    public enum ItemCategory
    {
        Other,
        Armor,
        Weapon,
    }

    /// <summary>
    /// Star level damage factor used by Attack.GetLevelDamageFactor: x1 for a
    /// one star character, x1.5 for two stars and x2 for three stars.
    /// </summary>
    public static float GetLevelFactor(int level)
    {
        return 1f + Math.Max(0, level - 1) * LevelDamageStep;
    }

    /// <summary>
    /// Last-resort score with all placeholders: armor, weapon damage, total
    /// health, total stamina and total Eitr, multiplied by the star level
    /// factor. It is used only when the configured formula and the role default
    /// formula both fail. Negative values count as 0.
    /// </summary>
    public static float ComputeScore(
        float armor,
        float weaponDamage,
        int level,
        float health,
        float stamina,
        float eitr
    )
    {
        return (
                Math.Max(0f, armor)
                + Math.Max(0f, weaponDamage)
                + Math.Max(0f, health)
                + Math.Max(0f, stamina)
                + Math.Max(0f, eitr)
            ) * GetLevelFactor(level);
    }

    /// <summary>
    /// Armor of one item, matching ItemDrop.ItemData.GetArmor(quality, 0):
    /// base armor plus armor per quality level above 1.
    /// </summary>
    public static float GetItemArmor(float baseArmor, float armorPerLevel, int quality)
    {
        return baseArmor + Math.Max(0, quality - 1) * armorPerLevel;
    }

    /// <summary>
    /// Total damage of one weapon item, matching the total of
    /// ItemDrop.ItemData.GetDamage(quality, 0): base total damage plus per
    /// quality level total damage above 1.
    /// </summary>
    public static float GetItemDamage(float baseTotalDamage, float perLevelTotalDamage, int quality)
    {
        return baseTotalDamage + Math.Max(0, quality - 1) * perLevelTotalDamage;
    }

    /// <summary>
    /// Quality of an equipment slot rebuilt from a remote player's ZDO: synced
    /// slots (right hand, left hand, shoulder) use the stored quality clamped to
    /// at least 1, other armor slots count at quality 1 because their quality is
    /// not replicated.
    /// </summary>
    public static int GetZdoQuality(bool qualityIsSynced, int storedQuality)
    {
        return qualityIsSynced ? Math.Max(1, storedQuality) : UnsyncedArmorQuality;
    }

    public static void Accumulate(
        ItemCategory category,
        float itemArmor,
        float itemDamage,
        ref float armor,
        ref float weaponDamage
    )
    {
        if (category == ItemCategory.Armor)
            armor += itemArmor;
        else if (category == ItemCategory.Weapon && itemDamage > weaponDamage)
            weaponDamage = itemDamage;
    }

    /// <summary>
    /// A player is stronger only when its score is strictly higher: equal or
    /// lower scores keep the vanilla behavior.
    /// </summary>
    public static bool IsStronger(float playerScore, float enemyScore)
    {
        return playerScore > enemyScore;
    }

    /// <summary>
    /// Returns the ScoreFormula diagnostic failure reason when the player is
    /// not stronger, or null when the player is stronger.
    /// </summary>
    public static string GetFailureReason(float playerScore, float enemyScore)
    {
        return IsStronger(playerScore, enemyScore) ? null : "player score not higher";
    }
}
