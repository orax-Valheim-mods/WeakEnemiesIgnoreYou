using System.Globalization;

namespace WeakEnemiesIgnoreYou.Tests;

/// <summary>
/// Proves that moving EnsureTarget from an OnDamaged postfix into the
/// OnDamaged prefix keeps the same targeting and aggro behavior in the cases
/// not covered by PatchVerificationTests: canceled or zero damage, several
/// hostile attackers in the same frame, an existing third-party target, a
/// dead/tamed/non-hostile enemy, a lost or replaced target, and the absence
/// of any later aggro write in the mod.
/// </summary>
internal static class RetaliationEquivalenceTests
{
    private const string EnemyFearType = "WeakEnemiesIgnoreYou.EnemyFear";
    private const string FindEnemyPatch =
        "WeakEnemiesIgnoreYou.Patches/BaseAI_FindEnemy_SkipFearedPlayers";
    private const string UpdateTargetPatch =
        "WeakEnemiesIgnoreYou.Patches/MonsterAI_UpdateTarget_DropFearedTarget";
    private const string OnDamagedPatch =
        "WeakEnemiesIgnoreYou.Patches/MonsterAI_OnDamaged_Retaliation";
    private const string DoAttackPatch =
        "WeakEnemiesIgnoreYou.Patches/MonsterAI_DoAttack_RetaliationLog";

    private sealed record ScannedMethod(
        string TypeName,
        string MethodName,
        IReadOnlyList<IlInstruction> Il
    );

    public static void Run(string gameAssemblyPath, string modDllPath)
    {
        using AssemblyMetadata game = new AssemblyMetadata(gameAssemblyPath);
        using AssemblyMetadata mod = new AssemblyMetadata(modDllPath);
        IReadOnlyList<ScannedMethod> scanned = DecodeAllMethods(mod);

        Check.Group(
            "retaliation equivalence: canceled attack or zero damage",
            () => VerifyZeroDamage(game, mod)
        );
        Check.Group(
            "retaliation equivalence: multiple hostile attackers in one frame",
            () => VerifyMultipleAttackers(game, mod)
        );
        Check.Group(
            "retaliation equivalence: existing third-party target",
            () => VerifyThirdPartyTarget(game, mod)
        );
        Check.Group(
            "retaliation equivalence: dead, tamed or non-hostile enemy",
            () => VerifyEnemyGuard(mod)
        );
        Check.Group(
            "retaliation equivalence: lost or replaced target",
            () => VerifyLostOrReplacedTarget(game, mod)
        );
        Check.Group(
            "retaliation equivalence: no aggro write after the hit",
            () => VerifyNoLaterAggroWrite(mod, scanned)
        );
    }

    private static void VerifyZeroDamage(AssemblyMetadata game, AssemblyMetadata mod)
    {
        // Character.ApplyDamage returns when the final damage is <= 0.1, before
        // reading the m_onDamaged delegate. That delegate is the only way to
        // reach MonsterAI.OnDamaged, so canceled or zero-damage hits never run
        // the old prefix/postfix pair or the new prefix-only patch.
        var applyDamage = game.DecodeIl("Character", "ApplyDamage", 4);
        int thresholdIndex = applyDamage
            .ToList()
            .FindIndex(i => i.OpCode == "ldc.r4" && i.Operand == "0.1");
        int branchIndex = -1;
        if (thresholdIndex >= 0)
        {
            for (int i = thresholdIndex + 1; i < applyDamage.Count; i++)
            {
                if (IsBranch(applyDamage[i].OpCode))
                {
                    branchIndex = i;
                    break;
                }
            }
        }
        int branchOffset = branchIndex >= 0 ? applyDamage[branchIndex].Offset : -1;
        int branchTarget = branchIndex >= 0 ? ParseTargetOffset(applyDamage[branchIndex]) : -1;
        int firstDelegateRead = applyDamage
            .ToList()
            .FindIndex(i =>
                i.OpCode == "ldfld"
                && i.TargetType == "Character"
                && i.TargetMember == "m_onDamaged"
            );
        bool returnOnLowDamage =
            thresholdIndex >= 0
            && branchIndex > thresholdIndex
            && applyDamage[branchIndex].OpCode.StartsWith("bgt")
            && HasRetBetween(applyDamage, branchOffset, branchTarget)
            && firstDelegateRead > branchIndex
            && branchTarget <= applyDamage[firstDelegateRead].Offset;
        Check.True(
            "Character.ApplyDamage returns for <= 0.1 damage before reading m_onDamaged",
            returnOnLowDamage,
            $"threshold={thresholdIndex}, branch={branchIndex}, target=IL_{branchTarget:X4}, delegateRead={firstDelegateRead}"
        );

        var rpcDamage = game.DecodeIl("Character", "RPC_Damage", 2);
        int applyDamageCall = IndexOfCall(rpcDamage, "Character", "ApplyDamage");
        int isDodgeInvincible = IndexOfCall(rpcDamage, "Character", "IsDodgeInvincible");
        int isDead = IndexOfCall(rpcDamage, "Character", "IsDead");
        int isTeleporting = IndexOfCall(rpcDamage, "Character", "IsTeleporting");
        int inCutscene = IndexOfCall(rpcDamage, "Character", "InCutscene");
        int dodgeableRead = IndexOfFieldRead(rpcDamage, "HitData", "m_dodgeable");
        bool guardsBeforeApply =
            applyDamageCall >= 0
            && isDodgeInvincible >= 0
            && isDodgeInvincible < applyDamageCall
            && dodgeableRead >= 0
            && dodgeableRead < applyDamageCall
            && isDead >= 0
            && isDead < applyDamageCall
            && isTeleporting >= 0
            && isTeleporting < applyDamageCall
            && inCutscene >= 0
            && inCutscene < applyDamageCall
            && CountRetBefore(rpcDamage, applyDamageCall) >= 4;
        Check.True(
            "Character.RPC_Damage rejects dodged, dead, teleporting and cutscene hits before ApplyDamage",
            guardsBeforeApply,
            $"ApplyDamage={applyDamageCall}, dodge={isDodgeInvincible}, dead={isDead}, teleport={isTeleporting}, cutscene={inCutscene}"
        );

        var wakeOps = game.FindReferenceOps("BaseAI", "Awake");
        bool virtualOnDamaged = wakeOps.Any(op => op.Op == "ldvirtftn" && op.Member == "OnDamaged");
        bool directOnDamaged = wakeOps.Any(op => op.Op == "ldftn" && op.Member == "OnDamaged");
        Check.True(
            "MonsterAI.OnDamaged is reached only through ApplyDamage's m_onDamaged delegate",
            firstDelegateRead >= 0
                && applyDamage.Any(i =>
                    (i.OpCode == "call" || i.OpCode == "callvirt")
                    && i.TargetType == "System.Action`2<float, Character>"
                    && i.TargetMember == "Invoke"
                )
                && virtualOnDamaged
                && !directOnDamaged
        );

        string[] patchTargets = mod.GetAllHarmonyPatches()
            .Select(p => $"{p.DeclaringType}.{p.MethodName}")
            .ToArray();
        Check.True(
            "zero-damage hits cannot reach the mod: no patch on ApplyDamage, RPC_Damage or BaseAI.OnDamaged",
            patchTargets.Length == 7
                && patchTargets.Contains("MonsterAI.OnDamaged")
                && patchTargets.Contains("Player.SetLocalPlayer")
                && !patchTargets.Contains("Character.ApplyDamage")
                && !patchTargets.Contains("Character.RPC_Damage")
                && !patchTargets.Contains("BaseAI.OnDamaged")
        );
    }

    private static void VerifyMultipleAttackers(AssemblyMetadata game, AssemblyMetadata mod)
    {
        var prefix = mod.DecodeIl(OnDamagedPatch, "Prefix");
        int isPlayerIndex = prefix
            .ToList()
            .FindIndex(i => i.OpCode == "isinst" && i.TargetType == "Player");
        int recordIndex = IndexOfCall(prefix, EnemyFearType, "RecordRetaliation");
        int ensureIndex = IndexOfCall(prefix, EnemyFearType, "EnsureTarget");
        Check.True(
            "non-player hostile attackers are rejected before RecordRetaliation and EnsureTarget",
            isPlayerIndex >= 0
                && recordIndex > isPlayerIndex
                && ensureIndex > recordIndex
                && HasBranchSkippingToRetAfter(
                    prefix,
                    isPlayerIndex,
                    recordIndex,
                    prefix[ensureIndex].Offset
                ),
            $"player={isPlayerIndex}, record={recordIndex}, ensure={ensureIndex}"
        );

        var setTarget = game.DecodeIl("MonsterAI", "SetTarget", 1);
        int targetRead = IndexOfFieldRead(setTarget, "MonsterAI", "m_targetCreature");
        int targetWrite = IndexOfFieldWrite(setTarget, "MonsterAI", "m_targetCreature");
        int lastTargetWrite = setTarget
            .ToList()
            .FindLastIndex(i =>
                i.OpCode == "stfld"
                && i.TargetType == "MonsterAI"
                && i.TargetMember == "m_targetCreature"
            );
        bool nullGuard =
            targetRead >= 0
            && targetWrite > targetRead
            && lastTargetWrite >= targetWrite
            && HasBranchSkippingToRetAfter(
                setTarget,
                targetRead,
                targetWrite,
                setTarget[lastTargetWrite].Offset
            );
        Check.True(
            "vanilla SetTarget never overwrites an existing target, so a following hostile attacker cannot steal it",
            nullGuard
        );

        var ensureTarget = mod.DecodeIl(EnemyFearType, "EnsureTarget");
        int getTargetIndex = IndexOfCall(ensureTarget, EnemyFearType, "GetTarget");
        int targetEqualityIndex = IndexOfCallAfter(
            ensureTarget,
            getTargetIndex,
            "UnityEngine.Object",
            "op_Equality"
        );
        int clearTargetIndex = IndexOfCall(ensureTarget, EnemyFearType, "ClearTarget");
        int setTargetInvokeIndex = IndexOfCall(
            ensureTarget,
            "System.Reflection.MethodBase",
            "Invoke"
        );
        bool alreadyTargetNoOp =
            getTargetIndex >= 0
            && targetEqualityIndex > getTargetIndex
            && clearTargetIndex > targetEqualityIndex
            && setTargetInvokeIndex > clearTargetIndex
            && HasBranchSkippingToRetAfter(
                ensureTarget,
                targetEqualityIndex,
                clearTargetIndex,
                ensureTarget[setTargetInvokeIndex].Offset
            );
        Check.True(
            "EnsureTarget is a no-op when the attacker is already the target (repeated same-frame hits do not rewrite it)",
            alreadyTargetNoOp
        );

        bool differentTargetReplaces =
            clearTargetIndex > targetEqualityIndex
            && HasBranchIntoRange(
                ensureTarget,
                targetEqualityIndex,
                clearTargetIndex,
                ensureTarget[targetEqualityIndex].Offset,
                ensureTarget[clearTargetIndex].Offset
            )
            && setTargetInvokeIndex > clearTargetIndex;
        var recordRetaliation = mod.DecodeIl(EnemyFearType, "RecordRetaliation");
        bool storesAttacker = recordRetaliation.Any(i =>
            i.OpCode == "stfld"
            && i.TargetType == EnemyFearType + "/Retaliation"
            && i.TargetMember == "Attacker"
        );
        Check.True(
            "a different qualifying attacker replaces the target and is recorded, so the latest player hit wins as before",
            differentTargetReplaces && storesAttacker,
            $"replace={differentTargetReplaces}, store={storesAttacker}"
        );

        var originalOnDamaged = game.DecodeIl("MonsterAI", "OnDamaged", 2);
        int baseOnDamagedIndex = IndexOfCall(originalOnDamaged, "BaseAI", "OnDamaged");
        int wakeupIndex = IndexOfCall(originalOnDamaged, "MonsterAI", "Wakeup");
        int setAlertedIndex = IndexOfCall(originalOnDamaged, "BaseAI", "SetAlerted");
        int originalSetTargetIndex = IndexOfCall(originalOnDamaged, "MonsterAI", "SetTarget");
        bool originalOrder =
            baseOnDamagedIndex >= 0
            && wakeupIndex > baseOnDamagedIndex
            && setAlertedIndex > wakeupIndex
            && originalSetTargetIndex > setAlertedIndex;
        bool oldAndNewOrder =
            recordIndex >= 0
            && ensureIndex > recordIndex
            && mod.GetType(OnDamagedPatch).Methods.All(m => m.Name != "Postfix")
            && originalOrder
            && nullGuard;
        Check.True(
            "prefix-only matches old prefix+postfix: EnsureTarget runs before original OnDamaged and nothing writes the target after",
            oldAndNewOrder,
            $"record={recordIndex}, ensure={ensureIndex}, originalSetTarget={originalSetTargetIndex}"
        );

        var wakeup = game.DecodeIl("MonsterAI", "Wakeup");
        var monsterSetAlerted = game.DecodeIl("MonsterAI", "SetAlerted", 1);
        bool middleStepsReadTarget =
            wakeup.Any(i =>
                i.TargetType == "MonsterAI"
                && (i.TargetMember == "m_targetCreature" || i.TargetMember == "m_targetStatic")
            )
            || monsterSetAlerted.Any(i =>
                i.TargetType == "MonsterAI"
                && (i.TargetMember == "m_targetCreature" || i.TargetMember == "m_targetStatic")
            );
        Check.True(
            "vanilla steps between the prefix and SetTarget do not depend on the target value",
            !middleStepsReadTarget
        );
    }

    private static void VerifyThirdPartyTarget(AssemblyMetadata game, AssemblyMetadata mod)
    {
        var ensureTarget = mod.DecodeIl(EnemyFearType, "EnsureTarget");
        int getTargetIndex = IndexOfCall(ensureTarget, EnemyFearType, "GetTarget");
        int equalityIndex = IndexOfCallAfter(
            ensureTarget,
            getTargetIndex,
            "UnityEngine.Object",
            "op_Equality"
        );
        int clearTargetIndex = IndexOfCall(ensureTarget, EnemyFearType, "ClearTarget");
        int invokeIndex = IndexOfCall(ensureTarget, "System.Reflection.MethodBase", "Invoke");
        Check.True(
            "EnsureTarget clears and replaces any target that differs from the attacker, not only a null target",
            getTargetIndex >= 0
                && equalityIndex > getTargetIndex
                && clearTargetIndex > equalityIndex
                && invokeIndex > clearTargetIndex
                && HasBranchIntoRange(
                    ensureTarget,
                    equalityIndex,
                    clearTargetIndex,
                    ensureTarget[equalityIndex].Offset,
                    ensureTarget[clearTargetIndex].Offset
                )
                && HasBranchSkippingToRetAfter(
                    ensureTarget,
                    equalityIndex,
                    clearTargetIndex,
                    ensureTarget[invokeIndex].Offset
                )
        );

        var clearTarget = mod.DecodeIl(EnemyFearType, "ClearTarget");
        bool clearsCreatureAndStatic =
            clearTarget.Any(i =>
                i.OpCode == "ldsfld"
                && i.TargetType == EnemyFearType
                && i.TargetMember == "TargetCreatureRef"
            )
            && clearTarget.Any(i =>
                i.OpCode == "ldsfld"
                && i.TargetType == EnemyFearType
                && i.TargetMember == "TargetStaticRef"
            )
            && clearTarget.Count(i => i.OpCode == "ldnull") >= 2
            && clearTarget.Count(i => i.OpCode == "stind.ref") >= 2;
        Check.True(
            "ClearTarget clears both m_targetCreature and m_targetStatic through the cached field refs",
            clearsCreatureAndStatic
        );

        var cctor = mod.DecodeIl(EnemyFearType, ".cctor");
        Check.True(
            "EnemyFear caches the m_targetCreature and m_targetStatic field refs used by ClearTarget and GetTarget",
            cctor.Count(i =>
                i.TargetType == "HarmonyLib.AccessTools" && i.TargetMember == "FieldRefAccess"
            ) == 2
                && cctor.Any(i => i.StringValue == "m_targetCreature")
                && cctor.Any(i => i.StringValue == "m_targetStatic")
        );

        var prefix = mod.DecodeIl(OnDamagedPatch, "Prefix");
        Check.True(
            "the OnDamaged prefix replaces a third-party target before vanilla OnDamaged runs",
            IndexOfCall(prefix, EnemyFearType, "EnsureTarget") > 0
                && IndexOfCall(prefix, EnemyFearType, "RecordRetaliation")
                    < IndexOfCall(prefix, EnemyFearType, "EnsureTarget")
                && mod.GetType(OnDamagedPatch).Methods.All(m => m.Name != "Postfix")
        );

        var setTarget = game.DecodeIl("MonsterAI", "SetTarget", 1);
        int targetRead = IndexOfFieldRead(setTarget, "MonsterAI", "m_targetCreature");
        int targetWrite = IndexOfFieldWrite(setTarget, "MonsterAI", "m_targetCreature");
        int lastTargetWrite = setTarget
            .ToList()
            .FindLastIndex(i =>
                i.OpCode == "stfld"
                && i.TargetType == "MonsterAI"
                && i.TargetMember == "m_targetCreature"
            );
        Check.True(
            "vanilla SetTarget called after the prefix sees the existing player target and leaves it unchanged",
            targetRead >= 0
                && targetWrite > targetRead
                && lastTargetWrite >= targetWrite
                && HasBranchSkippingToRetAfter(
                    setTarget,
                    targetRead,
                    targetWrite,
                    setTarget[lastTargetWrite].Offset
                )
        );
    }

    private static void VerifyEnemyGuard(AssemblyMetadata mod)
    {
        var prefix = mod.DecodeIl(OnDamagedPatch, "Prefix");
        int getComponentIndex = IndexOfCall(prefix, "UnityEngine.Component", "GetComponent");
        int isDeadIndex = IndexOfCall(prefix, "Character", "IsDead");
        int getHealthIndex = IndexOfCall(prefix, "Character", "GetHealth");
        int isTamedIndex = IndexOfCall(prefix, "Character", "IsTamed");
        int isEnemyIndex = IndexOfCall(prefix, "BaseAI", "IsEnemy");
        int recordIndex = IndexOfCall(prefix, EnemyFearType, "RecordRetaliation");
        int ensureIndex = IndexOfCall(prefix, EnemyFearType, "EnsureTarget");
        Check.True(
            "OnDamaged prefix checks self null, dead or zero health, tamed and non-hostile before RecordRetaliation and EnsureTarget",
            getComponentIndex >= 0
                && isDeadIndex > getComponentIndex
                && getHealthIndex > isDeadIndex
                && isTamedIndex > getHealthIndex
                && isEnemyIndex > isTamedIndex
                && recordIndex > isEnemyIndex
                && ensureIndex > recordIndex
                && HasBranchSkippingToRetAfter(
                    prefix,
                    isEnemyIndex,
                    recordIndex,
                    prefix[ensureIndex].Offset
                ),
            $"component={getComponentIndex}, dead={isDeadIndex}, health={getHealthIndex}, tamed={isTamedIndex}, enemy={isEnemyIndex}, record={recordIndex}, ensure={ensureIndex}"
        );

        int nullCompareIndex = IndexOfCallAfter(
            prefix,
            getComponentIndex,
            "UnityEngine.Object",
            "op_Equality"
        );
        bool eachGuardReturns = recordIndex >= 0 && ensureIndex > recordIndex;
        foreach (
            int guardIndex in new[]
            {
                getComponentIndex,
                isDeadIndex,
                getHealthIndex,
                isTamedIndex,
                isEnemyIndex,
            }
        )
        {
            eachGuardReturns &=
                guardIndex >= 0
                && HasBranchSkippingToRetAfter(
                    prefix,
                    guardIndex,
                    recordIndex,
                    prefix[ensureIndex].Offset
                );
        }
        Check.True(
            "the null self, dead, zero-health, tamed and non-hostile guards each skip both mod actions",
            eachGuardReturns
                && nullCompareIndex > getComponentIndex
                && nullCompareIndex < isDeadIndex
                && mod.GetType(EnemyFearType).Methods.All(m => m.Name != "IsRetaliationAttacker")
                && mod.GetType(OnDamagedPatch).Methods.All(m => m.Name != "Postfix")
        );
    }

    private static void VerifyLostOrReplacedTarget(AssemblyMetadata game, AssemblyMetadata mod)
    {
        var isRetaliating = mod.DecodeIl(EnemyFearType, "IsRetaliating");
        var isRetaliatingCore = mod.DecodeIl(EnemyFearType, "IsRetaliatingCore");
        int attackerFieldIndex = isRetaliatingCore
            .ToList()
            .FindIndex(i =>
                i.OpCode == "ldfld"
                && i.TargetType == EnemyFearType + "/Retaliation"
                && i.TargetMember == "Attacker"
            );
        int getTargetIndex = IndexOfCall(isRetaliatingCore, EnemyFearType, "GetTarget");
        int equalityAfterAttacker = IndexOfCallAfter(
            isRetaliatingCore,
            attackerFieldIndex,
            "UnityEngine.Object",
            "op_Equality"
        );
        int equalityAfterGetTarget = IndexOfCallAfter(
            isRetaliatingCore,
            getTargetIndex,
            "UnityEngine.Object",
            "op_Equality"
        );
        Check.True(
            "IsRetaliating checks the active state once and delegates to the recorded attacker and current target check",
            HasCall(isRetaliating, EnemyFearType, "IsActiveFor")
                && HasCall(isRetaliating, EnemyFearType, "IsRetaliatingCore")
                && !HasCall(isRetaliating, EnemyFearType, "GetTarget")
        );
        Check.True(
            "IsRetaliating requires both the recorded attacker and the current enemy target to match",
            attackerFieldIndex >= 0
                && equalityAfterAttacker > attackerFieldIndex
                && getTargetIndex > equalityAfterAttacker
                && equalityAfterGetTarget > getTargetIndex
                && !HasCall(isRetaliatingCore, EnemyFearType, "EnsureTarget")
                && !HasCall(isRetaliatingCore, EnemyFearType, "ClearTarget")
        );

        var lostTarget = new FearRules.Input
        {
            Enabled = true,
            ExcludeBosses = true,
            ExcludeDungeons = true,
            TargetIsPlayer = true,
            HostileToTarget = true,
            PlayerStronger = true,
            IsRetaliating = false,
        };
        var stillTargeting = lostTarget;
        stillTargeting.IsRetaliating = true;
        Check.True(
            "lost target: IsFeared is false while targeting the attacker and true again once the target is lost",
            FearRules.ShouldFear(stillTargeting)
                && !FearRules.IsFeared(stillTargeting)
                && FearRules.ShouldFear(lostTarget)
                && FearRules.IsFeared(lostTarget)
        );

        var replacedTarget = new FearRules.Input
        {
            Enabled = true,
            ExcludeBosses = true,
            ExcludeDungeons = true,
            TargetIsPlayer = true,
            HostileToTarget = true,
            PlayerStronger = ArmorBiomeRules.IsStronger(2, 1, 1),
            ScoringFailureReason = ArmorBiomeRules.GetFailureReason(2, 1, 1),
            IsRetaliating = false,
        };
        var stillTargetingBiome = replacedTarget;
        stillTargetingBiome.IsRetaliating = true;
        Check.True(
            "replaced target: IsFeared is false while targeting the attacker and true again once the target is replaced",
            FearRules.ShouldFear(stillTargetingBiome)
                && !FearRules.IsFeared(stillTargetingBiome)
                && FearRules.ShouldFear(replacedTarget)
                && FearRules.IsFeared(replacedTarget)
        );

        var findEnemy = mod.DecodeIl(FindEnemyPatch, "FindEnemy");
        int isFearedIndex = IndexOfCall(findEnemy, EnemyFearType, "IsFeared");
        int canSenseIndex = IndexOfCall(findEnemy, "BaseAI", "CanSenseTarget");
        int isSleepingIndex = IndexOfCall(findEnemy, "BaseAI", "IsSleeping");
        Check.True(
            "filtered FindEnemy runs the cheap sleeping and sensing checks before the fear check of a candidate",
            isFearedIndex >= 0
                && canSenseIndex >= 0
                && isSleepingIndex >= 0
                && canSenseIndex < isFearedIndex
                && isSleepingIndex < isFearedIndex
        );

        var fallback = mod.DecodeIl(FindEnemyPatch, "FindClosestNonFearedPlayer");
        Check.True(
            "HuntPlayer fallback skips feared players too",
            HasCall(fallback, EnemyFearType, "IsFeared")
        );

        var updatePrefix = mod.DecodeIl(UpdateTargetPatch, "Prefix");
        Check.True(
            "UpdateTarget prefix only clears a feared target and calms the enemy, never sets a target or alerts it",
            HasCall(updatePrefix, EnemyFearType, "IsFeared")
                && HasCall(updatePrefix, EnemyFearType, "ClearTarget")
                && !HasCall(updatePrefix, EnemyFearType, "EnsureTarget")
                && HasCall(updatePrefix, EnemyFearType, "CalmDown")
                && !HasCall(updatePrefix, "BaseAI", "SetAlerted")
        );
    }

    private static void VerifyNoLaterAggroWrite(
        AssemblyMetadata mod,
        IReadOnlyList<ScannedMethod> scanned
    )
    {
        string[] guardedPatches = { FindEnemyPatch, UpdateTargetPatch, OnDamagedPatch };
        Check.True(
            "no postfix on FindEnemy, UpdateTarget or OnDamaged can write aggro after the hit",
            guardedPatches.All(typeName =>
                mod.GetType(typeName).Methods.All(m => m.Name != "Postfix")
            )
        );

        var doAttackPostfix = mod.DecodeIl(DoAttackPatch, "Postfix");
        Check.True(
            "DoAttack postfix only logs and never writes target, alert or combat timers",
            HasCall(doAttackPostfix, EnemyFearType, "LogRetaliationAttack")
                && !HasCall(doAttackPostfix, EnemyFearType, "EnsureTarget")
                && !HasCall(doAttackPostfix, EnemyFearType, "ClearTarget")
                && !HasCall(doAttackPostfix, EnemyFearType, "CalmDown")
                && !doAttackPostfix.Any(i =>
                    i.TargetMember == "m_targetCreature"
                    || i.TargetMember == "m_targetStatic"
                    || i.TargetMember == "m_alerted"
                    || i.TargetMember == "m_timeSinceAttacking"
                    || i.TargetMember == "m_timeSinceSensedTargetCreature"
                    || i.TargetMember == "m_unableToAttackTargetTimer"
                    || i.TargetMember == "m_pauseTimer"
                )
        );

        string[] aggroFields =
        {
            "m_targetCreature",
            "m_targetStatic",
            "m_alerted",
            "m_timeSinceAttacking",
            "m_timeSinceSensedTargetCreature",
            "m_unableToAttackTargetTimer",
            "m_pauseTimer",
            "m_timeSinceHurt",
        };
        List<string> directWrites = new List<string>();
        foreach (ScannedMethod method in scanned)
        {
            foreach (IlInstruction instruction in method.Il)
            {
                if (
                    (instruction.OpCode == "stfld" || instruction.OpCode == "stsfld")
                    && (instruction.TargetType == "MonsterAI" || instruction.TargetType == "BaseAI")
                    && aggroFields.Contains(instruction.TargetMember)
                )
                {
                    directWrites.Add(
                        $"{method.TypeName}.{method.MethodName} -> {instruction.TargetType}.{instruction.TargetMember}"
                    );
                }
            }
        }
        Check.True(
            "no mod method writes MonsterAI or BaseAI aggro fields directly",
            directWrites.Count == 0,
            string.Join("; ", directWrites)
        );

        string Callers(string member)
        {
            return string.Join(
                ", ",
                scanned
                    .Where(method =>
                        method.Il.Any(i =>
                            (i.OpCode == "call" || i.OpCode == "callvirt")
                            && i.TargetType == EnemyFearType
                            && i.TargetMember == member
                        )
                    )
                    .Select(method => $"{method.TypeName}.{method.MethodName}")
                    .OrderBy(name => name, StringComparer.Ordinal)
            );
        }

        Check.Equal(
            "EnsureTarget is called only by the validated OnDamaged prefix",
            OnDamagedPatch + ".Prefix",
            Callers("EnsureTarget")
        );
        Check.Equal(
            "RecordRetaliation is called only by the validated OnDamaged prefix",
            OnDamagedPatch + ".Prefix",
            Callers("RecordRetaliation")
        );
        Check.Equal(
            "ClearTarget is called only by EnsureTarget and the UpdateTarget fear check",
            EnemyFearType + ".EnsureTarget, " + UpdateTargetPatch + ".Prefix",
            Callers("ClearTarget")
        );
        Check.Equal(
            "CalmDown is called only by the UpdateTarget fear check",
            UpdateTargetPatch + ".Prefix",
            Callers("CalmDown")
        );
        Check.Equal(
            "LogRetaliationAttack is called only by the DoAttack postfix",
            DoAttackPatch + ".Postfix",
            Callers("LogRetaliationAttack")
        );

        List<string> setTargetInvokes = new List<string>();
        List<string> setAlertedInvokes = new List<string>();
        List<string> fieldRefInvokes = new List<string>();
        foreach (ScannedMethod method in scanned)
        {
            foreach (IlInstruction instruction in method.Il)
            {
                if (
                    (instruction.OpCode == "callvirt" || instruction.OpCode == "call")
                    && instruction.TargetType == "System.Reflection.MethodBase"
                    && instruction.TargetMember == "Invoke"
                )
                {
                    if (
                        method.Il.Any(i =>
                            i.OpCode == "ldsfld"
                            && i.TargetType == EnemyFearType
                            && i.TargetMember == "SetTargetMethod"
                        )
                    )
                    {
                        setTargetInvokes.Add($"{method.TypeName}.{method.MethodName}");
                    }
                    if (
                        method.Il.Any(i =>
                            i.OpCode == "ldsfld"
                            && i.TargetType == EnemyFearType
                            && i.TargetMember == "SetAlertedMethod"
                        )
                    )
                    {
                        setAlertedInvokes.Add($"{method.TypeName}.{method.MethodName}");
                    }
                }
                if (
                    instruction.OpCode == "callvirt"
                    && instruction.TargetType
                        == "HarmonyLib.AccessTools/FieldRef`2<MonsterAI, Character>"
                    && instruction.TargetMember == "Invoke"
                )
                {
                    fieldRefInvokes.Add(
                        $"{method.TypeName}.{method.MethodName} -> m_targetCreature"
                    );
                }
                if (
                    instruction.OpCode == "callvirt"
                    && instruction.TargetType
                        == "HarmonyLib.AccessTools/FieldRef`2<MonsterAI, StaticTarget>"
                    && instruction.TargetMember == "Invoke"
                )
                {
                    fieldRefInvokes.Add($"{method.TypeName}.{method.MethodName} -> m_targetStatic");
                }
            }
        }
        Check.Equal(
            "SetTarget is reflected only by EnsureTarget",
            EnemyFearType + ".EnsureTarget",
            string.Join(
                ", ",
                setTargetInvokes.Distinct().OrderBy(name => name, StringComparer.Ordinal)
            )
        );
        Check.Equal(
            "SetAlerted is reflected only by CalmDown",
            EnemyFearType + ".CalmDown",
            string.Join(
                ", ",
                setAlertedInvokes.Distinct().OrderBy(name => name, StringComparer.Ordinal)
            )
        );
        Check.True(
            "the cached target field refs are invoked only by GetTarget and ClearTarget",
            fieldRefInvokes
                .Distinct()
                .All(entry =>
                    entry.Contains(EnemyFearType + ".GetTarget")
                    || entry.Contains(EnemyFearType + ".ClearTarget")
                )
                && fieldRefInvokes.Any(entry =>
                    entry.Contains(EnemyFearType + ".ClearTarget")
                    && entry.EndsWith("m_targetCreature")
                )
                && fieldRefInvokes.Any(entry =>
                    entry.Contains(EnemyFearType + ".ClearTarget")
                    && entry.EndsWith("m_targetStatic")
                )
                && fieldRefInvokes.Any(entry =>
                    entry.Contains(EnemyFearType + ".GetTarget")
                    && entry.EndsWith("m_targetCreature")
                ),
            string.Join("; ", fieldRefInvokes.Distinct())
        );

        var logAttack = mod.DecodeIl(EnemyFearType, "LogRetaliationAttack");
        Check.True(
            "LogRetaliationAttack only updates the retaliation attack counter and writes a log line",
            !HasCall(logAttack, EnemyFearType, "EnsureTarget")
                && !HasCall(logAttack, EnemyFearType, "ClearTarget")
                && !HasCall(logAttack, EnemyFearType, "CalmDown")
                && !logAttack.Any(i =>
                    i.TargetMember == "m_targetCreature"
                    || i.TargetMember == "m_targetStatic"
                    || i.TargetMember == "m_alerted"
                    || i.TargetMember == "m_timeSinceAttacking"
                    || i.TargetMember == "m_timeSinceSensedTargetCreature"
                    || i.TargetMember == "m_unableToAttackTargetTimer"
                    || i.TargetMember == "m_pauseTimer"
                )
        );
    }

    private static IReadOnlyList<ScannedMethod> DecodeAllMethods(AssemblyMetadata mod)
    {
        List<ScannedMethod> result = new List<ScannedMethod>();
        foreach (string typeName in mod.AllTypeNames())
        {
            TypeData type = mod.GetType(typeName);
            foreach (MethodData method in type.Methods)
            {
                if (method.RelativeVirtualAddress == 0 || string.IsNullOrEmpty(method.Name))
                    continue;
                result.Add(
                    new ScannedMethod(
                        typeName,
                        method.Name,
                        mod.DecodeIl(typeName, method.Name, method.Parameters.Count)
                    )
                );
            }
        }
        return result;
    }

    private static bool IsBranch(string opCode)
    {
        return opCode == "br"
            || opCode == "br.s"
            || opCode.StartsWith("brfalse")
            || opCode.StartsWith("brtrue")
            || opCode.StartsWith("beq")
            || opCode.StartsWith("bne")
            || opCode.StartsWith("bge")
            || opCode.StartsWith("bgt")
            || opCode.StartsWith("ble")
            || opCode.StartsWith("blt")
            || opCode.StartsWith("leave");
    }

    private static int ParseTargetOffset(IlInstruction instruction)
    {
        if (instruction.Operand == null || !instruction.Operand.StartsWith("IL_"))
            return -1;
        return int.TryParse(
            instruction.Operand.Substring(3),
            NumberStyles.HexNumber,
            CultureInfo.InvariantCulture,
            out int offset
        )
            ? offset
            : -1;
    }

    private static bool HasRetBetween(
        IReadOnlyList<IlInstruction> il,
        int startOffset,
        int endOffset
    )
    {
        return il.Any(i => i.OpCode == "ret" && i.Offset > startOffset && i.Offset < endOffset);
    }

    private static int CountRetBefore(IReadOnlyList<IlInstruction> il, int endIndex)
    {
        int count = 0;
        for (int i = 0; i < endIndex && i < il.Count; i++)
        {
            if (il[i].OpCode == "ret")
                count++;
        }
        return count;
    }

    private static bool HasBranchSkippingToRetAfter(
        IReadOnlyList<IlInstruction> il,
        int fromIndex,
        int toIndex,
        int afterOffset
    )
    {
        if (fromIndex < 0)
            return false;
        int end = toIndex < 0 ? il.Count : Math.Min(toIndex, il.Count);
        for (int i = fromIndex; i < end; i++)
        {
            if (!IsBranch(il[i].OpCode))
                continue;
            int target = ParseTargetOffset(il[i]);
            if (
                target > afterOffset
                && il.Any(instruction =>
                    instruction.OpCode == "ret" && instruction.Offset == target
                )
            )
                return true;
        }
        return false;
    }

    private static bool HasBranchIntoRange(
        IReadOnlyList<IlInstruction> il,
        int fromIndex,
        int toIndex,
        int minOffsetExclusive,
        int maxOffsetInclusive
    )
    {
        if (fromIndex < 0)
            return false;
        int end = toIndex < 0 ? il.Count : Math.Min(toIndex, il.Count);
        for (int i = fromIndex; i < end; i++)
        {
            if (!IsBranch(il[i].OpCode))
                continue;
            int target = ParseTargetOffset(il[i]);
            if (target > minOffsetExclusive && target <= maxOffsetInclusive)
                return true;
        }
        return false;
    }

    private static bool HasCall(
        IReadOnlyList<IlInstruction> il,
        string declaringType,
        string member
    )
    {
        return il.Any(i =>
            (i.OpCode == "call" || i.OpCode == "callvirt" || i.OpCode == "newobj")
            && i.TargetType == declaringType
            && i.TargetMember == member
        );
    }

    private static bool HasField(
        IReadOnlyList<IlInstruction> il,
        string declaringType,
        string member
    )
    {
        return il.Any(i =>
            (
                i.OpCode == "ldsfld"
                || i.OpCode == "ldfld"
                || i.OpCode == "stsfld"
                || i.OpCode == "stfld"
            )
            && i.TargetType == declaringType
            && i.TargetMember == member
        );
    }

    private static int IndexOfCall(
        IReadOnlyList<IlInstruction> il,
        string declaringType,
        string member
    )
    {
        return IndexOfCallAfter(il, 0, declaringType, member);
    }

    private static int IndexOfCallAfter(
        IReadOnlyList<IlInstruction> il,
        int startIndex,
        string declaringType,
        string member
    )
    {
        for (int i = Math.Max(0, startIndex); i < il.Count; i++)
        {
            if (
                (il[i].OpCode == "call" || il[i].OpCode == "callvirt")
                && il[i].TargetType == declaringType
                && il[i].TargetMember == member
            )
                return i;
        }
        return -1;
    }

    private static int IndexOfFieldRead(
        IReadOnlyList<IlInstruction> il,
        string declaringType,
        string member
    )
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (
                (il[i].OpCode == "ldfld" || il[i].OpCode == "ldsfld")
                && il[i].TargetType == declaringType
                && il[i].TargetMember == member
            )
                return i;
        }
        return -1;
    }

    private static int IndexOfFieldWrite(
        IReadOnlyList<IlInstruction> il,
        string declaringType,
        string member
    )
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (
                (il[i].OpCode == "stfld" || il[i].OpCode == "stsfld")
                && il[i].TargetType == declaringType
                && il[i].TargetMember == member
            )
                return i;
        }
        return -1;
    }
}
