using System;
using HarmonyLib;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Harmony patches that make aggressive enemies ignore players whose equipment
/// is stronger than their own until the player attacks them.
/// </summary>
internal static class Patches
{
    /// <summary>
    /// Rebuilds MonsterAI target acquisition so feared players are skipped and
    /// the enemy picks the next valid target instead, or none. Uses the same
    /// rules as BaseAI.FindEnemy, with the fear filter added.
    /// </summary>
    [HarmonyPatch(typeof(BaseAI), "FindEnemy")]
    internal static class BaseAI_FindEnemy_SkipFearedPlayers
    {
        private static readonly AccessTools.FieldRef<BaseAI, Character> CharacterRef =
            AccessTools.FieldRefAccess<BaseAI, Character>("m_character");

        /// <summary>
        /// Forces the field ref to initialize at plugin load so a missing game
        /// field fails visibly at startup instead of during combat.
        /// </summary>
        public static void Initialize()
        {
            if (CharacterRef == null)
                throw new InvalidOperationException(
                    "Required BaseAI.m_character field was not found."
                );
        }

        private static bool Prefix(BaseAI __instance, ref Character __result)
        {
            if (__instance is not MonsterAI ai || !WeakEnemiesIgnoreYou.Enabled.Value)
                return true;

            if (!EnemyFear.HasUncrownedPlayer())
                return true;

            Character self = CharacterRef(__instance);
            if (self == null)
                self = __instance.GetComponent<Character>();
            if (self == null)
                return true;

            // An enemy that can never fear anyone gets the exact vanilla loop
            // back instead of the filtered one.
            if (!EnemyFear.CanEverFear(ai, self))
                return true;

            __result = FindEnemy(ai, self);
            return false;
        }

        private static Character FindEnemy(MonsterAI ai, Character self)
        {
            Vector3 position = ai.transform.position;
            EnemyFear.SearchContext context = EnemyFear.BeginSearch(ai, self);
            Character result = null;
            float distance = 99999f;

            foreach (Character candidate in Character.GetAllCharacters())
            {
                if (
                    !BaseAI.IsEnemy(self, candidate)
                    || candidate.IsDead()
                    || (candidate == Player.m_localPlayer && CinematicsManager.IsPlaying())
                    || candidate.m_aiSkipTarget
                )
                    continue;

                // Run the cheap vanilla filters before the fear check so players
                // the enemy cannot sense never build a fear input.
                BaseAI candidateAI = candidate.GetBaseAI();
                if (
                    !(
                        (candidateAI == null || !candidateAI.IsSleeping())
                        && ai.CanSenseTarget(candidate)
                    )
                )
                    continue;

                if (EnemyFear.IsFeared(ai, self, candidate, in context))
                    continue;

                float currentDistance = Vector3.Distance(position, candidate.transform.position);
                if (currentDistance < distance || result == null)
                {
                    result = candidate;
                    distance = currentDistance;
                }
            }

            if (result == null && ai.HuntPlayer())
            {
                Player closest = Player.GetClosestPlayer(position, 200f);
                if (closest != null && (closest.InDebugFlyMode() || closest.InGhostMode()))
                    return null;
                if (closest != null && EnemyFear.IsFeared(ai, self, closest, in context))
                    closest = FindClosestNonFearedPlayer(ai, self, position, 200f, in context);
                return closest;
            }

            return result;
        }

        private static Player FindClosestNonFearedPlayer(
            MonsterAI ai,
            Character self,
            Vector3 position,
            float maxRange,
            in EnemyFear.SearchContext context
        )
        {
            Player result = null;
            float distance = maxRange;
            foreach (Player player in Player.GetAllPlayers())
            {
                if (player == null || player.IsDead())
                    continue;
                if (player.InDebugFlyMode() || player.InGhostMode())
                    continue;
                if (EnemyFear.IsFeared(ai, self, player, in context))
                    continue;
                float currentDistance = Vector3.Distance(position, player.transform.position);
                if (currentDistance < distance)
                {
                    result = player;
                    distance = currentDistance;
                }
            }
            return result;
        }
    }

    /// <summary>
    /// Drops the current target of a MonsterAI when it is a player that the
    /// enemy fears, for example when the player equips better gear mid-fight,
    /// and calms the enemy down instead of letting it chase the player. A
    /// retaliating enemy keeps its attacker as target because IsFeared returns
    /// false while it targets them.
    /// </summary>
    [HarmonyPatch(typeof(MonsterAI), "UpdateTarget")]
    internal static class MonsterAI_UpdateTarget_DropFearedTarget
    {
        private static void Prefix(MonsterAI __instance, Humanoid humanoid)
        {
            bool enabled = WeakEnemiesIgnoreYou.Enabled.Value;
            if (!enabled)
                return;

            Character target = EnemyFear.GetTarget(__instance);
            if (
                target is not Player player
                || !EnemyFear.IsActiveFor(player, enabled, out EnemyFear.TargetGate gate)
            )
                return;

            Character self = humanoid != null ? humanoid : __instance.GetComponent<Character>();
            if (self == null || !EnemyFear.IsFeared(__instance, self, player, in gate))
                return;

            EnemyFear.ClearTarget(__instance);
            if (!__instance.HuntPlayer())
                EnemyFear.CalmDown(__instance);
        }
    }

    /// <summary>
    /// Records that an enemy was attacked by a player so it fights back
    /// regardless of its level or gear score, and makes the attacker its
    /// target once. The vanilla AI then keeps or loses the target with its
    /// normal distance, sight, hearing and combat timers.
    /// </summary>
    [HarmonyPatch(typeof(MonsterAI), "OnDamaged")]
    internal static class MonsterAI_OnDamaged_Retaliation
    {
        private static void Prefix(MonsterAI __instance, Character attacker)
        {
            if (attacker is not Player player || !WeakEnemiesIgnoreYou.Enabled.Value)
                return;

            if (!EnemyFear.IsActiveFor(player))
                return;

            Character self = __instance.GetComponent<Character>();
            if (
                self == null
                || self.IsDead()
                || self.GetHealth() <= 0f
                || self.IsTamed()
                || !BaseAI.IsEnemy(self, player)
            )
                return;

            EnemyFear.RecordRetaliation(__instance, player);
            EnemyFear.EnsureTarget(__instance, player);
        }
    }

    /// <summary>
    /// Logs when a retaliating enemy starts an attack against the player who
    /// hit it while it still targets them, so the live game log shows that an
    /// attack occurred.
    /// </summary>
    [HarmonyPatch(typeof(MonsterAI), "DoAttack")]
    internal static class MonsterAI_DoAttack_RetaliationLog
    {
        private static void Postfix(MonsterAI __instance, Character target, bool __result)
        {
            if (!__result || target is not Player player || !WeakEnemiesIgnoreYou.Enabled.Value)
                return;

            if (!EnemyFear.IsActiveFor(player))
                return;

            EnemyFear.LogRetaliationAttack(__instance, player);
        }
    }

    /// <summary>
    /// Signals the local equipment caches after the player equips an item: the
    /// gear score cache is dropped for any item, and armor items also refresh
    /// the armor message and the armor log on an armor change event.
    /// ArmorBiomeScore accepts only the local player and never changes
    /// targeting.
    /// </summary>
    [HarmonyPatch(typeof(Humanoid), "EquipItem")]
    internal static class Humanoid_EquipItem_NotifyArmorChanged
    {
        private static void Postfix(Humanoid __instance, ItemDrop.ItemData item)
        {
            ArmorBiomeScore.NotifyLocalArmorChanged(__instance, item);
        }
    }

    /// <summary>
    /// Signals the local equipment caches after the player unequips an item:
    /// the gear score cache is dropped for any item, and armor items also
    /// refresh the armor message and the armor log on an armor change event.
    /// ArmorBiomeScore accepts only the local player and never changes
    /// targeting.
    /// </summary>
    [HarmonyPatch(typeof(Humanoid), "UnequipItem")]
    internal static class Humanoid_UnequipItem_NotifyArmorChanged
    {
        private static void Postfix(Humanoid __instance, ItemDrop.ItemData item)
        {
            ArmorBiomeScore.NotifyLocalArmorChanged(__instance, item);
        }
    }

    /// <summary>
    /// Requests one armor message and armor log refresh when the local player
    /// is set, so a world load or a plugin reload checks the armor state once
    /// without polling the message every frame. Never changes targeting.
    /// </summary>
    [HarmonyPatch(typeof(Player), "SetLocalPlayer")]
    internal static class Player_SetLocalPlayer_RequestArmorRefresh
    {
        private static void Postfix()
        {
            ArmorBiomeScore.RequestLocalArmorRefresh();
        }
    }
}
