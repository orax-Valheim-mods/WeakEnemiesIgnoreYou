using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou.Tests;

/// <summary>
/// Command line tests of the pure equipment score, formula, fear and biome
/// rules. They use the same source files as the mod.
/// </summary>
internal static class GearRulesTests
{
    public static void Run()
    {
        Check.Group("gear score rules", GearScoreRules);
        Check.Group("formula rules", FormulaRuleChecks);
        Check.Group("fear rules", FearRuleChecks);
        Check.Group("diagnostic rules", DiagnosticRuleChecks);
        Check.Group("console command rules", CommandRuleChecks);
        Check.Group("console command config migration", CommandMigrationChecks);
        Check.Group("legacy config migration", LegacyMigrationChecks);
        Check.Group("biome rules", BiomeRuleChecks);
        Check.Group("armor biome rules", ArmorBiomeRuleChecks);
        Check.Group("armor biome message rules", ArmorBiomeMessageRuleChecks);
        Check.Group("armor biome name rules", ArmorBiomeNameRuleChecks);
        Check.Group("crown rules", CrownRuleChecks);
    }

    private static void GearScoreRules()
    {
        // Armor plus weapon damage, star level multiplier.
        Check.Near(
            "score: armor 20 + weapon 30 at level 1 is 50",
            50f,
            GearRules.ComputeScore(20f, 30f, 1, 0f, 0f, 0f)
        );
        Check.Near(
            "score: 2 stars scales armor and weapon by 1.5",
            45f,
            GearRules.ComputeScore(10f, 20f, 2, 0f, 0f, 0f)
        );
        Check.Near(
            "score: 3 stars scales armor and weapon by 2",
            60f,
            GearRules.ComputeScore(10f, 20f, 3, 0f, 0f, 0f)
        );
        Check.Near(
            "score: level 0 is treated like level 1",
            30f,
            GearRules.ComputeScore(10f, 20f, 0, 0f, 0f, 0f)
        );
        Check.Near("level factor level 1 is 1", 1f, GearRules.GetLevelFactor(1));
        Check.Near("level factor level 2 is 1.5", 1.5f, GearRules.GetLevelFactor(2));
        Check.Near("level factor level 3 is 2", 2f, GearRules.GetLevelFactor(3));

        // Missing weapon or missing armor.
        Check.Near(
            "score: missing weapon keeps armor only",
            20f,
            GearRules.ComputeScore(20f, 0f, 1, 0f, 0f, 0f)
        );
        Check.Near(
            "score: missing armor keeps weapon only",
            30f,
            GearRules.ComputeScore(0f, 30f, 1, 0f, 0f, 0f)
        );
        Check.Near(
            "score: no equipment at all is 0",
            0f,
            GearRules.ComputeScore(0f, 0f, 1, 0f, 0f, 0f)
        );
        Check.Near(
            "score: negative values count as 0",
            15f,
            GearRules.ComputeScore(-10f, 15f, 1, 0f, 0f, 0f)
        );

        // Item quality formulas, as used for items rebuilt from a remote ZDO.
        Check.Near("item armor quality 1", 10f, GearRules.GetItemArmor(10f, 1f, 1));
        Check.Near("item armor quality 2", 11f, GearRules.GetItemArmor(10f, 1f, 2));
        Check.Near("item armor quality 3", 12f, GearRules.GetItemArmor(10f, 1f, 3));
        Check.Near("item armor quality below 1", 10f, GearRules.GetItemArmor(10f, 1f, 0));
        Check.Near("item damage quality 1", 30f, GearRules.GetItemDamage(30f, 5f, 1));
        Check.Near("item damage quality 2", 35f, GearRules.GetItemDamage(30f, 5f, 2));
        Check.Near("item damage quality 3", 40f, GearRules.GetItemDamage(30f, 5f, 3));
        Check.Near("item damage quality below 1", 30f, GearRules.GetItemDamage(30f, 5f, 0));

        // Remote player ZDO quality rules: right/left/shoulder are synced,
        // chest/legs/helmet are not.
        Check.Equal("zdo synced quality 3 is kept", 3, GearRules.GetZdoQuality(true, 3));
        Check.Equal("zdo synced quality 0 clamps to 1", 1, GearRules.GetZdoQuality(true, 0));
        Check.Equal(
            "zdo synced negative quality clamps to 1",
            1,
            GearRules.GetZdoQuality(true, -4)
        );
        Check.Equal(
            "zdo unsynced armor quality always counts as 1",
            1,
            GearRules.GetZdoQuality(false, 3)
        );

        // Item aggregation: armor pieces add up, weapons keep the best one,
        // other items are ignored.
        float armor = 0f;
        float weapon = 0f;
        GearRules.Accumulate(GearRules.ItemCategory.Armor, 10f, 0f, ref armor, ref weapon);
        GearRules.Accumulate(GearRules.ItemCategory.Armor, 5f, 0f, ref armor, ref weapon);
        GearRules.Accumulate(GearRules.ItemCategory.Weapon, 0f, 20f, ref armor, ref weapon);
        GearRules.Accumulate(GearRules.ItemCategory.Weapon, 0f, 15f, ref armor, ref weapon);
        GearRules.Accumulate(GearRules.ItemCategory.Weapon, 0f, 25f, ref armor, ref weapon);
        GearRules.Accumulate(GearRules.ItemCategory.Other, 100f, 100f, ref armor, ref weapon);
        Check.Near("aggregate: armor pieces sum", 15f, armor);
        Check.Near("aggregate: best weapon wins, other items ignored", 25f, weapon);
        Check.Near(
            "aggregate: score is armor 15 + weapon 25",
            40f,
            GearRules.ComputeScore(armor, weapon, 1, 0f, 0f, 0f)
        );

        // Strict comparison: equal or lower score keeps vanilla behavior.
        Check.True("stronger: player 50 vs enemy 40", GearRules.IsStronger(50f, 40f));
        Check.True("equal scores are not stronger", !GearRules.IsStronger(40f, 40f));
        Check.True("weaker player 40 vs enemy 50 is not stronger", !GearRules.IsStronger(40f, 50f));
        Check.True("no equipment 0 vs 0 is not stronger", !GearRules.IsStronger(0f, 0f));
        Check.True("any gear 1 vs enemy 0 is stronger", GearRules.IsStronger(1f, 0f));

        // Remote player reconstruction: helmet q1 unsynced, chest q1 unsynced,
        // legs q1 unsynced, shoulder synced q2, sword synced q3, shield ignored.
        float remoteArmor = 0f;
        float remoteWeapon = 0f;
        GearRules.Accumulate(
            GearRules.ItemCategory.Armor,
            GearRules.GetItemArmor(10f, 1f, GearRules.GetZdoQuality(false, 0)),
            0f,
            ref remoteArmor,
            ref remoteWeapon
        );
        GearRules.Accumulate(
            GearRules.ItemCategory.Armor,
            GearRules.GetItemArmor(20f, 2f, GearRules.GetZdoQuality(false, 0)),
            0f,
            ref remoteArmor,
            ref remoteWeapon
        );
        GearRules.Accumulate(
            GearRules.ItemCategory.Armor,
            GearRules.GetItemArmor(15f, 1f, GearRules.GetZdoQuality(false, 0)),
            0f,
            ref remoteArmor,
            ref remoteWeapon
        );
        GearRules.Accumulate(
            GearRules.ItemCategory.Armor,
            GearRules.GetItemArmor(2f, 1f, GearRules.GetZdoQuality(true, 2)),
            0f,
            ref remoteArmor,
            ref remoteWeapon
        );
        GearRules.Accumulate(
            GearRules.ItemCategory.Weapon,
            0f,
            GearRules.GetItemDamage(30f, 5f, GearRules.GetZdoQuality(true, 3)),
            ref remoteArmor,
            ref remoteWeapon
        );
        GearRules.Accumulate(
            GearRules.ItemCategory.Other,
            0f,
            50f,
            ref remoteArmor,
            ref remoteWeapon
        );
        Check.Near("remote zdo: armor total is 48", 48f, remoteArmor);
        Check.Near("remote zdo: weapon damage total is 40", 40f, remoteWeapon);
        Check.Near(
            "remote zdo: score is armor 48 + weapon 40",
            88f,
            GearRules.ComputeScore(remoteArmor, remoteWeapon, 1, 0f, 0f, 0f)
        );

        // Starred enemy vs player scenario.
        float ironPlayer = GearRules.ComputeScore(42f, 55f, 1, 0f, 0f, 0f);
        float twoStarEnemy = GearRules.ComputeScore(0f, 20f, 2, 0f, 0f, 0f);
        Check.Near("iron player score is 97", 97f, ironPlayer);
        Check.Near("2-star enemy with 20 weapon damage is 30", 30f, twoStarEnemy);
        Check.True(
            "iron player is stronger than the 2-star enemy",
            GearRules.IsStronger(ironPlayer, twoStarEnemy)
        );
        Check.True(
            "player with 30 score is not stronger than the 2-star enemy with 30",
            !GearRules.IsStronger(30f, twoStarEnemy)
        );

        // Missing weapon or armor on either side.
        Check.Near(
            "score: player with armor only and no weapon",
            20f,
            GearRules.ComputeScore(20f, 0f, 1, 0f, 0f, 0f)
        );
        Check.True(
            "stronger: armor-only player 20 vs unarmed enemy 0",
            GearRules.IsStronger(20f, 0f)
        );
        Check.True(
            "stronger: weapon-only player 30 vs unarmed enemy 0",
            GearRules.IsStronger(30f, 0f)
        );
        Check.True(
            "stronger: armor-only player 20 vs enemy 20 is equal, not stronger",
            !GearRules.IsStronger(20f, 20f)
        );
        Check.True("stronger: player 21 vs enemy 20", GearRules.IsStronger(21f, 20f));
        Check.True(
            "stronger: unarmed player 0 vs unarmed enemy 0 keeps vanilla",
            !GearRules.IsStronger(0f, 0f)
        );
        Check.True(
            "stronger: player 31 vs 2-star enemy 30",
            GearRules.IsStronger(31f, GearRules.ComputeScore(0f, 20f, 2, 0f, 0f, 0f))
        );

        // Remote player with a single unsynced armor piece, or no gear at all.
        float remoteHelmetOnly = GearRules.ComputeScore(
            GearRules.GetItemArmor(10f, 1f, GearRules.GetZdoQuality(false, 0)),
            0f,
            1,
            0f,
            0f,
            0f
        );
        Check.Near("remote zdo: helmet only, no weapon gives score 10", 10f, remoteHelmetOnly);
        Check.True(
            "remote zdo: helmet-only player is stronger than unarmed enemy",
            GearRules.IsStronger(remoteHelmetOnly, 0f)
        );
        Check.True(
            "remote zdo: no gear player 0 vs unarmed enemy 0 is not stronger",
            !GearRules.IsStronger(GearRules.ComputeScore(0f, 0f, 1, 0f, 0f, 0f), 0f)
        );
    }

    private static void FormulaRuleChecks()
    {
        bool TryCompile(string text, out FormulaRules.Formula formula, out string error)
        {
            return FormulaRules.Compile(
                FormulaRules.FormulaKind.Player,
                text,
                out formula,
                out error
            );
        }

        bool TryCompileEnemy(string text, out FormulaRules.Formula formula, out string error)
        {
            return FormulaRules.Compile(
                FormulaRules.FormulaKind.Enemy,
                text,
                out formula,
                out error
            );
        }

        float Score(string text, float armor, float weapon, int level)
        {
            return ScoreWithStats(text, armor, weapon, level, 0f, 0f, 0f);
        }

        float ScoreWithStats(
            string text,
            float armor,
            float weapon,
            int level,
            float health,
            float stamina,
            float eitr
        )
        {
            bool ok = TryCompile(text, out FormulaRules.Formula formula, out string error);
            float score = ok
                ? formula.Evaluate(armor, weapon, level, health, stamina, eitr)
                : float.NaN;
            Check.True($"formula: '{text}' evaluates with stats", ok && !float.IsNaN(score), error);
            return float.IsNaN(score) ? 0f : score;
        }

        float EnemyScore(string text, float armor, float weapon, int level, float health)
        {
            bool ok = TryCompileEnemy(text, out FormulaRules.Formula formula, out string error);
            float score = ok ? formula.Evaluate(armor, weapon, level, health, 0f, 0f) : float.NaN;
            Check.True(
                $"formula: enemy '{text}' evaluates with stats",
                ok && !float.IsNaN(score),
                error
            );
            return float.IsNaN(score) ? 0f : score;
        }

        Check.Equal(
            "formula: default formula uses English placeholders",
            "{armor} + {weapon} + {health} + {stamina} + {eitr}",
            FormulaRules.DefaultFormula
        );
        Check.Equal(
            "formula: player role label",
            "ScoreFormula",
            FormulaRules.GetLabel(FormulaRules.FormulaKind.Player)
        );
        Check.Equal(
            "formula: enemy role label",
            "EnemyScoreFormula",
            FormulaRules.GetLabel(FormulaRules.FormulaKind.Enemy)
        );
        Check.Equal(
            "formula: player role default formula",
            FormulaRules.DefaultFormula,
            FormulaRules.GetDefaultFormula(FormulaRules.FormulaKind.Player)
        );
        Check.Equal(
            "formula: enemy role default formula",
            FormulaRules.DefaultEnemyFormula,
            FormulaRules.GetDefaultFormula(FormulaRules.FormulaKind.Enemy)
        );
        Check.True(
            "formula: default formula compiles with the built-in parser",
            TryCompile(
                FormulaRules.DefaultFormula,
                out FormulaRules.Formula defaultFormula,
                out string defaultError
            ),
            defaultError
        );
        Check.Near(
            "formula: default armor 20 + weapon 30 level 1 is 50",
            50f,
            Score(FormulaRules.DefaultFormula, 20f, 30f, 1)
        );
        Check.Near(
            "formula: default ignores player level 2",
            30f,
            Score(FormulaRules.DefaultFormula, 10f, 20f, 2)
        );
        Check.Near(
            "formula: default ignores player level 3",
            30f,
            Score(FormulaRules.DefaultFormula, 10f, 20f, 3)
        );
        Check.Near(
            "formula: default ignores player level 0",
            30f,
            Score(FormulaRules.DefaultFormula, 10f, 20f, 0)
        );
        Check.Near(
            "formula: default clamps negative armor to 0",
            15f,
            Score(FormulaRules.DefaultFormula, -10f, 15f, 1)
        );
        Check.Near(
            "formula: default clamps negative weapon to 0",
            20f,
            Score(FormulaRules.DefaultFormula, 20f, -5f, 1)
        );
        Check.Near(
            "formula: default no gear is 0",
            0f,
            Score(FormulaRules.DefaultFormula, 0f, 0f, 1)
        );
        Check.Near(
            "formula: default matches GearRules.ComputeScore for 20/30 level 1",
            GearRules.ComputeScore(20f, 30f, 1, 0f, 0f, 0f),
            Score(FormulaRules.DefaultFormula, 20f, 30f, 1)
        );
        Check.Near(
            "formula: default matches GearRules.ComputeScore for 10/20 level 1",
            GearRules.ComputeScore(10f, 20f, 1, 0f, 0f, 0f),
            Score(FormulaRules.DefaultFormula, 10f, 20f, 1)
        );
        Check.Near(
            "formula: default matches GearRules.ComputeScore for level 0",
            GearRules.ComputeScore(10f, 20f, 0, 0f, 0f, 0f),
            Score(FormulaRules.DefaultFormula, 10f, 20f, 0)
        );
        Check.Near(
            "formula: default includes health, stamina and Eitr",
            205f,
            ScoreWithStats(FormulaRules.DefaultFormula, 10f, 20f, 1, 100f, 50f, 25f)
        );
        Check.Near(
            "formula: default with stats matches GearRules.ComputeScore",
            GearRules.ComputeScore(10f, 20f, 1, 100f, 50f, 25f),
            ScoreWithStats(FormulaRules.DefaultFormula, 10f, 20f, 1, 100f, 50f, 25f)
        );
        Check.Near(
            "formula: default clamps negative health, stamina and Eitr to 0",
            15f,
            ScoreWithStats(FormulaRules.DefaultFormula, 10f, 5f, 1, -100f, -50f, -25f)
        );
        if (defaultFormula != null)
        {
            Check.Near(
                "formula: compiled default formula adds armor and weapon",
                30f,
                defaultFormula.Evaluate(10f, 20f, 2, 0f, 0f, 0f)
            );
            Check.True(
                "formula: default player formula uses the arithmetic fast path",
                defaultFormula.UsesFastPath
            );
            Check.True(
                "formula: default player formula fast path returns NaN for a non-finite result",
                float.IsNaN(defaultFormula.Evaluate(float.PositiveInfinity, 0f, 1, 0f, 0f, 0f))
            );
        }

        Check.Equal(
            "formula: default enemy formula uses armor and health",
            "({armor} + {health}) * 7",
            FormulaRules.DefaultEnemyFormula
        );
        Check.True(
            "formula: default enemy formula compiles with the built-in parser",
            TryCompileEnemy(
                FormulaRules.DefaultEnemyFormula,
                out FormulaRules.Formula defaultEnemyFormula,
                out string defaultEnemyError
            ),
            defaultEnemyError
        );
        if (defaultEnemyFormula != null)
        {
            Check.Near(
                "formula: default enemy formula uses armor and health only",
                770f,
                defaultEnemyFormula.Evaluate(10f, 20f, 1, 100f, 50f, 25f)
            );
            Check.True(
                "formula: default enemy formula uses the arithmetic fast path",
                defaultEnemyFormula.UsesFastPath
            );
            Check.Near(
                "formula: default enemy formula fast path clamps negative armor and health to 0",
                0f,
                defaultEnemyFormula.Evaluate(-10f, 20f, 1, -5f, 50f, 25f)
            );
            Check.True(
                "formula: default enemy formula fast path returns NaN for a non-finite result",
                float.IsNaN(defaultEnemyFormula.Evaluate(float.PositiveInfinity, 0f, 1, 0f, 0f, 0f))
            );
        }
        Check.True(
            "formula: custom formula does not use the arithmetic fast path",
            TryCompile(
                "{armor} + 1",
                out FormulaRules.Formula customFormula,
                out string customFormulaError
            )
                && customFormula != null
                && !customFormula.UsesFastPath
                && !float.IsNaN(customFormula.Evaluate(1f, 0f, 1, 0f, 0f, 0f)),
            customFormulaError
        );
        Check.True(
            "formula: enemy formula rejects the stamina placeholder",
            !TryCompileEnemy("{stamina}", out _, out string enemyStaminaError)
                && enemyStaminaError != null
                && enemyStaminaError.Contains("Unknown placeholder", StringComparison.Ordinal)
                && enemyStaminaError.Contains(
                    "{armor}, {weapon}, {level} or {health}",
                    StringComparison.Ordinal
                )
        );
        Check.True(
            "formula: enemy formula rejects the eitr placeholder",
            !TryCompileEnemy("{armor} + {eitr}", out _, out string enemyEitrError)
                && enemyEitrError != null
                && enemyEitrError.Contains("Unknown placeholder", StringComparison.Ordinal)
        );
        Check.True(
            "formula: enemy formula accepts armor, weapon, level and health",
            TryCompileEnemy(
                "{armor} + {weapon} + {level} + {health}",
                out FormulaRules.Formula enemyFormula,
                out string enemyFormulaError
            )
                && enemyFormula != null
                && !float.IsNaN(enemyFormula.Evaluate(10f, 20f, 2, 100f, 50f, 25f)),
            enemyFormulaError
        );
        Check.Near(
            "formula: enemy level placeholder uses the star level",
            3f,
            EnemyScore("{level}", 0f, 0f, 3, 0f)
        );
        Check.Near(
            "formula: enemy level placeholder clamps to at least 1",
            1f,
            EnemyScore("{level}", 0f, 0f, 0, 0f)
        );
        Check.Near(
            "formula: enemy placeholders map to the right values",
            5013f,
            EnemyScore("{armor} + {weapon} + {level} * 1000 + {health} * 20", 3f, 10f, 3, 100f)
        );
        Check.True(
            "formula: player formula rejects the level placeholder",
            !TryCompile("{level} + {armor}", out _, out string playerLevelError)
                && playerLevelError != null
                && playerLevelError.Contains("Unknown placeholder", StringComparison.Ordinal)
                && playerLevelError.Contains(
                    "{armor}, {weapon}, {health}, {stamina} or {eitr}",
                    StringComparison.Ordinal
                )
        );
        Check.True(
            "formula: empty enemy formula is rejected",
            !TryCompileEnemy("  ", out _, out string emptyEnemyError)
                && emptyEnemyError != null
                && emptyEnemyError.Contains("cannot be empty", StringComparison.Ordinal)
        );
        Check.Near(
            "formula: fallback uses the default player formula when the configured player formula is missing",
            205f,
            FormulaRules.EvaluateOrFallback(
                null,
                defaultFormula,
                10f,
                20f,
                1,
                100f,
                50f,
                25f,
                out _
            )
        );
        Check.Near(
            "formula: fallback uses the default enemy formula when the configured enemy formula is missing",
            770f,
            FormulaRules.EvaluateOrFallback(
                null,
                defaultEnemyFormula,
                10f,
                20f,
                1,
                100f,
                50f,
                25f,
                out _
            )
        );
        Check.True(
            "formula: enemy formula with health compiles",
            TryCompileEnemy(
                "{armor} + {health}",
                out FormulaRules.Formula enemyHealthFormula,
                out string enemyHealthError
            ),
            enemyHealthError
        );
        Check.Near(
            "formula: fallback keeps a valid enemy formula result",
            110f,
            FormulaRules.EvaluateOrFallback(
                enemyHealthFormula,
                defaultEnemyFormula,
                10f,
                20f,
                1,
                100f,
                50f,
                25f,
                out bool validConfiguredFailed
            )
        );
        Check.True(
            "formula: fallback reports no failure for a finite configured formula",
            !validConfiguredFailed
        );
        Check.Near(
            "formula: fallback does not report a failure when the configured formula is missing",
            205f,
            FormulaRules.EvaluateOrFallback(
                null,
                defaultFormula,
                10f,
                20f,
                1,
                100f,
                50f,
                25f,
                out bool missingConfiguredFailed
            )
        );
        Check.True(
            "formula: fallback keeps the failure flag false for a missing configured formula",
            !missingConfiguredFailed
        );
        Check.True(
            "formula: enemy formula with division by health compiles",
            TryCompileEnemy(
                "{armor} / {health}",
                out FormulaRules.Formula enemyHealthDivideFormula,
                out string enemyHealthDivideError
            ),
            enemyHealthDivideError
        );
        Check.Near(
            "formula: enemy formula with division by health evaluates",
            0.2f,
            enemyHealthDivideFormula.Evaluate(20f, 0f, 1, 100f, 0f, 0f)
        );
        Check.True(
            "formula: enemy formula with division by weapon compiles",
            TryCompileEnemy(
                "{armor} / {weapon}",
                out FormulaRules.Formula enemyDivideFormula,
                out string enemyDivideError
            ),
            enemyDivideError
        );
        Check.Near(
            "formula: fallback uses the default enemy formula when the enemy formula returns NaN at runtime",
            770f,
            FormulaRules.EvaluateOrFallback(
                enemyDivideFormula,
                defaultEnemyFormula,
                10f,
                0f,
                1,
                100f,
                50f,
                25f,
                out bool configuredFailed
            )
        );
        Check.True(
            "formula: fallback reports a non-finite configured formula result",
            configuredFailed
        );
        Check.True(
            "formula: fallback returns NaN when both formulas are missing",
            float.IsNaN(
                FormulaRules.EvaluateOrFallback(null, null, 10f, 20f, 1, 100f, 50f, 25f, out _)
            )
        );

        Check.Near(
            "formula: custom armor doubled plus weapon",
            70f,
            Score("({armor} * 2) + {weapon}", 20f, 30f, 1)
        );
        Check.Near(
            "formula: user example with Unicode operators and comma decimal",
            45f,
            Score("({armor} + {weapon}) × 1,5", 10f, 20f, 2)
        );
        Check.Near(
            "formula: placeholders are case-insensitive and ignore inner spaces",
            35f,
            Score("{ ARMOR } + {Weapon}", 20f, 15f, 2)
        );
        Check.Near("formula: operator precedence", 14f, Score("2 + 3 * 4", 0f, 0f, 1));
        Check.Near("formula: modulo operator", 1f, Score("5 % 2", 0f, 0f, 1));
        Check.Near(
            "formula: modulo precedence with addition",
            7f,
            Score("1 + {armor} % 7", 20f, 0f, 1)
        );
        Check.Near(
            "formula: modulo precedence with multiplication",
            4f,
            Score("10 % 4 * 2", 0f, 0f, 1)
        );
        Check.Near(
            "formula: parentheses override precedence",
            20f,
            Score("(2 + 3) * 4", 0f, 0f, 1)
        );
        Check.Near("formula: subtraction is left associative", 5f, Score("10 - 3 - 2", 0f, 0f, 1));
        Check.Near("formula: division is left associative", 2.5f, Score("20 / 4 / 2", 0f, 0f, 1));
        Check.Near("formula: unary minus works", 80f, Score("-{armor} + 100", 20f, 0f, 1));
        Check.Near("formula: constant formula works", 42f, Score("42", 20f, 30f, 1));
        Check.Near(
            "formula: placeholders clamp negative armor and weapon",
            10f,
            Score("{armor} + {weapon}", -5f, 10f, 0)
        );
        Check.Near(
            "formula: negative result is clamped to 0",
            0f,
            Score("{armor} - 100", 20f, 0f, 1)
        );

        Check.Near(
            "formula: total health placeholder",
            120f,
            ScoreWithStats("{health}", 0f, 0f, 1, 120f, 0f, 0f)
        );
        Check.True(
            "formula: player formula with division by health compiles",
            TryCompile(
                "{armor} / {health}",
                out FormulaRules.Formula divideByHealthFormula,
                out string divideByHealthError
            ),
            divideByHealthError
        );
        Check.Near(
            "formula: player formula with division by health evaluates",
            0.25f,
            divideByHealthFormula.Evaluate(25f, 0f, 1, 100f, 0f, 0f)
        );
        Check.Near(
            "formula: player formula with division by health uses the default formula at runtime",
            105f,
            FormulaRules.EvaluateOrFallback(
                divideByHealthFormula,
                defaultFormula,
                10f,
                20f,
                1,
                0f,
                50f,
                25f,
                out _
            )
        );
        Check.True(
            "formula: player formula with division by stamina compiles",
            TryCompile(
                "{armor} / {stamina}",
                out FormulaRules.Formula divideByStaminaFormula,
                out string divideByStaminaError
            ),
            divideByStaminaError
        );
        Check.Near(
            "formula: player formula with division by stamina evaluates",
            0.5f,
            divideByStaminaFormula.Evaluate(25f, 0f, 1, 0f, 50f, 0f)
        );
        Check.True(
            "formula: player formula with division by Eitr compiles",
            TryCompile(
                "{armor} / {eitr}",
                out FormulaRules.Formula divideByEitrFormula,
                out string divideByEitrError
            ),
            divideByEitrError
        );
        Check.Near(
            "formula: player formula with division by Eitr evaluates",
            1f,
            divideByEitrFormula.Evaluate(25f, 0f, 1, 0f, 0f, 25f)
        );
        Check.Near(
            "formula: total stamina placeholder",
            75f,
            ScoreWithStats("{stamina}", 0f, 0f, 1, 0f, 75f, 0f)
        );
        Check.Near(
            "formula: total Eitr placeholder",
            40f,
            ScoreWithStats("{eitr}", 0f, 0f, 1, 0f, 0f, 40f)
        );
        Check.Near(
            "formula: health, stamina and Eitr combine with gear placeholders",
            525f,
            ScoreWithStats(
                "{armor} + {weapon} + {health} + {stamina} + {eitr}",
                25f,
                35f,
                1,
                200f,
                150f,
                115f
            )
        );
        Check.Near(
            "formula: negative health, stamina and Eitr count as 0",
            5f,
            ScoreWithStats("{armor} + {health} + {stamina} + {eitr}", 5f, 0f, 1, -10f, -20f, -30f)
        );
        Check.Near(
            "formula: stat placeholders are case-insensitive and ignore inner spaces",
            135f,
            ScoreWithStats("{ HEALTH } + {Stamina} + { Eitr }", 0f, 0f, 1, 100f, 25f, 10f)
        );
        Check.Near(
            "score: default score adds health, stamina and Eitr",
            205f,
            GearRules.ComputeScore(10f, 20f, 1, 100f, 50f, 25f)
        );
        Check.Near(
            "score: negative health, stamina and Eitr count as 0",
            30f,
            GearRules.ComputeScore(10f, 20f, 1, -100f, -50f, -25f)
        );
        Check.True(
            "formula: null formula is rejected",
            !TryCompile(null, out _, out string nullError) && nullError != null
        );
        Check.True(
            "formula: empty formula is rejected",
            !TryCompile("   ", out _, out string emptyError) && emptyError != null
        );
        Check.True(
            "formula: unknown brace placeholder is rejected",
            !TryCompile("{strength} + 1", out _, out string placeholderError)
                && placeholderError != null
                && placeholderError.Contains("Unknown placeholder")
        );
        Check.True(
            "formula: unknown bare parameter is rejected",
            !TryCompile("strength + 1", out _, out string bareError)
                && bareError != null
                && bareError.Contains("Unknown placeholder")
        );
        Check.True(
            "formula: missing closing brace is rejected",
            !TryCompile("{armor + 1", out _, out string braceError) && braceError != null
        );
        Check.True(
            "formula: missing closing parenthesis is rejected",
            !TryCompile("(1 + 2", out _, out string parenthesisError) && parenthesisError != null
        );
        Check.True(
            "formula: trailing operator is rejected",
            !TryCompile("1 +", out _, out string trailingError) && trailingError != null
        );
        Check.True(
            "formula: unexpected character is rejected",
            !TryCompile("1 $ 2", out _, out string characterError) && characterError != null
        );
        Check.True(
            "formula: adjacent values are rejected",
            !TryCompile("1 2", out _, out string adjacentError) && adjacentError != null
        );
        Check.True(
            "formula: too-long formula is rejected",
            !TryCompile(
                new string('1', FormulaRules.MaxFormulaLength + 1),
                out _,
                out string lengthError
            )
                && lengthError != null
        );
        Check.Near(
            "formula: built-in Max function with argument separator",
            30f,
            Score("Max({armor}, {weapon})", 20f, 30f, 1)
        );
        Check.Near(
            "formula: built-in Max function without spaces around comma",
            30f,
            Score("Max({armor},{weapon})", 20f, 30f, 1)
        );
        Check.Near(
            "formula: Round and Pow example Round(Pow({armor}, 2) + 10, 2)",
            19.86f,
            Score("Round(Pow({armor}, 2) + 10, 2)", 3.14f, 0f, 1)
        );
        Check.Near("formula: Min function", 20f, Score("Min({armor}, {weapon})", 20f, 30f, 1));
        Check.Near("formula: Abs function", 5f, Score("Abs(-5)", 0f, 0f, 1));
        Check.Near("formula: Sqrt function", 5f, Score("Sqrt({armor})", 25f, 0f, 1));
        Check.Near("formula: Floor function", 2f, Score("Floor(2.9)", 0f, 0f, 1));
        Check.Near("formula: Ceiling function", 3f, Score("Ceiling(2.1)", 0f, 0f, 1));
        Check.Near("formula: Truncate function", 2f, Score("Truncate(2.9)", 0f, 0f, 1));
        Check.Near("formula: Sign function", 9f, Score("Sign(0 - 5) + 10", 0f, 0f, 1));
        Check.Near("formula: Log function with base", 2f, Score("Log(100, 10)", 0f, 0f, 1));
        Check.Near("formula: Ln and Exp functions", 1f, Score("Ln(Exp(1))", 0f, 0f, 1));
        Check.Near("formula: Log10 function", 3f, Score("Log10(1000)", 0f, 0f, 1));
        Check.Near("formula: trig functions", 1f, Score("Cos(0) + Sin(0) + Tan(0)", 0f, 0f, 1));
        Check.Near("formula: Atan2 function", 3.1416f, Score("Atan2(1, 1) * 4", 0f, 0f, 1));
        Check.Near(
            "formula: IEEERemainder function",
            9f,
            Score("IEEERemainder(3, 2) + 10", 0f, 0f, 1)
        );
        Check.Near(
            "formula: Round rounds midpoints to even digits",
            2f,
            Score("Round(2.5, 0)", 0f, 0f, 1)
        );
        Check.Near("formula: scientific notation", 100f, Score("1e2", 0f, 0f, 1));
        Check.True(
            "formula: leading plus is rejected",
            !TryCompile("+{armor}", out _, out string leadingPlusError) && leadingPlusError != null
        );
        Check.True(
            "formula: function with too few arguments is rejected",
            !TryCompile("Pow(2)", out _, out string missingArgumentError)
                && missingArgumentError != null
                && missingArgumentError.Contains("expects 2 arguments", StringComparison.Ordinal)
        );
        Check.True(
            "formula: function with too many arguments is rejected",
            !TryCompile("Abs(1, 2)", out _, out string extraArgumentError)
                && extraArgumentError != null
                && extraArgumentError.Contains("expects 1 argument", StringComparison.Ordinal)
        );
        Check.True(
            "formula: function names are case-sensitive",
            !TryCompile("max(1, 2)", out _, out string functionCaseError)
                && functionCaseError != null
                && functionCaseError.Contains("Unknown function", StringComparison.Ordinal)
        );
        Check.True(
            "formula: unknown function is rejected at compile time",
            !TryCompile("Foo({armor})", out _, out string functionError) && functionError != null
        );
        Check.True(
            "formula: comparison operator is rejected at compile time",
            !TryCompile("{armor} > 1", out _, out string typeError)
                && typeError != null
                && typeError.Contains("Unexpected character '>'", StringComparison.Ordinal)
        );
        Check.True(
            "formula: constant division by zero is rejected at compile time",
            !TryCompile("1 / 0", out _, out string divideError)
                && divideError != null
                && divideError.Contains("finite number", StringComparison.Ordinal)
        );
        Check.True(
            "formula: constant overflow is rejected at compile time",
            !TryCompile("Pow(10, 50)", out _, out string overflowError)
                && overflowError != null
                && overflowError.Contains("finite number", StringComparison.Ordinal)
        );
        Check.True(
            "formula: placeholder division by zero compiles",
            TryCompile(
                "{armor} / ({weapon} - {weapon})",
                out FormulaRules.Formula zeroDivisorFormula,
                out string zeroDivisorError
            ),
            zeroDivisorError
        );
        Check.Near(
            "formula: placeholder division by zero uses the default formula at runtime",
            205f,
            FormulaRules.EvaluateOrFallback(
                zeroDivisorFormula,
                defaultFormula,
                10f,
                20f,
                1,
                100f,
                50f,
                25f,
                out _
            )
        );
        Check.True(
            "formula: formula non-finite at the sample health compiles",
            TryCompile(
                "{armor} / ({health} - 100)",
                out FormulaRules.Formula sampleHealthFormula,
                out string sampleHealthError
            ),
            sampleHealthError
        );
        Check.Near(
            "formula: formula non-finite at the sample health evaluates for another health",
            0.5f,
            sampleHealthFormula.Evaluate(25f, 0f, 1, 150f, 0f, 0f)
        );
        Check.Near(
            "formula: formula non-finite at the sample health uses the default formula at runtime",
            125f,
            FormulaRules.EvaluateOrFallback(
                sampleHealthFormula,
                defaultFormula,
                25f,
                0f,
                1,
                100f,
                0f,
                0f,
                out _
            )
        );
        Check.True(
            "formula: compile rejects an invalid formula",
            !TryCompile("1 +", out _, out string compileError) && compileError != null
        );
        Check.True(
            "formula: evaluation returns NaN for a non-finite result",
            TryCompile(
                "{armor} / ({weapon} - {weapon})",
                out FormulaRules.Formula nonFiniteFormula,
                out string nonFiniteCompileError
            ) && float.IsNaN(nonFiniteFormula.Evaluate(10f, 20f, 1, 0f, 0f, 0f)),
            nonFiniteCompileError
        );

        var slot = new FormulaSlot(FormulaRules.FormulaKind.Player);
        Check.True(
            "slot: first reload compiles the default and configured formulas",
            slot.Reload("{armor} + 1", out string slotError)
                && slotError == null
                && slot.Default != null
                && slot.Configured != null
                && slot.Text == "{armor} + 1",
            slotError
        );
        float slotScore = slot.Evaluate(10f, 0f, 1, 0f, 0f, 0f, out bool slotWarn);
        Check.Near("slot: evaluate uses the configured formula", 11f, slotScore);
        Check.True("slot: evaluate does not warn for a finite result", !slotWarn);
        Check.True(
            "slot: reload returns false when the text is unchanged",
            !slot.Reload("{armor} + 1", out string unchangedError) && unchangedError == null
        );
        Check.True(
            "slot: reload compiles an invalid formula and returns its error",
            slot.Reload("{armor} +", out string invalidError) && invalidError != null
        );
        Check.True("slot: invalid formula clears the configured formula", slot.Configured == null);
        float invalidScore = slot.Evaluate(10f, 0f, 1, 0f, 0f, 0f, out bool invalidWarn);
        Check.Near(
            "slot: evaluate uses the default formula when the configured formula is invalid",
            10f,
            invalidScore
        );
        Check.True("slot: invalid formula does not trigger the runtime warning", !invalidWarn);
        Check.True(
            "slot: reload compiles a formula that fails at runtime",
            slot.Reload("{armor} / ({weapon} - {weapon})", out string runtimeError)
                && runtimeError == null
                && slot.Configured != null
        );
        float firstFailScore = slot.Evaluate(10f, 0f, 1, 0f, 0f, 0f, out bool firstWarn);
        Check.Near(
            "slot: non-finite configured result falls back to the default formula",
            10f,
            firstFailScore
        );
        Check.True("slot: first non-finite configured result warns", firstWarn);
        float secondFailScore = slot.Evaluate(10f, 0f, 1, 0f, 0f, 0f, out bool secondWarn);
        Check.Near(
            "slot: repeated non-finite configured result falls back to the default formula",
            10f,
            secondFailScore
        );
        Check.True("slot: repeated non-finite configured result does not warn again", !secondWarn);
        Check.True(
            "slot: unchanged reload does not reset the runtime warning",
            !slot.Reload("{armor} / ({weapon} - {weapon})", out _)
        );
        float unchangedScore = slot.Evaluate(10f, 0f, 1, 0f, 0f, 0f, out bool unchangedWarn);
        Check.Near("slot: unchanged reload keeps the default fallback", 10f, unchangedScore);
        Check.True("slot: unchanged reload keeps the runtime warning silenced", !unchangedWarn);
        Check.True(
            "slot: changed reload resets the runtime warning",
            slot.Reload("{armor} / ({weapon} - {weapon}) + 0", out string resetError)
                && resetError == null
        );
        float resetScore = slot.Evaluate(10f, 0f, 1, 0f, 0f, 0f, out bool resetWarn);
        Check.Near("slot: new failing formula falls back to the default formula", 10f, resetScore);
        Check.True("slot: new failing formula warns once again", resetWarn);
        var enemySlot = new FormulaSlot(FormulaRules.FormulaKind.Enemy);
        Check.True(
            "slot: enemy slot compiles the enemy default formula",
            enemySlot.Reload(FormulaRules.DefaultEnemyFormula, out string enemySlotError)
                && enemySlotError == null
                && enemySlot.Configured != null
                && enemySlot.Default != null,
            enemySlotError
        );
        float enemySlotScore = enemySlot.Evaluate(10f, 20f, 1, 100f, 50f, 25f, out bool enemyWarn);
        Check.Near("slot: enemy slot evaluates the enemy default", 770f, enemySlotScore);
        Check.True("slot: enemy slot does not warn for a finite result", !enemyWarn);

        float customPlayer = Score("({armor} + {weapon}) * 2", 20f, 30f, 2);
        float customEnemy = Score("({armor} + {weapon}) * 2", 20f, 30f, 2);
        Check.Near("formula: custom evaluated score is 100", 100f, customPlayer);
        Check.True(
            "formula: equal custom scores are not stronger",
            !GearRules.IsStronger(customPlayer, customEnemy)
        );
        Check.True(
            "formula: strictly higher custom score is stronger",
            GearRules.IsStronger(customPlayer, customEnemy - 1f)
        );
    }

    private static void FearRuleChecks()
    {
        FearRules.Input Base()
        {
            return new FearRules.Input
            {
                Enabled = true,
                ExcludeBosses = true,
                ExcludeDungeons = true,
                SelfDead = false,
                SelfTamed = false,
                TargetIsPlayer = true,
                TargetDead = false,
                SelfIsBoss = false,
                SelfInDungeon = false,
                HostileToTarget = true,
                IsRetaliating = false,
                TargetWearsCrown = false,
                PlayerStronger = true,
            };
        }

        FearRules.Input WithScores(float playerScore, float enemyScore)
        {
            FearRules.Input input = Base();
            input.PlayerStronger = GearRules.IsStronger(playerScore, enemyScore);
            input.ScoringFailureReason = GearRules.GetFailureReason(playerScore, enemyScore);
            return input;
        }

        FearRules.Input WithArmorBiome(int playerRank, int enemyRank, int margin)
        {
            FearRules.Input input = Base();
            input.PlayerStronger = ArmorBiomeRules.IsStronger(playerRank, enemyRank, margin);
            input.ScoringFailureReason = ArmorBiomeRules.GetFailureReason(
                playerRank,
                enemyRank,
                margin
            );
            return input;
        }

        Check.True("fear: hostile enemy fears a stronger player", FearRules.IsFeared(Base()));
        Check.True("fear: ShouldFear and IsFeared agree", FearRules.ShouldFear(Base()));

        var equal = WithScores(40f, 40f);
        Check.True(
            "fear: equal score keeps vanilla behavior",
            !FearRules.IsFeared(equal) && !FearRules.ShouldFear(equal)
        );
        Check.Equal(
            "fear: equal score reason",
            "player score not higher",
            equal.ScoringFailureReason
        );

        var weaker = WithScores(39f, 40f);
        Check.True(
            "fear: weaker player keeps vanilla behavior",
            !FearRules.IsFeared(weaker) && !FearRules.ShouldFear(weaker)
        );
        Check.True(
            "fear: GearRules GetFailureReason is null when stronger",
            GearRules.GetFailureReason(41f, 40f) == null
        );

        var disabled = Base();
        disabled.Enabled = false;
        Check.True("fear: disabled mod does nothing", !FearRules.IsFeared(disabled));

        var crownEquipped = Base();
        crownEquipped.TargetWearsCrown = true;
        Check.True(
            "fear: player wearing HelmetCrownofValheim disables the mod like Enabled=false",
            !FearRules.ShouldFear(crownEquipped)
                && !FearRules.IsFeared(crownEquipped)
                && !FearRules.ShouldFear(disabled)
                && !FearRules.IsFeared(disabled)
        );

        var bossExcluded = Base();
        bossExcluded.SelfIsBoss = true;
        Check.True(
            "fear: boss excluded by default",
            !FearRules.IsFeared(bossExcluded) && !FearRules.ShouldFear(bossExcluded)
        );

        var bossIncluded = Base();
        bossIncluded.SelfIsBoss = true;
        bossIncluded.ExcludeBosses = false;
        Check.True(
            "fear: boss included when ExcludeBosses is false",
            FearRules.IsFeared(bossIncluded)
        );

        var dungeonExcluded = Base();
        dungeonExcluded.SelfInDungeon = true;
        Check.True(
            "fear: dungeon enemy excluded by default",
            !FearRules.IsFeared(dungeonExcluded) && !FearRules.ShouldFear(dungeonExcluded)
        );

        var playerBuilding = Base();
        playerBuilding.SelfInDungeon = false;
        Check.True(
            "fear: player-building enemy outside a dungeon uses normal comparison",
            FearRules.IsFeared(playerBuilding) && FearRules.ShouldFear(playerBuilding)
        );

        var dungeonIncluded = Base();
        dungeonIncluded.SelfInDungeon = true;
        dungeonIncluded.ExcludeDungeons = false;
        Check.True(
            "fear: dungeon enemy can fear when ExcludeDungeons is false",
            FearRules.IsFeared(dungeonIncluded) && FearRules.ShouldFear(dungeonIncluded)
        );

        var dungeonArmorBiome = WithArmorBiome(7, 0, 1);
        dungeonArmorBiome.SelfInDungeon = true;
        Check.True(
            "fear: excluded dungeon enemy stays aggressive with ArmorBiome",
            !FearRules.IsFeared(dungeonArmorBiome) && !FearRules.ShouldFear(dungeonArmorBiome)
        );
        dungeonArmorBiome.ExcludeDungeons = false;
        var buildingArmorBiome = WithArmorBiome(7, 0, 1);
        buildingArmorBiome.SelfInDungeon = false;
        Check.True(
            "fear: player-building enemy uses normal ArmorBiome comparison",
            FearRules.IsFeared(buildingArmorBiome) && FearRules.ShouldFear(buildingArmorBiome)
        );
        Check.True(
            "fear: dungeon enemy can fear with ArmorBiome when ExcludeDungeons is false",
            FearRules.IsFeared(dungeonArmorBiome)
        );

        var tamed = Base();
        tamed.SelfTamed = true;
        Check.True("fear: tamed creature never fears", !FearRules.IsFeared(tamed));

        var deadSelf = Base();
        deadSelf.SelfDead = true;
        Check.True("fear: dead enemy never fears", !FearRules.IsFeared(deadSelf));

        var deadTarget = Base();
        deadTarget.TargetDead = true;
        Check.True("fear: dead player is never feared", !FearRules.IsFeared(deadTarget));

        bool gatesAgree = true;
        bool strongRulesAgree = true;
        bool weakRulesAgree = true;
        for (int mask = 0; mask < 4096; mask++)
        {
            FearRules.Input grid = new FearRules.Input
            {
                Enabled = (mask & 1) != 0,
                TargetWearsCrown = (mask & 2) != 0,
                SelfDead = (mask & 4) != 0,
                SelfTamed = (mask & 8) != 0,
                TargetIsPlayer = (mask & 16) != 0,
                TargetDead = (mask & 32) != 0,
                ExcludeBosses = (mask & 64) != 0,
                SelfIsBoss = (mask & 128) != 0,
                ExcludeDungeons = (mask & 256) != 0,
                SelfInDungeon = (mask & 512) != 0,
                HostileToTarget = (mask & 1024) != 0,
                IsRetaliating = (mask & 2048) != 0,
            };
            bool expected =
                grid.Enabled
                && !grid.TargetWearsCrown
                && !grid.SelfDead
                && !grid.SelfTamed
                && grid.TargetIsPlayer
                && !grid.TargetDead
                && !(grid.ExcludeBosses && grid.SelfIsBoss)
                && !(grid.ExcludeDungeons && grid.SelfInDungeon)
                && grid.HostileToTarget;
            if (FearRules.PassesCheapGates(in grid) != expected)
                gatesAgree = false;
            grid.PlayerStronger = true;
            if (
                FearRules.ShouldFear(in grid) != expected
                || FearRules.IsFeared(in grid) != (expected && !grid.IsRetaliating)
            )
                strongRulesAgree = false;
            grid.PlayerStronger = false;
            grid.IsRetaliating = false;
            if (FearRules.ShouldFear(in grid) || FearRules.IsFeared(in grid))
                weakRulesAgree = false;
        }
        Check.True(
            "fear: PassesCheapGates matches every gate combination and ShouldFear adds only PlayerStronger",
            gatesAgree && strongRulesAgree && weakRulesAgree
        );

        var notPlayer = Base();
        notPlayer.TargetIsPlayer = false;
        Check.True("fear: non-player target is ignored", !FearRules.IsFeared(notPlayer));

        var notHostile = Base();
        notHostile.HostileToTarget = false;
        Check.True(
            "fear: neutral creature keeps vanilla behavior",
            !FearRules.IsFeared(notHostile)
        );

        var retaliating = Base();
        retaliating.IsRetaliating = true;
        Check.True(
            "fear: enemy fights back while retaliating",
            !FearRules.IsFeared(retaliating) && FearRules.ShouldFear(retaliating)
        );

        var weakerAttackerRetaliating = WithScores(30f, 40f);
        weakerAttackerRetaliating.IsRetaliating = true;
        Check.True(
            "retaliation: weaker attacker never becomes feared",
            !FearRules.IsFeared(weakerAttackerRetaliating)
        );

        var noGear = WithScores(0f, 0f);
        Check.True(
            "fear: unarmed player does not scare an unarmed enemy",
            !FearRules.IsFeared(noGear)
        );

        var equalGear = WithScores(20f, 20f);
        Check.True("fear: equal 20/20 keeps vanilla", !FearRules.IsFeared(equalGear));

        var armorOnly = WithScores(20f, 0f);
        Check.True("fear: armor-only stronger player is feared", FearRules.IsFeared(armorOnly));

        var weaponOnly = WithScores(30f, 0f);
        Check.True("fear: weapon-only stronger player is feared", FearRules.IsFeared(weaponOnly));

        var lox = WithScores(120f, 80f);
        Check.True(
            "fear: wild hostile non-tamed non-boss Lox is feared by a stronger player",
            FearRules.IsFeared(lox) && FearRules.ShouldFear(lox)
        );

        // Live gear scores measured with the diagnostic plugin: normal Goblin
        // 205, Lox 320, GoblinBrute 330. The observed Staff of Embers loadout
        // (Feather cape, Flametal chest and legs, Crown of Valheim, armor 127
        // + weapon 240) scores 367; the armor-only loadout scores 127.
        var liveGoblin = WithScores(367f, 205f);
        Check.True("live 367: current player fears normal Goblin", FearRules.IsFeared(liveGoblin));
        var liveLox = WithScores(367f, 320f);
        Check.True("live 367: current player fears Lox", FearRules.IsFeared(liveLox));
        liveGoblin.IsRetaliating = true;
        liveLox.IsRetaliating = true;
        Check.True(
            "live 367: hit Goblin and Lox retaliate",
            !FearRules.IsFeared(liveGoblin) && !FearRules.IsFeared(liveLox)
        );
        // Live timestamped snapshot at 22:18: THSwordGold_FrostFire (286)
        // plus the 127 armor loadout scores 413 against Goblin 205 and Lox 320.
        var live413Goblin = WithScores(413f, 205f);
        Check.True(
            "live 413: current player fears normal Goblin",
            FearRules.IsFeared(live413Goblin)
        );
        var live413Lox = WithScores(413f, 320f);
        Check.True("live 413: current player fears Lox", FearRules.IsFeared(live413Lox));
        live413Goblin.IsRetaliating = true;
        live413Lox.IsRetaliating = true;
        Check.True(
            "live 413: hit Goblin and Lox retaliate",
            !FearRules.IsFeared(live413Goblin) && !FearRules.IsFeared(live413Lox)
        );

        var pickaxeLoadout = WithScores(225f, 205f);
        Check.True(
            "live 225: pickaxe loadout fears normal Goblin",
            FearRules.IsFeared(pickaxeLoadout)
        );
        var loxAgainstPickaxe = WithScores(225f, 320f);
        Check.True(
            "live 225: stronger Lox stays aggressive",
            !FearRules.IsFeared(loxAgainstPickaxe) && !FearRules.ShouldFear(loxAgainstPickaxe)
        );

        var armorOnlyLive = WithScores(127f, 205f);
        Check.True(
            "live 127: armor-only player is weaker than normal Goblin",
            !FearRules.IsFeared(armorOnlyLive) && !FearRules.ShouldFear(armorOnlyLive)
        );
        var loxAgainstArmorOnly = WithScores(127f, 320f);
        Check.True(
            "live 127: Lox stays aggressive against armor-only player",
            !FearRules.IsFeared(loxAgainstArmorOnly) && !FearRules.ShouldFear(loxAgainstArmorOnly)
        );

        // Retaliation after being attacked: the enemy fights back regardless
        // of its gear score while it still targets its attacker.
        var brute = WithScores(120f, 60f);
        Check.True(
            "fear: lower-gear GoblinBrute stays passive before it is attacked",
            FearRules.IsFeared(brute)
        );
        brute.IsRetaliating = true;
        Check.True(
            "retaliation: lower-gear GoblinBrute fights back after being attacked",
            !FearRules.IsFeared(brute) && FearRules.ShouldFear(brute)
        );
        lox.IsRetaliating = true;
        Check.True(
            "retaliation: feared Lox stops being passive while retaliating",
            !FearRules.IsFeared(lox) && FearRules.ShouldFear(lox)
        );
        lox.IsRetaliating = false;
        Check.True(
            "fear: feared Lox returns to passive once retaliation ends",
            FearRules.IsFeared(lox)
        );

        var armorBiome = WithArmorBiome(2, 1, 1);
        Check.True(
            "fear: ArmorBiome method ignores gear scores and fears a lower biome enemy",
            FearRules.IsFeared(armorBiome) && FearRules.ShouldFear(armorBiome)
        );
        var armorBiomeCrown = armorBiome;
        armorBiomeCrown.TargetWearsCrown = true;
        Check.True(
            "fear: ArmorBiome player wearing HelmetCrownofValheim disables the mod",
            !FearRules.IsFeared(armorBiomeCrown) && !FearRules.ShouldFear(armorBiomeCrown)
        );
        var armorBiomeEqual = WithArmorBiome(2, 2, 1);
        Check.True(
            "fear: ArmorBiome method keeps a same-biome enemy aggressive",
            !FearRules.IsFeared(armorBiomeEqual) && !FearRules.ShouldFear(armorBiomeEqual)
        );
        armorBiomeEqual.IsRetaliating = true;
        Check.True(
            "fear: ArmorBiome method still lets a retaliating enemy fight back",
            !FearRules.IsFeared(armorBiomeEqual)
        );
        var armorBiomeUnknown = WithArmorBiome(-1, 0, 1);
        Check.True(
            "fear: ArmorBiome method never fears with an unknown armor biome",
            !FearRules.IsFeared(armorBiomeUnknown)
        );
        armorBiomeEqual.IsRetaliating = false;
    }

    private static void DiagnosticRuleChecks()
    {
        FearRules.Input Base()
        {
            return new FearRules.Input
            {
                Enabled = true,
                ExcludeBosses = true,
                ExcludeDungeons = true,
                TargetIsPlayer = true,
                HostileToTarget = true,
                PlayerStronger = true,
            };
        }

        var fear = Base();
        Check.Equal(
            "diagnostic: stronger non-retaliating enemy fears the player",
            FearRules.Decision.Fear,
            FearRules.GetDecision(fear)
        );
        Check.Equal("diagnostic: fear reason", "player is stronger", FearRules.GetReason(fear));

        var retaliation = Base();
        retaliation.IsRetaliating = true;
        Check.Equal(
            "diagnostic: stronger retaliating enemy reports retaliation",
            FearRules.Decision.Retaliation,
            FearRules.GetDecision(retaliation)
        );
        Check.Equal(
            "diagnostic: retaliation reason",
            "targets attacker while player is stronger",
            FearRules.GetReason(retaliation)
        );

        var weaker = Base();
        weaker.PlayerStronger = false;
        weaker.ScoringFailureReason = GearRules.GetFailureReason(30f, 40f);
        Check.Equal(
            "diagnostic: weaker player reports vanilla aggression",
            FearRules.Decision.Vanilla,
            FearRules.GetDecision(weaker)
        );
        Check.Equal(
            "diagnostic: score reason",
            "player score not higher",
            FearRules.GetReason(weaker)
        );

        var disabled = Base();
        disabled.Enabled = false;
        Check.Equal("diagnostic: disabled reason", "mod disabled", FearRules.GetReason(disabled));
        var crown = Base();
        crown.TargetWearsCrown = true;
        Check.Equal(
            "diagnostic: crown reason",
            "Crown of Valheim equipped",
            FearRules.GetReason(crown)
        );
        var boss = Base();
        boss.SelfIsBoss = true;
        Check.Equal("diagnostic: boss reason", "boss excluded", FearRules.GetReason(boss));
        var dungeon = Base();
        dungeon.SelfInDungeon = true;
        Check.Equal("diagnostic: dungeon reason", "dungeon excluded", FearRules.GetReason(dungeon));

        var armor = Base();
        armor.PlayerStronger = ArmorBiomeRules.IsStronger(2, 1, 1);
        armor.ScoringFailureReason = ArmorBiomeRules.GetFailureReason(2, 1, 1);
        Check.Equal(
            "diagnostic: ArmorBiome margin reached fears the player",
            FearRules.Decision.Fear,
            FearRules.GetDecision(armor)
        );
        Check.Equal(
            "diagnostic: ArmorBiome fear reason",
            "player is stronger",
            FearRules.GetReason(armor)
        );
        armor.PlayerStronger = ArmorBiomeRules.IsStronger(1, 1, 1);
        armor.ScoringFailureReason = ArmorBiomeRules.GetFailureReason(1, 1, 1);
        Check.Equal(
            "diagnostic: ArmorBiome insufficient margin stays vanilla",
            FearRules.Decision.Vanilla,
            FearRules.GetDecision(armor)
        );
        Check.Equal(
            "diagnostic: ArmorBiome margin reason",
            "armor margin not reached",
            FearRules.GetReason(armor)
        );
        armor.PlayerStronger = ArmorBiomeRules.IsStronger(-1, 1, 1);
        armor.ScoringFailureReason = ArmorBiomeRules.GetFailureReason(-1, 1, 1);
        Check.Equal(
            "diagnostic: unknown player armor biome reason",
            "unknown armor biome",
            FearRules.GetReason(armor)
        );
        armor.PlayerStronger = ArmorBiomeRules.IsStronger(2, -1, 1);
        armor.ScoringFailureReason = ArmorBiomeRules.GetFailureReason(2, -1, 1);
        Check.Equal(
            "diagnostic: unknown enemy origin biome reason",
            "unknown enemy origin biome",
            FearRules.GetReason(armor)
        );
        armor.PlayerStronger = ArmorBiomeRules.IsStronger(2, 1, 1);
        armor.ScoringFailureReason = ArmorBiomeRules.GetFailureReason(2, 1, 1);
        armor.IsRetaliating = true;
        Check.Equal(
            "diagnostic: ArmorBiome retaliation decision",
            FearRules.Decision.Retaliation,
            FearRules.GetDecision(armor)
        );

        var entry = new DiagnosticRules.Context
        {
            EnemyName = "Goblin(Clone)",
            EnemyBiome = "BlackForest",
            EnemyRank = 1,
            PlayerName = "Player(Clone)",
            PlayerBiome = "Swamp",
            PlayerRank = 2,
            Margin = 1,
            Decision = FearRules.Decision.Fear,
            Reason = "player is stronger",
        };
        string armorLine = ArmorBiomeDiagnosticRules.Format(in entry);
        Check.True(
            "diagnostic format: prefix, player armor biome and rank",
            armorLine.StartsWith(DiagnosticRules.Prefix, StringComparison.Ordinal)
                && armorLine.Contains(
                    "Player(Clone) armor biome=Swamp rank=2",
                    StringComparison.Ordinal
                )
        );
        Check.True(
            "diagnostic format: enemy origin biome and rank",
            armorLine.Contains("Goblin(Clone) origin=BlackForest rank=1", StringComparison.Ordinal)
        );
        Check.True(
            "diagnostic format: margin, method, decision and reason",
            armorLine.Contains("margin=1", StringComparison.Ordinal)
                && armorLine.Contains("method=ArmorBiome", StringComparison.Ordinal)
                && armorLine.Contains("decision=fear", StringComparison.Ordinal)
                && armorLine.Contains("reason=player is stronger", StringComparison.Ordinal)
        );

        entry.Decision = FearRules.Decision.Retaliation;
        entry.Reason = "targets attacker while player is stronger";
        Check.True(
            "diagnostic format: retaliation decision",
            ArmorBiomeDiagnosticRules
                .Format(in entry)
                .Contains("decision=retaliation", StringComparison.Ordinal)
        );
        entry.Decision = FearRules.Decision.Vanilla;
        entry.Reason = "armor margin not reached";
        Check.True(
            "diagnostic format: vanilla aggressive decision",
            ArmorBiomeDiagnosticRules
                .Format(in entry)
                .Contains("decision=vanilla aggressive", StringComparison.Ordinal)
                && ArmorBiomeDiagnosticRules
                    .Format(in entry)
                    .Contains("reason=armor margin not reached", StringComparison.Ordinal)
        );
        entry.PlayerBiome = null;
        entry.EnemyBiome = null;
        Check.True(
            "diagnostic format: missing biomes use none and Unknown",
            ArmorBiomeDiagnosticRules
                .Format(in entry)
                .Contains("armor biome=none rank=2", StringComparison.Ordinal)
                && ArmorBiomeDiagnosticRules
                    .Format(in entry)
                    .Contains("origin=Unknown rank=1", StringComparison.Ordinal)
        );

        var formulaEntry = new DiagnosticRules.Context
        {
            EnemyName = "Goblin(Clone)",
            EnemyBiome = "BlackForest",
            EnemyRank = 1,
            PlayerName = "Player(Clone)",
            PlayerBiome = "Swamp",
            PlayerRank = 2,
            Margin = 1,
            Decision = FearRules.Decision.Vanilla,
            Reason = "player score not higher",
        };
        string formulaLine = ScoreFormulaDiagnosticRules.Format(in formulaEntry, 367.5f, 205f);
        Check.True(
            "diagnostic format: ScoreFormula includes scores and method",
            formulaLine.Contains("score=367.5", StringComparison.Ordinal)
                && formulaLine.Contains("score=205", StringComparison.Ordinal)
                && formulaLine.Contains("method=ScoreFormula", StringComparison.Ordinal)
                && formulaLine.Contains("decision=vanilla aggressive", StringComparison.Ordinal)
        );

        Check.True(
            "armor log format: uses a separate armor category prefix",
            ArmorBiomeDiagnosticRules.Prefix == "WeakEnemiesIgnoreYou armor: "
                && DiagnosticRules.Prefix == "WeakEnemiesIgnoreYou diagnostic: "
                && ArmorBiomeDiagnosticRules.Prefix != DiagnosticRules.Prefix
        );
        var armorPiece = new ArmorBiomeDiagnosticRules.ArmorPieceEntry
        {
            Piece = "ArmorIronChest",
            Biome = "Swamp",
            Ingredients = new[]
            {
                new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
                {
                    Ingredient = "Iron",
                    Biome = "Swamp",
                },
                new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
                {
                    Ingredient = "Chain",
                    Biome = "Swamp",
                },
            },
        };
        Check.Equal(
            "armor log format: piece line lists the retained biome and each ingredient biome",
            "WeakEnemiesIgnoreYou armor: Player(Clone) piece=ArmorIronChest biome=Swamp ingredients=[Iron=Swamp, Chain=Swamp].",
            ArmorBiomeDiagnosticRules.FormatArmorPiece("Player(Clone)", armorPiece)
        );
        var emptyPiece = new ArmorBiomeDiagnosticRules.ArmorPieceEntry
        {
            Piece = "HelmetLeather",
            Biome = null,
            Ingredients = null,
        };
        Check.Equal(
            "armor log format: missing piece biome and ingredients use none and empty brackets",
            "WeakEnemiesIgnoreYou armor: Player(Clone) piece=HelmetLeather biome=none ingredients=[].",
            ArmorBiomeDiagnosticRules.FormatArmorPiece("Player(Clone)", emptyPiece)
        );
        var armorPieces = new[]
        {
            new ArmorBiomeDiagnosticRules.ArmorPieceEntry
            {
                Piece = "ArmorIronChest",
                Biome = "Swamp",
                Ingredients = armorPiece.Ingredients,
            },
            new ArmorBiomeDiagnosticRules.ArmorPieceEntry
            {
                Piece = "HelmetBronze",
                Biome = "BlackForest",
                Ingredients = new[]
                {
                    new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
                    {
                        Ingredient = "Bronze",
                        Biome = "BlackForest",
                    },
                },
            },
        };
        Check.Equal(
            "armor log format: summary line lists final biome, rank and piece biomes",
            "WeakEnemiesIgnoreYou armor: Player(Clone) armor biome=Swamp rank=2 pieces=[ArmorIronChest=Swamp, HelmetBronze=BlackForest].",
            ArmorBiomeDiagnosticRules.FormatArmorSummary("Player(Clone)", "Swamp", 2, armorPieces)
        );
        Check.Equal(
            "armor log format: empty equipment summary uses none and rank -1",
            "WeakEnemiesIgnoreYou armor: Player(Clone) armor biome=none rank=-1 pieces=[].",
            ArmorBiomeDiagnosticRules.FormatArmorSummary(
                "Player(Clone)",
                null,
                -1,
                Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>()
            )
        );
        Check.Equal(
            "armor log format: missing ingredient biome uses none",
            "WeakEnemiesIgnoreYou armor: Player(Clone) piece=HelmetTest biome=none ingredients=[Unknown=none].",
            ArmorBiomeDiagnosticRules.FormatArmorPiece(
                "Player(Clone)",
                new ArmorBiomeDiagnosticRules.ArmorPieceEntry
                {
                    Piece = "HelmetTest",
                    Biome = null,
                    Ingredients = new[]
                    {
                        new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
                        {
                            Ingredient = "Unknown",
                            Biome = null,
                        },
                    },
                }
            )
        );
    }

    private static void CommandRuleChecks()
    {
        Check.True(
            "command name: trims, lowercases and accepts one word",
            CommandRules.TryNormalizeCommandName(" ArmorInfo ", out string normalized)
                && normalized == "armorinfo"
        );
        Check.True(
            "command name: empty disables the command",
            CommandRules.TryNormalizeCommandName("   ", out string disabled)
                && disabled == null
                && CommandRules.TryNormalizeCommandName("", out string emptyName)
                && emptyName == null
                && CommandRules.TryNormalizeCommandName(null, out string nullName)
                && nullName == null
        );
        Check.True(
            "command name: rejects spaces and tabs inside",
            !CommandRules.TryNormalizeCommandName("my command", out _)
                && !CommandRules.TryNormalizeCommandName("my\tcommand", out _)
        );
        Check.True(
            "command name: keeps symbols and digits",
            CommandRules.TryNormalizeCommandName("Armor_Info-2", out string custom)
                && custom == "armor_info-2"
        );
        Check.True(
            "command default is WeakEnemiesIgnoreYou with help, armorinfo, armoringredients, biomes and scorevalues subcommands",
            CommandRules.DefaultCommandName == "WeakEnemiesIgnoreYou"
                && CommandRules.HelpSubcommand == "help"
                && CommandRules.ArmorInfoSubcommand == "armorinfo"
                && CommandRules.ArmorIngredientsSubcommand == "armoringredients"
                && CommandRules.BiomesSubcommand == "biomes"
                && CommandRules.ScoreValuesSubcommand == "scorevalues"
                && CommandRules.ScoresSubcommand == "scores"
                && CommandRules.TryNormalizeCommandName(
                    " WeakEnemiesIgnoreYou ",
                    out string weakName
                )
                && weakName == "weakenemiesignoreyou"
        );
        Check.Equal(
            "command display name trims the configured name",
            "MyCmd",
            CommandRules.GetDisplayCommandName(" MyCmd ")
        );
        Check.Equal(
            "command display name falls back to the default when empty",
            "WeakEnemiesIgnoreYou",
            CommandRules.GetDisplayCommandName("  ")
        );
        Check.True(
            "subcommand parsing: reads the second token lowercased and trimmed",
            CommandRules.GetSubcommand(new[] { "weakenemiesignoreyou", "Help" }) == "help"
                && CommandRules.GetSubcommand(new[] { "weakenemiesignoreyou", " armorinfo " })
                    == "armorinfo"
                && CommandRules.GetSubcommand(new[] { "weakenemiesignoreyou", " Biomes " })
                    == "biomes"
                && CommandRules.GetSubcommand(new[] { "weakenemiesignoreyou" }) == null
                && CommandRules.GetSubcommand(new[] { "weakenemiesignoreyou", "   " }) == null
                && CommandRules.GetSubcommand(null) == null
        );
        Check.Equal(
            "command output: help lists the command and all subcommands",
            "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou subcommands=[help, armorinfo, armoringredients, biomes, scorevalues, scores].\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou help - Shows this help.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou armorinfo - Shows the final armor biome, rank, ScoreMethod, ArmorBiomeMargin and each equipped armor piece biome and rank.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou armoringredients - Shows the same summary plus each equipped armor piece recipe ingredients and retained biome.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou biomes - Shows the biomes where enemies are not aggressive and the biomes where enemies are aggressive; requires ScoreMethod ArmorBiome.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou scorevalues - Shows the ScoreFormula placeholder values of the local player: armor, weapon, health, stamina and eitr.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou scores - Shows the ScoreFormula score of the local player and the EnemyScoreFormula score of each nearby enemy; requires ScoreMethod ScoreFormula.",
            string.Join("\n", CommandRules.FormatHelp("WeakEnemiesIgnoreYou"))
        );
        Check.Equal(
            "command output: unknown subcommand names the token and points to help",
            "WeakEnemiesIgnoreYou armor: Unknown subcommand 'bad'. Use WeakEnemiesIgnoreYou help.",
            CommandRules.FormatUnknownSubcommand("WeakEnemiesIgnoreYou", "bad")
        );
        Check.Equal(
            "command dispatch: null, empty or missing subcommand displays help",
            CommandRules.CommandAction.Help,
            CommandRules.ResolveCommand(null).Action
        );
        Check.Equal(
            "command dispatch: empty args displays help",
            CommandRules.CommandAction.Help,
            CommandRules.ResolveCommand(Array.Empty<string>()).Action
        );
        Check.True(
            "command dispatch: no subcommand displays help with no token",
            CommandRules.ResolveCommand(new[] { "weakcmd" }) is var noSubcommand
                && noSubcommand.Action == CommandRules.CommandAction.Help
                && noSubcommand.Subcommand == null
        );
        Check.Equal(
            "command dispatch: blank subcommand displays help",
            CommandRules.CommandAction.Help,
            CommandRules.ResolveCommand(new[] { "weakcmd", "   " }).Action
        );
        Check.True(
            "command dispatch: help subcommand displays help case-insensitively",
            CommandRules.ResolveCommand(new[] { "weakcmd", "HeLp" })
                is { Action: CommandRules.CommandAction.Help, Subcommand: "help" }
                && CommandRules.ResolveCommand(new[] { "weakcmd", "help" })
                    is { Action: CommandRules.CommandAction.Help, Subcommand: "help" }
        );
        Check.True(
            "command dispatch: armorinfo routes to the armor summary case-insensitively",
            CommandRules.ResolveCommand(new[] { "weakcmd", "armorinfo" })
                is { Action: CommandRules.CommandAction.ArmorInfo, Subcommand: "armorinfo" }
                && CommandRules.ResolveCommand(new[] { "weakcmd", "ArMoRInFo" })
                    is { Action: CommandRules.CommandAction.ArmorInfo, Subcommand: "armorinfo" }
        );
        Check.True(
            "command dispatch: armoringredients routes to the ingredients report case-insensitively",
            CommandRules.ResolveCommand(new[] { "weakcmd", "armoringredients" })
                is {
                    Action: CommandRules.CommandAction.ArmorIngredients,
                    Subcommand: "armoringredients"
                }
                && CommandRules.ResolveCommand(new[] { "weakcmd", "ARMORINGREDIENTS" })
                    is {
                        Action: CommandRules.CommandAction.ArmorIngredients,
                        Subcommand: "armoringredients"
                    }
        );
        Check.True(
            "command dispatch: biomes routes to the biome aggression report case-insensitively",
            CommandRules.ResolveCommand(new[] { "weakcmd", "biomes" })
                is { Action: CommandRules.CommandAction.Biomes, Subcommand: "biomes" }
                && CommandRules.ResolveCommand(new[] { "weakcmd", "BIOMES" })
                    is { Action: CommandRules.CommandAction.Biomes, Subcommand: "biomes" }
        );
        Check.True(
            "command dispatch: scorevalues routes to the ScoreFormula placeholder report case-insensitively",
            CommandRules.ResolveCommand(new[] { "weakcmd", "scorevalues" })
                is { Action: CommandRules.CommandAction.ScoreValues, Subcommand: "scorevalues" }
                && CommandRules.ResolveCommand(new[] { "weakcmd", "ScoreValues" })
                    is { Action: CommandRules.CommandAction.ScoreValues, Subcommand: "scorevalues" }
        );
        Check.Equal(
            "command output: scorevalues prints the ScoreFormula placeholder values",
            "WeakEnemiesIgnoreYou armor: Player armor=15.5 weapon=7 health=100 stamina=50 eitr=25.",
            string.Join("\n", CommandRules.FormatScoreValues("Player", 15.5f, 7f, 100f, 50f, 25f))
        );
        Check.Equal(
            "command output: scorevalues prints none for a missing player name",
            "WeakEnemiesIgnoreYou armor: none armor=0 weapon=0 health=0 stamina=0 eitr=0.",
            string.Join("\n", CommandRules.FormatScoreValues("  ", 0f, 0f, 0f, 0f, 0f))
        );
        Check.True(
            "command dispatch: scores routes to the ScoreFormula score report case-insensitively",
            CommandRules.ResolveCommand(new[] { "weakcmd", "scores" })
                is { Action: CommandRules.CommandAction.Scores, Subcommand: "scores" }
                && CommandRules.ResolveCommand(new[] { "weakcmd", "Scores" })
                    is { Action: CommandRules.CommandAction.Scores, Subcommand: "scores" }
        );
        Check.Equal(
            "command output: scores prints the player score then nearby enemy levels and scores",
            "WeakEnemiesIgnoreYou armor: Player score=205.\n"
                + "WeakEnemiesIgnoreYou armor: Player enemy=Greydwarf level=1 score=35.5 distance=4.5.\n"
                + "WeakEnemiesIgnoreYou armor: Player enemy=Troll level=3 score=120 distance=12.",
            string.Join(
                "\n",
                CommandRules.FormatScores(
                    "Player",
                    205f,
                    new[]
                    {
                        new CommandRules.EnemyScoreEntry("Greydwarf", 1, 35.5f, 4.5f),
                        new CommandRules.EnemyScoreEntry("Troll", 3, 120f, 12f),
                    }
                )
            )
        );
        Check.Equal(
            "command output: scores prints only the player score without nearby enemies",
            "WeakEnemiesIgnoreYou armor: none score=0.",
            string.Join("\n", CommandRules.FormatScores("  ", 0f, null))
        );
        Check.Equal(
            "command output: scores requires ScoreFormula",
            "WeakEnemiesIgnoreYou armor: ScoreMethod=ArmorBiome is not ScoreFormula; ScoreMethod=ScoreFormula must be selected to show formula scores.",
            CommandRules.FormatScoreFormulaRequired("ArmorBiome")
        );
        Check.True(
            "command dispatch: extra args after a known subcommand are ignored",
            CommandRules.ResolveCommand(new[] { "weakcmd", "HeLp", "extra" }).Action
                == CommandRules.CommandAction.Help
                && CommandRules.ResolveCommand(new[] { "weakcmd", "ArmorInfo", "extra" }).Action
                    == CommandRules.CommandAction.ArmorInfo
                && CommandRules
                    .ResolveCommand(new[] { "weakcmd", "ArmorIngredients", "extra" })
                    .Action == CommandRules.CommandAction.ArmorIngredients
                && CommandRules.ResolveCommand(new[] { "weakcmd", "Biomes", "extra" }).Action
                    == CommandRules.CommandAction.Biomes
                && CommandRules.ResolveCommand(new[] { "weakcmd", "ScoreValues", "extra" }).Action
                    == CommandRules.CommandAction.ScoreValues
                && CommandRules.ResolveCommand(new[] { "weakcmd", "Scores", "extra" }).Action
                    == CommandRules.CommandAction.Scores
        );
        Check.True(
            "command dispatch: unknown subcommand is normalized and reported",
            CommandRules.ResolveCommand(new[] { "weakcmd", "WeIrD" })
                is { Action: CommandRules.CommandAction.Unknown, Subcommand: "weird" }
        );
        Check.Equal(
            "command output: unknown subcommand displays the error then the help",
            "WeakEnemiesIgnoreYou armor: Unknown subcommand 'bad'. Use WeakEnemiesIgnoreYou help.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou subcommands=[help, armorinfo, armoringredients, biomes, scorevalues, scores].\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou help - Shows this help.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou armorinfo - Shows the final armor biome, rank, ScoreMethod, ArmorBiomeMargin and each equipped armor piece biome and rank.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou armoringredients - Shows the same summary plus each equipped armor piece recipe ingredients and retained biome.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou biomes - Shows the biomes where enemies are not aggressive and the biomes where enemies are aggressive; requires ScoreMethod ArmorBiome.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou scorevalues - Shows the ScoreFormula placeholder values of the local player: armor, weapon, health, stamina and eitr.\n"
                + "WeakEnemiesIgnoreYou armor: WeakEnemiesIgnoreYou scores - Shows the ScoreFormula score of the local player and the EnemyScoreFormula score of each nearby enemy; requires ScoreMethod ScoreFormula.",
            string.Join(
                "\n",
                CommandRules.FormatUnknownSubcommandOutput("WeakEnemiesIgnoreYou", "bad")
            )
        );
        Check.Equal(
            "command output: help uses the configured command display name",
            "WeakEnemiesIgnoreYou armor: MyCmd subcommands=[help, armorinfo, armoringredients, biomes, scorevalues, scores].\n"
                + "WeakEnemiesIgnoreYou armor: MyCmd help - Shows this help.\n"
                + "WeakEnemiesIgnoreYou armor: MyCmd armorinfo - Shows the final armor biome, rank, ScoreMethod, ArmorBiomeMargin and each equipped armor piece biome and rank.\n"
                + "WeakEnemiesIgnoreYou armor: MyCmd armoringredients - Shows the same summary plus each equipped armor piece recipe ingredients and retained biome.\n"
                + "WeakEnemiesIgnoreYou armor: MyCmd biomes - Shows the biomes where enemies are not aggressive and the biomes where enemies are aggressive; requires ScoreMethod ArmorBiome.\n"
                + "WeakEnemiesIgnoreYou armor: MyCmd scorevalues - Shows the ScoreFormula placeholder values of the local player: armor, weapon, health, stamina and eitr.\n"
                + "WeakEnemiesIgnoreYou armor: MyCmd scores - Shows the ScoreFormula score of the local player and the EnemyScoreFormula score of each nearby enemy; requires ScoreMethod ScoreFormula.",
            string.Join("\n", CommandRules.FormatHelp(" MyCmd "))
        );
        Check.True(
            "command registration: empty name disables an existing command",
            CommandRules.ResolveRegistration("", "weakenemiesignoreyou")
                is { Action: CommandRules.CommandRegistrationAction.Disabled, NormalizedName: null }
                && CommandRules.ResolveRegistration("   ", null)
                    is {
                        Action: CommandRules.CommandRegistrationAction.Disabled,
                        NormalizedName: null
                    }
        );
        Check.True(
            "command registration: invalid name is rejected",
            CommandRules.ResolveRegistration("bad name", "weakenemiesignoreyou")
                is { Action: CommandRules.CommandRegistrationAction.Invalid }
        );
        Check.True(
            "command registration: unchanged normalized name is a no-op",
            CommandRules.ResolveRegistration(" WeakEnemiesIgnoreYou ", "weakenemiesignoreyou")
                is {
                    Action: CommandRules.CommandRegistrationAction.Unchanged,
                    NormalizedName: "weakenemiesignoreyou"
                }
        );
        Check.True(
            "command registration: valid new name registers normalized name",
            CommandRules.ResolveRegistration(" MyCmd ", null)
                is {
                    Action: CommandRules.CommandRegistrationAction.Register,
                    NormalizedName: "mycmd"
                }
                && CommandRules.ResolveRegistration("NewCmd", "oldcmd")
                    is {
                        Action: CommandRules.CommandRegistrationAction.Register,
                        NormalizedName: "newcmd"
                    }
        );
        Check.Equal(
            "command output: no local player",
            "WeakEnemiesIgnoreYou armor: no local player.",
            CommandRules.FormatNoPlayer()
        );
        string[] order =
        {
            "Meadows",
            "BlackForest",
            "Swamp",
            "Mountain",
            "Plains",
            "Mistlands",
            "AshLands",
            "DeepNorth",
        };
        var pieces = new[]
        {
            new ArmorBiomeDiagnosticRules.ArmorPieceEntry
            {
                Piece = "ArmorIronChest",
                Biome = "Swamp",
                Ingredients = new[]
                {
                    new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
                    {
                        Ingredient = "Chain",
                        Biome = "Swamp",
                    },
                    new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
                    {
                        Ingredient = "Iron",
                        Biome = "Swamp",
                    },
                },
            },
            new ArmorBiomeDiagnosticRules.ArmorPieceEntry
            {
                Piece = "HelmetBronze",
                Biome = "BlackForest",
                Ingredients = new[]
                {
                    new ArmorBiomeDiagnosticRules.ArmorIngredientEntry
                    {
                        Ingredient = "Bronze",
                        Biome = "BlackForest",
                    },
                },
            },
        };
        string info = string.Join(
            "\n",
            CommandRules.FormatArmorInfo("Player(Clone)", "ArmorBiome", 1, "Swamp", pieces, order)
        );
        Check.Equal(
            "command output: armor info lists final biome and each piece biome rank",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=ArmorBiome margin=1 armor biome=Swamp rank=2.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) piece=ArmorIronChest biome=Swamp rank=2.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) piece=HelmetBronze biome=BlackForest rank=1.",
            info
        );
        string ingredients = string.Join(
            "\n",
            CommandRules.FormatArmorIngredients(
                "Player(Clone)",
                "ArmorBiome",
                1,
                "Swamp",
                pieces,
                order
            )
        );
        Check.Equal(
            "command output: armor ingredients lists each piece ingredients and retained biomes",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=ArmorBiome margin=1 armor biome=Swamp rank=2.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) piece=ArmorIronChest biome=Swamp rank=2 ingredients=[Chain=Swamp, Iron=Swamp].\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) piece=HelmetBronze biome=BlackForest rank=1 ingredients=[Bronze=BlackForest].",
            ingredients
        );
        Check.Equal(
            "command output: empty armor uses none and rank -1",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=none margin=0 armor biome=none rank=-1.",
            string.Join(
                "\n",
                CommandRules.FormatArmorInfo("Player(Clone)", null, 0, null, null, order)
            )
        );
        Check.Equal(
            "command output: biomes lists non-aggressive and aggressive biomes for margin 1",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=ArmorBiome margin=1 armor biome=Swamp rank=2.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) non-aggressive biomes=[Meadows, BlackForest].\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) aggressive biomes=[Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth].",
            string.Join(
                "\n",
                CommandRules.FormatBiomeAggression("Player(Clone)", "ArmorBiome", 1, "Swamp", order)
            )
        );
        Check.Equal(
            "command output: biomes with margin 2 keeps BlackForest aggressive",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=ArmorBiome margin=2 armor biome=Swamp rank=2.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) non-aggressive biomes=[Meadows].\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) aggressive biomes=[BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth].",
            string.Join(
                "\n",
                CommandRules.FormatBiomeAggression("Player(Clone)", "ArmorBiome", 2, "Swamp", order)
            )
        );
        Check.Equal(
            "command output: biomes without a known armor biome lists every biome as aggressive",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=ArmorBiome margin=1 armor biome=none rank=-1.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) non-aggressive biomes=[].\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) aggressive biomes=[Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth].",
            string.Join(
                "\n",
                CommandRules.FormatBiomeAggression("Player(Clone)", "ArmorBiome", 1, null, order)
            )
        );
        Check.Equal(
            "command output: biomes with no biome order prints only the header and empty lists",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=ArmorBiome margin=1 armor biome=Swamp rank=-1.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) non-aggressive biomes=[].\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) aggressive biomes=[].",
            string.Join(
                "\n",
                CommandRules.FormatBiomeAggression("Player(Clone)", "ArmorBiome", 1, "Swamp", null)
            )
        );
        Check.Equal(
            "command output: biomes requires ArmorBiome and names the current ScoreMethod",
            "WeakEnemiesIgnoreYou armor: ScoreMethod=ScoreFormula is not ArmorBiome; ScoreMethod=ArmorBiome must be selected to list non-aggressive and aggressive biomes.",
            CommandRules.FormatArmorBiomeRequired("ScoreFormula")
        );
        Check.Equal(
            "command output: missing ScoreMethod uses none in the ArmorBiome requirement",
            "WeakEnemiesIgnoreYou armor: ScoreMethod=none is not ArmorBiome; ScoreMethod=ArmorBiome must be selected to list non-aggressive and aggressive biomes.",
            CommandRules.FormatArmorBiomeRequired(null)
        );
        Check.Equal(
            "command output: missing piece biome and ingredients use none and empty brackets",
            "WeakEnemiesIgnoreYou armor: Player(Clone) method=ArmorBiome margin=1 armor biome=none rank=-1.\n"
                + "WeakEnemiesIgnoreYou armor: Player(Clone) piece=HelmetTest biome=none rank=-1 ingredients=[].",
            string.Join(
                "\n",
                CommandRules.FormatArmorIngredients(
                    "Player(Clone)",
                    "ArmorBiome",
                    1,
                    null,
                    new[]
                    {
                        new ArmorBiomeDiagnosticRules.ArmorPieceEntry
                        {
                            Piece = "HelmetTest",
                            Biome = null,
                            Ingredients = null,
                        },
                    },
                    order
                )
            )
        );
    }

    private static void CommandMigrationChecks()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "WeakEnemiesIgnoreYou-tests-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(directory);
        try
        {
            string oldPath = Path.Combine(directory, "old.cfg");
            File.WriteAllText(
                oldPath,
                "[Commands]\n"
                    + "ArmorInfoCommand = custominfo\n"
                    + "ArmorIngredientsCommand = customingredients\n"
            );
            var oldConfig = new ConfigFile(oldPath, true);
            CommandConfig.RemoveLegacyEntries(oldConfig);
            ConfigEntry<string> oldCommandName = CommandConfig.BindCommandName(oldConfig);
            string oldText = File.ReadAllText(oldPath);
            Check.Equal(
                "config migration: missing CommandName uses the default",
                CommandRules.DefaultCommandName,
                oldCommandName.Value
            );
            Check.True(
                "config migration: old ArmorInfoCommand and ArmorIngredientsCommand are removed",
                !oldText.Contains("ArmorInfoCommand", StringComparison.Ordinal)
                    && !oldText.Contains("ArmorIngredientsCommand", StringComparison.Ordinal)
                    && !oldText.Contains("custominfo", StringComparison.Ordinal)
                    && !oldText.Contains("customingredients", StringComparison.Ordinal)
            );
            Check.True(
                "config migration: CommandName is saved in the Commands section",
                oldText.Contains("[Commands]", StringComparison.Ordinal)
                    && oldText.Contains(
                        "CommandName = WeakEnemiesIgnoreYou",
                        StringComparison.Ordinal
                    )
            );
            var oldReload = new ConfigFile(oldPath, false);
            ConfigEntry<string> oldReloadName = oldReload.Bind(
                CommandConfig.Section,
                CommandConfig.CommandNameKey,
                "Fallback"
            );
            Check.Equal(
                "config migration: migrated default CommandName persists on reload",
                CommandRules.DefaultCommandName,
                oldReloadName.Value
            );

            string keepPath = Path.Combine(directory, "keep.cfg");
            File.WriteAllText(
                keepPath,
                "[Commands]\n"
                    + "ArmorInfoCommand = custominfo\n"
                    + "ArmorIngredientsCommand = customingredients\n"
                    + "CommandName = CustomMain\n"
            );
            var keepConfig = new ConfigFile(keepPath, true);
            CommandConfig.RemoveLegacyEntries(keepConfig);
            ConfigEntry<string> keptCommandName = CommandConfig.BindCommandName(keepConfig);
            string keepText = File.ReadAllText(keepPath);
            Check.Equal(
                "config migration: existing CommandName is retained",
                "CustomMain",
                keptCommandName.Value
            );
            Check.True(
                "config migration: old entries are removed without changing CommandName",
                !keepText.Contains("ArmorInfoCommand", StringComparison.Ordinal)
                    && !keepText.Contains("ArmorIngredientsCommand", StringComparison.Ordinal)
                    && keepText.Contains("CommandName = CustomMain", StringComparison.Ordinal)
            );
            var keepReload = new ConfigFile(keepPath, false);
            ConfigEntry<string> keepReloadName = keepReload.Bind(
                CommandConfig.Section,
                CommandConfig.CommandNameKey,
                "Fallback"
            );
            Check.Equal(
                "config migration: retained CommandName persists on reload",
                "CustomMain",
                keepReloadName.Value
            );

            string emptyPath = Path.Combine(directory, "empty.cfg");
            File.WriteAllText(
                emptyPath,
                "[Commands]\n"
                    + "ArmorInfoCommand = custominfo\n"
                    + "ArmorIngredientsCommand = customingredients\n"
                    + "CommandName = \n"
            );
            var emptyConfig = new ConfigFile(emptyPath, true);
            CommandConfig.RemoveLegacyEntries(emptyConfig);
            ConfigEntry<string> emptyCommandName = CommandConfig.BindCommandName(emptyConfig);
            string emptyText = File.ReadAllText(emptyPath);
            Check.True(
                "config migration: existing empty CommandName stays empty and disables the command",
                emptyCommandName.Value == ""
                    && CommandRules.TryNormalizeCommandName(
                        emptyCommandName.Value,
                        out string disabledName
                    )
                    && disabledName == null
                    && !emptyText.Contains("ArmorInfoCommand", StringComparison.Ordinal)
                    && !emptyText.Contains("ArmorIngredientsCommand", StringComparison.Ordinal)
            );
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    private static void LegacyMigrationChecks()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "WeakEnemiesIgnoreYou-legacy-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(directory);
        try
        {
            string absentPath = Path.Combine(directory, "absent.cfg");
            string absentText = "[Commands]\nCommandName = CustomMain\n";
            File.WriteAllText(absentPath, absentText);
            var absentConfig = new ConfigFile(absentPath, true);
            Check.True(
                "config migration: absent legacy entry is not taken",
                !LegacyConfigMigration.TryTake(
                    absentConfig,
                    "Scoring",
                    "ArmorBiomeMessage",
                    true,
                    out bool absentValue
                ) && absentValue
            );
            Check.True(
                "config migration: absent legacy entry is not removed",
                !LegacyConfigMigration.RemoveIfExists(
                    absentConfig,
                    "Scoring",
                    "ArmorBiomePauseMessageLineLength"
                )
            );
            CommandConfig.RemoveLegacyEntries(absentConfig);
            Check.Equal(
                "config migration: absent legacy entries leave the config file untouched",
                absentText,
                File.ReadAllText(absentPath)
            );

            string presentPath = Path.Combine(directory, "present.cfg");
            File.WriteAllText(
                presentPath,
                "[Scoring]\n"
                    + "ArmorBiomeMessage = false\n"
                    + "ArmorBiomePauseMessageLineLength = 120\n"
            );
            var presentConfig = new ConfigFile(presentPath, true);
            bool taken = LegacyConfigMigration.TryTake(
                presentConfig,
                "Scoring",
                "ArmorBiomeMessage",
                true,
                out bool presentValue
            );
            bool removed = LegacyConfigMigration.RemoveIfExists(
                presentConfig,
                "Scoring",
                "ArmorBiomePauseMessageLineLength"
            );
            string presentText = File.ReadAllText(presentPath);
            Check.True(
                "config migration: present legacy entries are read, removed and saved",
                taken
                    && !presentValue
                    && removed
                    && !presentText.Contains("ArmorBiomeMessage", StringComparison.Ordinal)
                    && !presentText.Contains(
                        "ArmorBiomePauseMessageLineLength",
                        StringComparison.Ordinal
                    )
            );
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    private static void ArmorBiomeRuleChecks()
    {
        string[] order =
        {
            "Meadows",
            "BlackForest",
            "Swamp",
            "Mountain",
            "Plains",
            "Mistlands",
            "AshLands",
            "DeepNorth",
        };

        Check.True(
            "armor biome: the static ingredient table was removed",
            typeof(ArmorBiomeRules).GetMethod("GetIngredientBiome") == null
        );

        IngredientBiomeIndex index = new IngredientBiomeIndex();
        index.AddDirectSource("IronScrap", "Swamp");
        index.AddDirectSource("IronOre", "Swamp");
        index.AddConversionSource("Iron", "IronScrap");
        index.AddConversionSource("Iron", "IronOre");
        index.AddDirectSources("CopperOre", new[] { "BlackForest" });
        index.AddDirectSources("TinOre", new[] { "BlackForest", "Ocean" });
        index.AddConversionSource("Copper", "CopperOre");
        index.AddConversionSource("Tin", "TinOre");
        index.AddRecipeIngredient("Bronze", "Copper");
        index.AddRecipeIngredient("Bronze", "Tin");
        index.AddDirectSource("SilverOre", "Mountain");
        index.AddDirectSource("SilverOre", "DeepNorth");
        index.AddConversionSource("Silver", "SilverOre");
        index.AddDirectSource("Flax", "Plains");
        index.AddConversionSource("LinenThread", "Flax");
        index.AddDirectSource("WolfPelt", "Mountain");
        index.AddDirectSource("Carapace", "Mistlands");
        index.AddDirectSource("ScaleHide", "Mistlands");
        index.AddDirectSource("FlametalOreNew", "AshLands");
        index.AddConversionSource("FlametalNew", "FlametalOreNew");
        index.AddDirectSource("AskHide", "AshLands");
        index.AddDirectSource("MoldArmorGoldChest", "DeepNorth");
        index.AddDirectSource("BoneFragments", "Swamp");
        index.AddDirectSource("BoneFragments", "DeepNorth");
        index.AddConversionSource("Gold", "GoldOre");
        index.AddDirectSource("Fish12", "Mistlands");
        index.AddDirectSource("Fish12", "Ocean");
        index.AddRecipeIngredient("CycleA", "CycleB");
        index.AddRecipeIngredient("CycleB", "CycleA");
        index.AddDirectSource("CycleB", "Plains");

        Check.Equal(
            "armor biome: conversion sources resolve Iron to Swamp",
            "Swamp",
            index.ResolvePrimaryBiome("Iron", order)
        );
        Check.Equal(
            "armor biome: recipe recursion resolves Bronze to BlackForest",
            "BlackForest",
            index.ResolvePrimaryBiome("Bronze", order)
        );
        Check.True(
            "armor biome: resolving an ingredient unions all source biomes",
            index.ResolveBiomes("Bronze").Contains("BlackForest")
                && index.ResolveBiomes("Bronze").Contains("Ocean")
        );
        Check.Equal(
            "armor biome: the lowest ranked source biome wins for Silver",
            "Mountain",
            index.ResolvePrimaryBiome("Silver", order)
        );
        Check.Equal(
            "armor biome: Iron, LinenThread and WolfPelt resolve dynamically",
            "Swamp, Plains, Mountain",
            index.ResolvePrimaryBiome("Iron", order)
                + ", "
                + index.ResolvePrimaryBiome("LinenThread", order)
                + ", "
                + index.ResolvePrimaryBiome("WolfPelt", order)
        );
        Check.Equal(
            "armor biome: Mistlands, AshLands and DeepNorth ingredients resolve dynamically",
            "Mistlands, Mistlands, AshLands, AshLands, DeepNorth",
            index.ResolvePrimaryBiome("Carapace", order)
                + ", "
                + index.ResolvePrimaryBiome("ScaleHide", order)
                + ", "
                + index.ResolvePrimaryBiome("FlametalNew", order)
                + ", "
                + index.ResolvePrimaryBiome("AskHide", order)
                + ", "
                + index.ResolvePrimaryBiome("MoldArmorGoldChest", order)
        );
        Check.Equal(
            "armor biome: fish use the dynamic spawn biome and ignore Ocean when absent from the order",
            "Mistlands",
            index.ResolvePrimaryBiome("Fish12", order)
        );
        Check.Equal(
            "armor biome: location fallback resolves Gold through GoldOre",
            "DeepNorth",
            index.ResolvePrimaryBiome("Gold", order)
        );
        Check.Equal(
            "armor biome: location fallback keeps BoneFragments in Meadows",
            "Meadows",
            index.ResolvePrimaryBiome("BoneFragments", order)
        );
        Check.Equal(
            "armor biome: location fallback covers CrownJewel and TrophyCultist",
            "DeepNorth, Mountain, Mountain",
            index.ResolvePrimaryBiome("CrownJewel", order)
                + ", "
                + index.ResolvePrimaryBiome("TrophyCultist", order)
                + ", "
                + index.ResolvePrimaryBiome("WolfHairBundle", order)
        );
        Check.Equal(
            "armor biome: recipe cycles terminate and still resolve",
            "Plains",
            index.ResolvePrimaryBiome("CycleA", order)
        );
        Check.Equal(
            "armor biome: clone suffixes are normalized",
            "Swamp",
            index.ResolvePrimaryBiome("Iron(Clone)", order)
        );
        index.AddDirectSource("DynamicIngredient", "Plains");
        Check.Equal(
            "armor biome: resolving after a new source sees the new biome",
            "Plains",
            index.ResolvePrimaryBiome("DynamicIngredient", order)
        );
        Check.True(
            "armor biome: unknown or empty ingredients have no biome",
            index.ResolveBiomes("UnknownResource").Count == 0
                && index.ResolveBiomes("").Count == 0
                && index.ResolveBiomes(null).Count == 0
                && index.ResolvePrimaryBiome("UnknownResource", order) == null
                && index.ResolvePrimaryBiome("", order) == null
                && index.ResolvePrimaryBiome(null, order) == null
        );
        HashSet<string> resolvedCopy = index.ResolveBiomes("Bronze");
        resolvedCopy.Add("FakeBiome");
        Check.True(
            "armor biome: ResolveBiomes returns a copy that cannot change the cached biomes",
            !index.ResolveBiomes("Bronze").Contains("FakeBiome")
        );

        // Fake game data through the same pure recipe, index and equipment path
        // the Valheim adapter calls: one Swamp armor piece and two BlackForest
        // pieces select Swamp, and an equipped weapon is ignored.
        HashSet<string> fakeRecipeIngredients = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase
        );
        ArmorBiomeRules.AddRecipeIngredients(
            fakeRecipeIngredients,
            new[]
            {
                new ArmorBiomeRecipeRequirement(" IronScrap(Clone) ", false),
                new ArmorBiomeRecipeRequirement("IronScrap", false),
                new ArmorBiomeRecipeRequirement("UpgraderIngredient", true),
                new ArmorBiomeRecipeRequirement("", false),
                new ArmorBiomeRecipeRequirement(null, false),
            }
        );
        Check.True(
            "armor biome fake data: recipe ingredients skip upgrader, empty and null entries and normalize names",
            fakeRecipeIngredients.Count == 1 && fakeRecipeIngredients.Contains("IronScrap")
        );

        IngredientBiomeIndex fakeIndex = new IngredientBiomeIndex();
        fakeIndex.AddDirectSource("IronScrap", "Swamp");
        fakeIndex.AddDirectSource("DeerHide", "BlackForest");
        fakeIndex.AddDirectSource("CopperOre", "BlackForest");
        fakeIndex.AddDirectSource("TinOre", "BlackForest");
        fakeIndex.AddConversionSource("Copper", "CopperOre");
        fakeIndex.AddConversionSource("Tin", "TinOre");
        ArmorBiomeRules.AddRecipeToIndex(
            fakeIndex,
            "Bronze",
            new[]
            {
                new ArmorBiomeRecipeRequirement("Copper", false),
                new ArmorBiomeRecipeRequirement("Tin", false),
                new ArmorBiomeRecipeRequirement("UpgraderIngredient", true),
            }
        );
        Check.Equal(
            "armor biome fake data: recipe index skips upgrader entries and follows conversions",
            "BlackForest",
            fakeIndex.ResolvePrimaryBiome("Bronze", order)
        );
        Check.True(
            "armor biome fake data: upgrader-only requirement resolves to no biome",
            fakeIndex.ResolvePrimaryBiome("UpgraderIngredient", order) == null
        );

        ArmorBiomeEquippedItem[] fakeEquipped =
        {
            new ArmorBiomeEquippedItem
            {
                PieceName = "IronHelmet",
                Category = GearRules.ItemCategory.Armor,
                Ingredients = new List<string>(fakeRecipeIngredients).ToArray(),
            },
            new ArmorBiomeEquippedItem
            {
                PieceName = "DeerHideChest",
                Category = GearRules.ItemCategory.Armor,
                Ingredients = new[] { "DeerHide" },
            },
            new ArmorBiomeEquippedItem
            {
                PieceName = "DeerHideLegs",
                Category = GearRules.ItemCategory.Armor,
                Ingredients = new[] { "DeerHide" },
            },
            new ArmorBiomeEquippedItem
            {
                PieceName = "IronSword",
                Category = GearRules.ItemCategory.Weapon,
                Ingredients = new[] { "IronScrap" },
            },
        };
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] fakePieces = ArmorBiomeRules.BuildArmorPieces(
            fakeEquipped,
            fakeIndex,
            order,
            out string fakeBiome
        );
        Check.Equal(
            "armor biome fake data: Swamp armor piece beats two BlackForest pieces",
            "Swamp",
            fakeBiome
        );
        Check.True(
            "armor biome fake data: only armor pieces are kept, sorted by name, with resolved ingredients",
            fakePieces.Length == 3
                && fakePieces[0].Piece == "DeerHideChest"
                && fakePieces[0].Biome == "BlackForest"
                && fakePieces[1].Piece == "DeerHideLegs"
                && fakePieces[1].Biome == "BlackForest"
                && fakePieces[2].Piece == "IronHelmet"
                && fakePieces[2].Biome == "Swamp"
                && fakePieces[2].Ingredients.Length == 1
                && fakePieces[2].Ingredients[0].Ingredient == "IronScrap"
                && fakePieces[2].Ingredients[0].Biome == "Swamp"
        );
        ArmorBiomeRules.BuildArmorPieces(
            Array.Empty<ArmorBiomeEquippedItem>(),
            fakeIndex,
            order,
            out string noArmorBiome
        );
        Check.True("armor biome fake data: no equipped armor gives no biome", noArmorBiome == null);

        string signature = ArmorBiomeMessageRules.GetArmorMessageSignature(
            fakeBiome,
            fakePieces,
            "2|Localized|Non-aggressive biomes: {biomes}|Aggressive biomes: {biomes}|Meadows,BlackForest,Swamp"
        );
        Check.True(
            "armor biome message: live setting changes produce a new armor-change signature",
            signature
                == ArmorBiomeMessageRules.GetArmorMessageSignature(
                    fakeBiome,
                    fakePieces,
                    "2|Localized|Non-aggressive biomes: {biomes}|Aggressive biomes: {biomes}|Meadows,BlackForest,Swamp"
                )
                && signature
                    != ArmorBiomeMessageRules.GetArmorMessageSignature(
                        fakeBiome,
                        fakePieces,
                        "2|Localized|Allies: {biomes}|Aggressive biomes: {biomes}|Meadows,BlackForest,Swamp"
                    )
                && signature
                    != ArmorBiomeMessageRules.GetArmorMessageSignature(
                        fakeBiome,
                        fakePieces,
                        "1|Localized|Non-aggressive biomes: {biomes}|Aggressive biomes: {biomes}|Meadows,BlackForest,Swamp"
                    )
        );
        Check.Equal(
            "armor biome: lowest biome ignores biomes missing from the order",
            "BlackForest",
            ArmorBiomeRules.GetLowestBiome(
                new[] { "Ocean", "DeepNorth", "Unknown", "BlackForest" },
                order
            )
        );
        Check.True(
            "armor biome: lowest biome returns null for empty input or order",
            ArmorBiomeRules.GetLowestBiome(Array.Empty<string>(), order) == null
                && ArmorBiomeRules.GetLowestBiome(null, order) == null
                && ArmorBiomeRules.GetLowestBiome(new[] { "Swamp" }, null) == null
                && ArmorBiomeRules.GetLowestBiome(new[] { "Swamp" }, Array.Empty<string>()) == null
        );

        Check.True(
            "scoring methods: selector matches names ignoring case and outer spaces",
            ScoringMethodRules.NameMatches("armorbiome", ScoringMethodRules.ArmorBiomeMethod)
                && ScoringMethodRules.NameMatches(
                    " ArmorBiome ",
                    ScoringMethodRules.ArmorBiomeMethod
                )
                && ScoringMethodRules.NameMatches(
                    "scoreformula",
                    ScoringMethodRules.ScoreFormulaMethod
                )
                && !ScoringMethodRules.NameMatches(
                    "ScoreFormula",
                    ScoringMethodRules.ArmorBiomeMethod
                )
                && !ScoringMethodRules.NameMatches(null, ScoringMethodRules.ArmorBiomeMethod)
                && ScoringMethodRules.DefaultMethod == ScoringMethodRules.ArmorBiomeMethod
                && ScoringMethodRules.MethodNames.Length == 2
        );

        string highest = ArmorBiomeRules.GetHighestBiome(
            new[] { "BlackForest", "Swamp", "BlackForest" },
            order
        );
        Check.Equal("armor biome: Swamp beats BlackForest in the user example", "Swamp", highest);
        int playerRank = BiomeRules.GetRank(order, highest);
        int blackForestRank = BiomeRules.GetRank(order, "BlackForest");
        int meadowsRank = BiomeRules.GetRank(order, "Meadows");
        int swampRank = BiomeRules.GetRank(order, "Swamp");
        Check.True(
            "armor biome: margin 1 ignores Meadows and BlackForest",
            ArmorBiomeRules.IsStronger(playerRank, blackForestRank, 1)
                && ArmorBiomeRules.IsStronger(playerRank, meadowsRank, 1)
        );
        Check.True(
            "armor biome: margin 1 keeps Swamp enemies aggressive",
            !ArmorBiomeRules.IsStronger(playerRank, swampRank, 1)
        );
        Check.True(
            "armor biome: margin 2 ignores Meadows",
            ArmorBiomeRules.IsStronger(playerRank, meadowsRank, 2)
        );
        Check.True(
            "armor biome: margin 2 keeps BlackForest enemies aggressive",
            !ArmorBiomeRules.IsStronger(playerRank, blackForestRank, 2)
        );
        Check.True(
            "armor biome: margin 0 includes the same biome",
            ArmorBiomeRules.IsStronger(playerRank, swampRank, 0)
        );
        Check.True(
            "armor biome: negative margin counts as 0",
            ArmorBiomeRules.IsStronger(playerRank, swampRank, -5)
        );
        Check.True(
            "armor biome: unknown player or enemy rank never counts as stronger",
            !ArmorBiomeRules.IsStronger(-1, 0, 1)
                && !ArmorBiomeRules.IsStronger(2, -1, 1)
                && !ArmorBiomeRules.IsStronger(-1, -1, 0)
        );
        Check.True(
            "armor biome: no biome or no order returns null",
            ArmorBiomeRules.GetHighestBiome(Array.Empty<string>(), order) == null
                && ArmorBiomeRules.GetHighestBiome(null, order) == null
                && ArmorBiomeRules.GetHighestBiome(new[] { "Swamp" }, null) == null
                && ArmorBiomeRules.GetHighestBiome(new[] { "Swamp" }, Array.Empty<string>()) == null
        );
        Check.Equal(
            "armor biome: biomes missing from the order are ignored",
            "Swamp",
            ArmorBiomeRules.GetHighestBiome(new[] { "Ocean", "Swamp", "Unknown" }, order)
        );
        Check.Equal(
            "armor biome: custom order decides the highest biome",
            "BlackForest",
            ArmorBiomeRules.GetHighestBiome(
                new[] { "Swamp", "BlackForest" },
                new[] { "Swamp", "BlackForest" }
            )
        );
    }

    private static void ArmorBiomeMessageRuleChecks()
    {
        string[] order =
        {
            "Meadows",
            "BlackForest",
            "Swamp",
            "Mountain",
            "Plains",
            "Mistlands",
            "AshLands",
            "DeepNorth",
        };
        ArmorBiomeRules.PartitionBiomes(
            order,
            2,
            1,
            out string[] nonAggressiveMargin1,
            out string[] aggressiveMargin1
        );
        Check.True(
            "armor biome message: margin 1 with Swamp armor groups Meadows and BlackForest as non-aggressive",
            string.Join(", ", nonAggressiveMargin1) == "Meadows, BlackForest"
                && string.Join(", ", aggressiveMargin1)
                    == "Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth"
        );
        ArmorBiomeRules.PartitionBiomes(
            order,
            2,
            2,
            out string[] nonAggressiveMargin2,
            out string[] aggressiveMargin2
        );
        Check.True(
            "armor biome message: margin 2 with Swamp armor groups only Meadows as non-aggressive",
            string.Join(", ", nonAggressiveMargin2) == "Meadows"
                && string.Join(", ", aggressiveMargin2)
                    == "BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth"
        );
        ArmorBiomeRules.PartitionBiomes(
            order,
            -1,
            1,
            out string[] unknownNonAggressive,
            out string[] unknownAggressive
        );
        Check.True(
            "armor biome message: unknown armor rank puts every biome in the aggressive group",
            unknownNonAggressive.Length == 0 && unknownAggressive.Length == order.Length
        );
        ArmorBiomeRules.PartitionBiomes(
            null,
            2,
            1,
            out string[] emptyNonAggressive,
            out string[] emptyAggressive
        );
        Check.True(
            "armor biome message: null order produces empty groups",
            emptyNonAggressive.Length == 0 && emptyAggressive.Length == 0
        );
        Check.Equal(
            "armor biome message: two-line message lists both groups for margin 1",
            "Non-aggressive biomes: Meadows, BlackForest\n"
                + "Aggressive biomes: Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth",
            ArmorBiomeMessageRules.FormatBiomeMessage(2, 1, order)
        );
        Check.Equal(
            "armor biome message: two-line message lists both groups for margin 2",
            "Non-aggressive biomes: Meadows\n"
                + "Aggressive biomes: BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth",
            ArmorBiomeMessageRules.FormatBiomeMessage(2, 2, order)
        );
        Check.Equal(
            "armor biome message: unknown armor biome uses none for the non-aggressive group",
            "Non-aggressive biomes: none\n"
                + "Aggressive biomes: Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth",
            ArmorBiomeMessageRules.FormatBiomeMessage(-1, 1, order)
        );
        Check.Equal(
            "armor biome message: all biomes non-aggressive uses none for the aggressive group",
            "Non-aggressive biomes: Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth\n"
                + "Aggressive biomes: none",
            ArmorBiomeMessageRules.FormatBiomeMessage(7, 0, order)
        );
        Check.Equal(
            "armor biome message: null order uses none for both groups",
            "Non-aggressive biomes: none\nAggressive biomes: none",
            ArmorBiomeMessageRules.FormatBiomeMessage(2, 1, null)
        );
        string Localize(string biome) =>
            biome switch
            {
                "Meadows" => "Prairies",
                "BlackForest" => "Forêt noire",
                "Swamp" => "Marais",
                "Mountain" => "Montagne",
                "Plains" => "Plaines",
                "Mistlands" => "Terres brumeuses",
                "AshLands" => "Terres de cendres",
                "DeepNorth" => "Grand nord",
                _ => null,
            };
        Check.Equal(
            "armor biome message: localized names are shown after ranking canonical biome names",
            "Non-aggressive biomes: Prairies, Forêt noire\n"
                + "Aggressive biomes: Marais, Montagne, Plaines, Terres brumeuses, Terres de cendres, Grand nord",
            ArmorBiomeMessageRules.FormatBiomeMessage(2, 1, order, Localize)
        );
        Check.Equal(
            "armor biome message: localized names keep margin 2 grouping",
            "Non-aggressive biomes: Prairies\n"
                + "Aggressive biomes: Forêt noire, Marais, Montagne, Plaines, Terres brumeuses, Terres de cendres, Grand nord",
            ArmorBiomeMessageRules.FormatBiomeMessage(2, 2, order, Localize)
        );
        Check.Equal(
            "armor biome message: custom templates replace the {biomes} placeholder in both lines",
            "Alliés : Meadows, BlackForest\n"
                + "Ennemis : Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth",
            ArmorBiomeMessageRules.FormatBiomeMessage(
                2,
                1,
                order,
                null,
                "Alliés : {biomes}",
                "Ennemis : {biomes}"
            )
        );
        Check.Equal(
            "armor biome message: every {biomes} placeholder in a template is replaced",
            "Meadows, BlackForest | Meadows, BlackForest\n"
                + "Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth",
            ArmorBiomeMessageRules.FormatBiomeMessage(
                2,
                1,
                order,
                null,
                "{biomes} | {biomes}",
                "{biomes}"
            )
        );
        Check.Equal(
            "armor biome message: a custom template without {biomes} is shown as configured",
            "Alliés\nEnnemis : Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth",
            ArmorBiomeMessageRules.FormatBiomeMessage(
                2,
                1,
                order,
                null,
                "Alliés",
                "Ennemis : {biomes}"
            )
        );
        Check.Equal(
            "armor biome message: null, empty or blank custom templates use the defaults",
            "Non-aggressive biomes: Meadows, BlackForest\n"
                + "Aggressive biomes: Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth",
            ArmorBiomeMessageRules.FormatBiomeMessage(2, 1, order, null, "", "   ")
        );
        Check.Equal(
            "armor biome message: missing or blank translations fall back to canonical biome names",
            "Non-aggressive biomes: none\nAggressive biomes: JUNGLE, BlackForest, Swamp",
            ArmorBiomeMessageRules.FormatBiomeMessage(
                -1,
                1,
                new[] { "Jungle", "BlackForest", "Swamp" },
                biome => biome == "Jungle" ? "JUNGLE" : (biome == "Swamp" ? " " : null)
            )
        );
    }

    private static void ArmorBiomeNameRuleChecks()
    {
        Check.Equal(
            "armor biome name mode: default is Localized",
            ArmorBiomeNameRules.LocalizedMode,
            ArmorBiomeNameRules.DefaultMode
        );
        Check.Equal(
            "armor biome name mode: choices are BiomeOrder, English, Localized",
            "BiomeOrder, English, Localized",
            string.Join(", ", ArmorBiomeNameRules.ModeNames)
        );
        Check.Equal(
            "armor biome name mode: legacy true maps to Localized",
            ArmorBiomeNameRules.LocalizedMode,
            ArmorBiomeNameRules.NormalizeMode("true")
        );
        Check.Equal(
            "armor biome name mode: legacy false maps to BiomeOrder",
            ArmorBiomeNameRules.BiomeOrderMode,
            ArmorBiomeNameRules.NormalizeMode("false")
        );
        Check.Equal(
            "armor biome name mode: mode matching ignores case and outer spaces",
            ArmorBiomeNameRules.BiomeOrderMode,
            ArmorBiomeNameRules.NormalizeMode(" biomeorder ")
        );
        Check.Equal(
            "armor biome name mode: English is accepted in any case",
            ArmorBiomeNameRules.EnglishMode,
            ArmorBiomeNameRules.NormalizeMode("english")
        );
        Check.Equal(
            "armor biome name mode: missing or unknown values use Localized",
            ArmorBiomeNameRules.LocalizedMode,
            ArmorBiomeNameRules.NormalizeMode(null)
        );
        Check.Equal(
            "armor biome name mode: unknown values use Localized",
            ArmorBiomeNameRules.LocalizedMode,
            ArmorBiomeNameRules.NormalizeMode("Other")
        );
        Check.True(
            "armor biome name mode: legacy booleans are detected ignoring case and spaces",
            ArmorBiomeNameRules.IsLegacyBoolean("True")
                && ArmorBiomeNameRules.IsLegacyBoolean(" false ")
                && !ArmorBiomeNameRules.IsLegacyBoolean("Localized")
                && !ArmorBiomeNameRules.IsLegacyBoolean(null)
        );
    }

    private static void CrownRuleChecks()
    {
        Check.True(
            "crown: HelmetCrownofValheim prefab is detected",
            CrownRules.IsCrownPrefabName("HelmetCrownofValheim")
        );
        Check.True(
            "crown: clone suffix, case and outer spaces are ignored",
            CrownRules.IsCrownPrefabName(" HelmetCrownofValheim(Clone) ")
                && CrownRules.IsCrownPrefabName("helmetcrownofvalheim")
        );
        Check.True(
            "crown: other prefabs and empty names are not crowns",
            !CrownRules.IsCrownPrefabName("HelmetIron")
                && !CrownRules.IsCrownPrefabName("CrownJewel")
                && !CrownRules.IsCrownPrefabName("")
                && !CrownRules.IsCrownPrefabName(null)
        );
    }

    private static void BiomeRuleChecks()
    {
        string[] vanillaBiomes =
        {
            "Meadows",
            "BlackForest",
            "Swamp",
            "Mountain",
            "Plains",
            "Mistlands",
            "AshLands",
            "DeepNorth",
            "Ocean",
        };

        Check.True(
            "biome: single-bit flags are valid biomes",
            BiomeRules.IsSingleBiome(1)
                && BiomeRules.IsSingleBiome(0x200)
                && BiomeRules.IsSingleBiome(0x400)
                && BiomeRules.IsSingleBiome(0x80000000)
        );
        Check.True(
            "biome: None and composite flags are not biomes",
            !BiomeRules.IsSingleBiome(0)
                && !BiomeRules.IsSingleBiome(3)
                && !BiomeRules.IsSingleBiome(0x27F)
                && !BiomeRules.IsSingleBiome(0x37F)
        );

        Check.True(
            "biome: default order parses against generated vanilla names",
            BiomeRules.TryParseOrder(
                BiomeRules.DefaultOrder,
                vanillaBiomes,
                out string[] defaultOrder,
                out string defaultError
            ),
            defaultError
        );
        Check.Equal("biome: default order has eight biomes", 8, defaultOrder?.Length ?? 0);
        string[] expectedDefault =
        {
            "Meadows",
            "BlackForest",
            "Swamp",
            "Mountain",
            "Plains",
            "Mistlands",
            "AshLands",
            "DeepNorth",
        };
        Check.Equal(
            "biome: default order runs from Meadows to DeepNorth",
            string.Join(", ", expectedDefault),
            string.Join(", ", defaultOrder ?? Array.Empty<string>())
        );
        Check.Equal("biome: Meadows rank is 0", 0, BiomeRules.GetRank(defaultOrder, "Meadows"));
        Check.Equal(
            "biome: BlackForest rank is 1",
            1,
            BiomeRules.GetRank(defaultOrder, "BlackForest")
        );
        Check.Equal("biome: Swamp rank is 2", 2, BiomeRules.GetRank(defaultOrder, "Swamp"));
        Check.Equal("biome: Mountain rank is 3", 3, BiomeRules.GetRank(defaultOrder, "Mountain"));
        Check.Equal("biome: Plains rank is 4", 4, BiomeRules.GetRank(defaultOrder, "Plains"));
        Check.Equal("biome: Mistlands rank is 5", 5, BiomeRules.GetRank(defaultOrder, "Mistlands"));
        Check.Equal("biome: AshLands rank is 6", 6, BiomeRules.GetRank(defaultOrder, "AshLands"));
        Check.Equal("biome: DeepNorth rank is 7", 7, BiomeRules.GetRank(defaultOrder, "DeepNorth"));
        Check.Equal(
            "biome: Ocean is not in the default order",
            -1,
            BiomeRules.GetRank(defaultOrder, "Ocean")
        );

        Check.True(
            "biome: name outside the generated list is rejected",
            !BiomeRules.TryParseOrder(
                "Meadows, AbyssalShelf",
                vanillaBiomes,
                out _,
                out string absentError
            )
                && absentError != null
                && absentError.Contains("AbyssalShelf")
        );
        string[] moddedBiomes = vanillaBiomes.Concat(new[] { "AbyssalShelf", "desert" }).ToArray();
        Check.True(
            "biome: mod-added names are accepted from the generated list",
            BiomeRules.TryParseOrder(
                "Meadows, Abyssal Shelf, desert, BlackForest",
                moddedBiomes,
                out string[] moddedOrder,
                out string moddedError
            ),
            moddedError
        );
        Check.Equal(
            "biome: mod-added aliases resolve to generated names",
            "Meadows, AbyssalShelf, desert, BlackForest",
            string.Join(", ", moddedOrder ?? Array.Empty<string>())
        );
        Check.Equal(
            "biome: mod-added biome rank follows the configured order",
            1,
            BiomeRules.GetRank(moddedOrder, "abyssal_shelf")
        );
        Check.Equal(
            "biome: second mod-added biome rank follows the configured order",
            2,
            BiomeRules.GetRank(moddedOrder, "DESERT")
        );
        Check.Equal(
            "biome: biomes after mod-added names keep their rank",
            3,
            BiomeRules.GetRank(moddedOrder, "BlackForest")
        );

        Check.True(
            "biome: custom order parses",
            BiomeRules.TryParseOrder(
                "Swamp, Meadows",
                vanillaBiomes,
                out string[] customOrder,
                out string customError
            ),
            customError
        );
        Check.Equal(
            "biome: custom order puts Swamp first",
            0,
            BiomeRules.GetRank(customOrder, "Swamp")
        );
        Check.Equal(
            "biome: custom order puts Meadows second",
            1,
            BiomeRules.GetRank(customOrder, "Meadows")
        );
        Check.Equal(
            "biome: biome missing from a partial list has no rank",
            -1,
            BiomeRules.GetRank(customOrder, "BlackForest")
        );

        Check.True(
            "biome: names ignore case, spaces, hyphens and underscores",
            BiomeRules.TryParseOrder(
                "meadows, black forest, SWAMP, Mountain, plains, mistlands, ashlands, deep-north, Ocean",
                vanillaBiomes,
                out string[] aliasesOrder,
                out string aliasesError
            ),
            aliasesError
        );
        Check.Equal(
            "biome: aliases resolve to canonical names",
            "Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth, Ocean",
            string.Join(", ", aliasesOrder ?? Array.Empty<string>())
        );
        Check.Equal(
            "biome: Ocean can be ranked when added",
            8,
            BiomeRules.GetRank(aliasesOrder, "Ocean")
        );

        Check.True(
            "biome: Ocean can be placed anywhere in the order",
            BiomeRules.TryParseOrder(
                "Meadows, Ocean, BlackForest",
                vanillaBiomes,
                out string[] oceanOrder,
                out _
            )
        );
        Check.Equal(
            "biome: Ocean rank follows its position",
            1,
            BiomeRules.GetRank(oceanOrder, "Ocean")
        );
        Check.Equal(
            "biome: biomes after Ocean shift rank",
            2,
            BiomeRules.GetRank(oceanOrder, "BlackForest")
        );

        Check.True(
            "biome: unknown name is rejected",
            !BiomeRules.TryParseOrder(
                "Meadows, Atlantis",
                vanillaBiomes,
                out _,
                out string unknownError
            )
                && unknownError != null
                && unknownError.Contains("Atlantis")
        );
        Check.True(
            "biome: duplicate biome is rejected",
            !BiomeRules.TryParseOrder(
                "Meadows, Swamp, Meadows",
                vanillaBiomes,
                out _,
                out string duplicateError
            )
                && duplicateError != null
                && duplicateError.Contains("Meadows")
        );
        Check.True(
            "biome: alias duplicate is rejected",
            !BiomeRules.TryParseOrder(
                "BlackForest, Black Forest",
                vanillaBiomes,
                out _,
                out string aliasError
            )
                && aliasError != null
                && aliasError.Contains("BlackForest")
        );
        Check.True(
            "biome: empty order is rejected",
            !BiomeRules.TryParseOrder("   ", vanillaBiomes, out _, out string emptyError)
                && emptyError != null
        );
        Check.True(
            "biome: null order is rejected",
            !BiomeRules.TryParseOrder(null, vanillaBiomes, out _, out string nullError)
                && nullError != null
        );
        Check.True(
            "biome: trailing comma is rejected",
            !BiomeRules.TryParseOrder(
                "Meadows, BlackForest,",
                vanillaBiomes,
                out _,
                out string trailingError
            )
                && trailingError != null
        );
        Check.True(
            "biome: missing entry between commas is rejected",
            !BiomeRules.TryParseOrder("Meadows, , Swamp", vanillaBiomes, out _, out string gapError)
                && gapError != null
        );
        Check.True(
            "biome: empty generated list rejects every name",
            !BiomeRules.TryParseOrder(
                "Meadows",
                Array.Empty<string>(),
                out _,
                out string noBiomeError
            )
                && noBiomeError != null
                && noBiomeError.Contains("Meadows")
        );
        Check.True(
            "biome: null generated list rejects every name",
            !BiomeRules.TryParseOrder("Meadows", null, out _, out string nullBiomeError)
                && nullBiomeError != null
        );

        Check.Equal(
            "biome: unknown biome name has rank -1",
            -1,
            BiomeRules.GetRank(defaultOrder, "Atlantis")
        );
        Check.Equal(
            "biome: empty biome name has rank -1",
            -1,
            BiomeRules.GetRank(defaultOrder, "")
        );
        Check.Equal(
            "biome: null biome name has rank -1",
            -1,
            BiomeRules.GetRank(defaultOrder, null)
        );
        Check.Equal("biome: null order gives rank -1", -1, BiomeRules.GetRank(null, "Meadows"));
    }
}
