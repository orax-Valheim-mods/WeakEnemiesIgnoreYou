using System;
using System.Collections.Generic;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Valheim adapter for GearRules: reads the equipped items of a character, or
/// the replicated equipment of a remote player, and turns them into the gear
/// score with the configured score formulas (ScoreFormula for players,
/// EnemyScoreFormula for enemies). The arithmetic itself lives in
/// GearRules and FormulaRules so it can be tested without launching the game.
/// </summary>
internal static class GearScore
{
    private static readonly Dictionary<Character, CachedScore> Cache =
        new Dictionary<Character, CachedScore>();

    private static readonly FormulaSlot PlayerFormula = new FormulaSlot(
        FormulaRules.FormulaKind.Player
    );

    private static readonly FormulaSlot EnemyFormula = new FormulaSlot(
        FormulaRules.FormulaKind.Enemy
    );

    private struct CachedScore : CharacterCache.IEntry
    {
        public float Time;
        public float Score;

        float CharacterCache.IEntry.Time
        {
            get => Time;
            set => Time = value;
        }
    }

    /// <summary>
    /// Player ScoreFormula placeholder values of a character, clamped the same
    /// way FormulaRules.Evaluate uses them.
    /// </summary>
    public readonly struct ScoreInputs
    {
        public ScoreInputs(float armor, float weaponDamage, float health, float stamina, float eitr)
        {
            Armor = armor;
            WeaponDamage = weaponDamage;
            Health = health;
            Stamina = stamina;
            Eitr = eitr;
        }

        public float Armor { get; }
        public float WeaponDamage { get; }
        public float Health { get; }
        public float Stamina { get; }
        public float Eitr { get; }
    }

    /// <summary>
    /// Recompiles the configured ScoreFormula for players and EnemyScoreFormula
    /// for enemies when their text changed and clears the cached scores.
    /// Invalid formulas log a warning and fall back to the role's default
    /// formula (DefaultFormula for players, DefaultEnemyFormula for enemies).
    /// </summary>
    public static void ReloadFormula()
    {
        bool playerChanged = ReloadSlot(PlayerFormula, ScoreFormulaConfig.Entry?.Value);
        bool enemyChanged = ReloadSlot(EnemyFormula, ScoreFormulaConfig.EnemyEntry?.Value);
        if (playerChanged || enemyChanged)
            Cache.Clear();
    }

    private static bool ReloadSlot(FormulaSlot slot, string text)
    {
        bool changed = slot.Reload(text, out string error);
        if (changed && error != null)
        {
            WeakEnemiesIgnoreYou.Log?.LogWarning(
                $"Invalid {FormulaRules.GetLabel(slot.Kind)}: {error} "
                    + "Falling back to the default formula."
            );
        }
        return changed;
    }

    private static float EvaluateScore(
        float armor,
        float weaponDamage,
        int level,
        float health,
        float stamina,
        float eitr,
        bool enemy
    )
    {
        ReloadFormula();
        FormulaSlot slot = enemy ? EnemyFormula : PlayerFormula;
        float score = slot.Evaluate(
            armor,
            weaponDamage,
            level,
            health,
            stamina,
            eitr,
            out bool warnFallback
        );
        if (warnFallback)
        {
            WeakEnemiesIgnoreYou.Log?.LogWarning(
                $"{FormulaRules.GetLabel(slot.Kind)} did not return a finite number at runtime. "
                    + "Falling back to the default formula."
            );
        }
        if (!float.IsNaN(score))
            return score;
        return GearRules.ComputeScore(armor, weaponDamage, level, health, stamina, eitr);
    }

    /// <summary>
    /// Drops the cached score of the character so the next Get reads the
    /// current equipment and stats. Called by
    /// ArmorBiomeScore.NotifyLocalArmorChanged when the local player equips or
    /// unequips any item, so normal gear changes update the ScoreFormula
    /// result without waiting for the scoring cache delay.
    /// </summary>
    public static void Invalidate(Character character)
    {
        if (character != null)
            Cache.Remove(character);
    }

    /// <summary>
    /// Returns the cached equipment score of the character, recomputed at most
    /// every ScoringConfig.GetCacheDuration seconds (default 1 s).
    /// </summary>
    public static float Get(Character character)
    {
        if (character == null)
            return 0f;

        float now = Time.time;
        if (
            Cache.TryGetValue(character, out CachedScore cached)
            && now - cached.Time < ScoringConfig.GetCacheDuration()
        )
            return cached.Score;

        float score = Compute(character);
        CharacterCache.Trim(Cache, now, ScoringConfig.GetCacheDuration());
        Cache[character] = new CachedScore { Time = now, Score = score };
        return score;
    }

    private static float Compute(Character character)
    {
        if (character is Player player && player != Player.m_localPlayer)
        {
            // A remote player's inventory lives on their own machine; only the
            // equipment hashes are replicated in the ZDO.
            float remoteScore = ComputeFromZdo(player);
            if (remoteScore > 0f)
                return remoteScore;
        }

        CollectInputs(
            character,
            out float armor,
            out float weapon,
            out int level,
            out float health,
            out float stamina,
            out float eitr
        );
        return EvaluateScore(armor, weapon, level, health, stamina, eitr, character is not Player);
    }

    /// <summary>
    /// Returns the ScoreFormula placeholder values of a character: armor sum,
    /// best weapon damage, total health, total stamina and total Eitr. Negative
    /// armor, weapon damage, health, stamina and Eitr count as 0, as in the
    /// formula.
    /// </summary>
    public static ScoreInputs GetScoreInputs(Character character)
    {
        if (character == null)
            return new ScoreInputs(0f, 0f, 0f, 0f, 0f);
        CollectInputs(
            character,
            out float armor,
            out float weaponDamage,
            out _,
            out float health,
            out float stamina,
            out float eitr
        );
        return new ScoreInputs(
            Math.Max(0f, armor),
            Math.Max(0f, weaponDamage),
            Math.Max(0f, health),
            Math.Max(0f, stamina),
            Math.Max(0f, eitr)
        );
    }

    private static void CollectInputs(
        Character character,
        out float armor,
        out float weapon,
        out int level,
        out float health,
        out float stamina,
        out float eitr
    )
    {
        armor = 0f;
        weapon = 0f;
        level = character.GetLevel();
        health = character.GetMaxHealth();
        stamina = character.GetMaxStamina();
        eitr = character.GetMaxEitr();

        if (character is Humanoid humanoid)
        {
            Inventory inventory = humanoid.GetInventory();
            List<ItemDrop.ItemData> items = inventory != null ? inventory.GetAllItems() : null;
            if (items != null)
            {
                if (character is Player)
                {
                    // Players count armor from equipped pieces and weapon damage
                    // from the equipped weapon; when no weapon is equipped, the
                    // best weapon in the hotbar (inventory grid row 0) counts
                    // instead. The internal item list is read directly so no
                    // temporary list or LINQ pipeline is allocated.
                    bool hasEquippedWeapon = false;
                    float hotbarWeapon = 0f;
                    for (int i = 0; i < items.Count; i++)
                    {
                        ItemDrop.ItemData item = items[i];
                        if (item == null)
                            continue;
                        if (item.m_equipped)
                        {
                            AccumulateArmor(item, ref armor);
                            if (IsWeapon(item))
                            {
                                AccumulateWeapon(item, ref weapon);
                                hasEquippedWeapon = true;
                            }
                        }
                        else if (item.m_gridPos.y == 0)
                        {
                            AccumulateWeapon(item, ref hotbarWeapon);
                        }
                    }
                    if (!hasEquippedWeapon)
                        weapon = hotbarWeapon;
                }
                else
                {
                    // Enemies count their whole carried loadout because the AI
                    // equips weapons and armor from its inventory during combat,
                    // which must not change its score.
                    for (int i = 0; i < items.Count; i++)
                    {
                        ItemDrop.ItemData item = items[i];
                        AccumulateArmor(item, ref armor);
                        AccumulateWeapon(item, ref weapon);
                    }
                }
            }

            // Enemies may also use a natural attack (claws, bite...) that is not
            // an inventory item. Players' bare fists are not equipment.
            if (character is not Player)
            {
                ItemDrop.ItemData current = humanoid.GetCurrentWeapon();
                if (current != null && current.m_shared != null)
                    AccumulateWeapon(current, ref weapon);
            }
        }
    }

    private static void AccumulateArmor(ItemDrop.ItemData item, ref float armor)
    {
        if (item == null || item.m_shared == null)
            return;
        if (
            ItemCategoryAdapter.GetCategory(item.m_shared.m_itemType)
            != GearRules.ItemCategory.Armor
        )
            return;
        float weapon = 0f;
        GearRules.Accumulate(
            GearRules.ItemCategory.Armor,
            item.GetArmor(),
            0f,
            ref armor,
            ref weapon
        );
    }

    private static bool IsWeapon(ItemDrop.ItemData item)
    {
        return item != null
            && item.m_shared != null
            && ItemCategoryAdapter.GetCategory(item.m_shared.m_itemType)
                == GearRules.ItemCategory.Weapon;
    }

    private static void AccumulateWeapon(ItemDrop.ItemData item, ref float weapon)
    {
        if (!IsWeapon(item))
            return;
        float armor = 0f;
        GearRules.Accumulate(
            GearRules.ItemCategory.Weapon,
            0f,
            item.GetDamage().GetTotalDamage(),
            ref armor,
            ref weapon
        );
    }

    private static float ComputeFromZdo(Player player)
    {
        ZNetView nview = player.GetComponent<ZNetView>();
        ZDO zdo = nview != null ? nview.GetZDO() : null;
        ObjectDB db = ObjectDB.instance;
        if (zdo == null || !zdo.IsValid() || db == null)
            return 0f;

        float armor = 0f;
        float weapon = 0f;

        // Chest, leg and helmet qualities are not replicated in the ZDO: those
        // pieces count at quality 1. Right hand, left hand and shoulder
        // qualities are replicated.
        AddZdoItem(
            db,
            zdo.GetInt(ZDOVars.s_helmetItem),
            GearRules.GetZdoQuality(false, 0),
            ref armor,
            ref weapon
        );
        AddZdoItem(
            db,
            zdo.GetInt(ZDOVars.s_chestItem),
            GearRules.GetZdoQuality(false, 0),
            ref armor,
            ref weapon
        );
        AddZdoItem(
            db,
            zdo.GetInt(ZDOVars.s_legItem),
            GearRules.GetZdoQuality(false, 0),
            ref armor,
            ref weapon
        );
        AddZdoItem(
            db,
            zdo.GetInt(ZDOVars.s_shoulderItem),
            GearRules.GetZdoQuality(true, zdo.GetInt(ZDOVars.s_shoulderItemQuality, 1)),
            ref armor,
            ref weapon
        );
        AddZdoItem(
            db,
            zdo.GetInt(ZDOVars.s_rightItem),
            GearRules.GetZdoQuality(true, zdo.GetInt(ZDOVars.s_rightItemQuality, 1)),
            ref armor,
            ref weapon
        );
        AddZdoItem(
            db,
            zdo.GetInt(ZDOVars.s_leftItem),
            GearRules.GetZdoQuality(true, zdo.GetInt(ZDOVars.s_leftItemQuality, 1)),
            ref armor,
            ref weapon
        );

        return EvaluateScore(
            armor,
            weapon,
            player.GetLevel(),
            player.GetMaxHealth(),
            player.GetMaxStamina(),
            player.GetMaxEitr(),
            false
        );
    }

    private static void AddZdoItem(
        ObjectDB db,
        int hash,
        int quality,
        ref float armor,
        ref float weapon
    )
    {
        if (hash == 0)
            return;

        GameObject prefab = db.GetItemPrefab(hash);
        ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
        ItemDrop.ItemData.SharedData shared = drop != null ? drop.m_itemData.m_shared : null;
        if (shared == null)
            return;

        GearRules.ItemCategory category = ItemCategoryAdapter.GetCategory(shared.m_itemType);
        if (category == GearRules.ItemCategory.Armor)
        {
            GearRules.Accumulate(
                category,
                GearRules.GetItemArmor(shared.m_armor, shared.m_armorPerLevel, quality),
                0f,
                ref armor,
                ref weapon
            );
        }
        else if (category == GearRules.ItemCategory.Weapon)
        {
            GearRules.Accumulate(
                category,
                0f,
                GearRules.GetItemDamage(
                    shared.m_damages.GetTotalDamage(),
                    shared.m_damagesPerLevel.GetTotalDamage(),
                    quality
                ),
                ref armor,
                ref weapon
            );
        }
    }
}
