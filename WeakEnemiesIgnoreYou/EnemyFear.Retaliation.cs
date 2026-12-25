using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Target control and retaliation part of EnemyFear: reads and writes the
/// vanilla enemy target, calms a feared enemy, remembers the player who
/// damaged an enemy and logs the attacks made against that attacker.
/// </summary>
internal static partial class EnemyFear
{
    private sealed class Retaliation
    {
        public Character Attacker;
        public float LastHitTime;
        public int AttackCount;
    }

    private static readonly ConditionalWeakTable<MonsterAI, Retaliation> Retaliations =
        new ConditionalWeakTable<MonsterAI, Retaliation>();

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
