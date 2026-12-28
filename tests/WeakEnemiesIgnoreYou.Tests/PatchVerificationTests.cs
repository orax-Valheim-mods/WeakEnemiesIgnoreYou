using System.Reflection;

namespace WeakEnemiesIgnoreYou.Tests;

/// <summary>
/// Confronts every Harmony patch of the mod DLL with the real game assembly
/// metadata: target types, method names, parameter names and parameter types,
/// the reflection field and method names used at runtime, and the IL call path
/// that leads from MonsterAI to OnDamaged and FindEnemy.
/// </summary>
internal static class PatchVerificationTests
{
    public static void Run(string gameAssemblyPath, string modDllPath)
    {
        Check.Group("game assembly surface", () => VerifyGameSurface(gameAssemblyPath));
        Check.Group(
            "patch metadata against game assembly",
            () => VerifyPatches(gameAssemblyPath, modDllPath)
        );
        Check.Group("hook code IL", () => VerifyHookBodies(modDllPath));
    }

    private static void VerifyGameSurface(string gameAssemblyPath)
    {
        using AssemblyMetadata game = new AssemblyMetadata(gameAssemblyPath);

        TypeData monster = game.GetType("MonsterAI");
        Check.Equal("MonsterAI derives from BaseAI", "BaseAI", monster.BaseType);
        Check.True(
            "MonsterAI does not hide BaseAI.FindEnemy",
            monster.Methods.All(m => m.Name != "FindEnemy")
        );

        // Target selection entry points.
        MethodData findEnemy = RequireMethod(game, "BaseAI", "FindEnemy", 0);
        Check.Equal("BaseAI.FindEnemy returns Character", "Character", findEnemy.ReturnType);
        Check.True(
            "BaseAI.m_character field exists",
            game.GetType("BaseAI").Fields.Any(f => f.Name == "m_character")
        );
        Check.True(
            "BaseAI.FindEnemy is protected instance",
            IsAccess(findEnemy, MethodAttributes.Family)
                && (findEnemy.Attributes & MethodAttributes.Static) == 0
        );

        MethodData updateTarget = RequireMethod(game, "MonsterAI", "UpdateTarget", 4);
        Check.Equal("MonsterAI.UpdateTarget returns void", "void", updateTarget.ReturnType);
        Check.True(
            "MonsterAI.UpdateTarget is private",
            IsAccess(updateTarget, MethodAttributes.Private)
        );
        Check.Equal(
            "MonsterAI.UpdateTarget parameter 1 name and type",
            "Humanoid humanoid",
            updateTarget.Parameters[0].Type + " " + updateTarget.Parameters[0].Name
        );
        Check.Equal(
            "MonsterAI.UpdateTarget parameter 2 name and type",
            "float dt",
            updateTarget.Parameters[1].Type + " " + updateTarget.Parameters[1].Name
        );
        Check.Equal(
            "MonsterAI.UpdateTarget parameter 3 name and type",
            "bool& canHearTarget",
            updateTarget.Parameters[2].Type + " " + updateTarget.Parameters[2].Name
        );
        Check.Equal(
            "MonsterAI.UpdateTarget parameter 4 name and type",
            "bool& canSeeTarget",
            updateTarget.Parameters[3].Type + " " + updateTarget.Parameters[3].Name
        );

        MethodData monsterOnDamaged = RequireMethod(game, "MonsterAI", "OnDamaged", 2);
        Check.Equal("MonsterAI.OnDamaged returns void", "void", monsterOnDamaged.ReturnType);
        Check.True(
            "MonsterAI.OnDamaged is protected override",
            IsAccess(monsterOnDamaged, MethodAttributes.Family) && IsOverride(monsterOnDamaged)
        );
        Check.Equal(
            "MonsterAI.OnDamaged parameter 1 name and type",
            "float damage",
            monsterOnDamaged.Parameters[0].Type + " " + monsterOnDamaged.Parameters[0].Name
        );
        Check.Equal(
            "MonsterAI.OnDamaged parameter 2 name and type",
            "Character attacker",
            monsterOnDamaged.Parameters[1].Type + " " + monsterOnDamaged.Parameters[1].Name
        );

        MethodData baseOnDamaged = RequireMethod(game, "BaseAI", "OnDamaged", 2);
        Check.True(
            "BaseAI.OnDamaged is protected virtual (new slot)",
            IsAccess(baseOnDamaged, MethodAttributes.Family)
                && (baseOnDamaged.Attributes & MethodAttributes.Virtual) != 0
                && (baseOnDamaged.Attributes & MethodAttributes.NewSlot) != 0
        );

        // Reflection targets used by EnemyFear.
        FieldData targetCreature = RequireField(game, "MonsterAI", "m_targetCreature");
        Check.Equal("MonsterAI.m_targetCreature type", "Character", targetCreature.Type);
        Check.True(
            "MonsterAI.m_targetCreature is private instance",
            (targetCreature.Attributes & FieldAttributes.FieldAccessMask) == FieldAttributes.Private
                && (targetCreature.Attributes & FieldAttributes.Static) == 0
        );
        FieldData targetStatic = RequireField(game, "MonsterAI", "m_targetStatic");
        Check.Equal("MonsterAI.m_targetStatic type", "StaticTarget", targetStatic.Type);
        foreach (
            string timerField in new[]
            {
                "m_timeSinceAttacking",
                "m_timeSinceSensedTargetCreature",
                "m_unableToAttackTargetTimer",
                "m_pauseTimer",
            }
        )
        {
            FieldData field = RequireField(game, "MonsterAI", timerField);
            Check.Equal($"MonsterAI.{timerField} type", "float", field.Type);
            Check.True(
                $"MonsterAI.{timerField} is private instance",
                (field.Attributes & FieldAttributes.FieldAccessMask) == FieldAttributes.Private
                    && (field.Attributes & FieldAttributes.Static) == 0
            );
        }
        FieldData timeSinceHurt = RequireField(game, "BaseAI", "m_timeSinceHurt");
        Check.Equal("BaseAI.m_timeSinceHurt type", "float", timeSinceHurt.Type);
        FieldData alerted = RequireField(game, "BaseAI", "m_alerted");
        Check.Equal("BaseAI.m_alerted type", "bool", alerted.Type);
        FieldData passiveAggressive = RequireField(game, "BaseAI", "m_passiveAggresive");
        Check.Equal("BaseAI.m_passiveAggresive type", "bool", passiveAggressive.Type);
        RequireField(game, "BaseAI", "m_aggravatable");

        MethodData baseSetAlerted = RequireMethod(game, "BaseAI", "SetAlerted", 1);
        Check.True(
            "BaseAI.SetAlerted(bool alert) exists and is protected virtual",
            baseSetAlerted.Parameters[0].Type == "bool"
                && baseSetAlerted.Parameters[0].Name == "alert"
                && IsAccess(baseSetAlerted, MethodAttributes.Family)
                && (baseSetAlerted.Attributes & MethodAttributes.Virtual) != 0
        );
        MethodData monsterSetAlerted = RequireMethod(game, "MonsterAI", "SetAlerted", 1);
        Check.True(
            "MonsterAI.SetAlerted overrides BaseAI.SetAlerted",
            IsOverride(monsterSetAlerted)
        );

        // Aggro, attack and tame handling inspected for the fear rule.
        foreach (
            string methodName in new[]
            {
                "Awake",
                "Start",
                "UpdateAI",
                "UpdateTarget",
                "OnDamaged",
                "SetTarget",
                "RPC_OnNearProjectileHit",
                "OnPrivateAreaAttacked",
                "SelectBestAttack",
                "DoAttack",
                "UpdateSleep",
                "MakeTame",
                "HuntPlayer",
                "SetAlerted",
                "GetTargetCreature",
            }
        )
        {
            Check.True(
                $"MonsterAI.{methodName} exists",
                monster.Methods.Any(m => m.Name == methodName)
            );
        }

        TypeData baseAi = game.GetType("BaseAI");
        foreach (
            string methodName in new[]
            {
                "FindEnemy",
                "IsEnemy",
                "CanSenseTarget",
                "SetAlerted",
                "OnDamaged",
                "HuntPlayer",
                "GetTargetCreature",
                "SetAggravated",
                "Alert",
            }
        )
        {
            Check.True(
                $"BaseAI.{methodName} exists",
                baseAi.Methods.Any(m => m.Name == methodName)
            );
        }
        Check.True(
            "BaseAI.IsEnemy(Character a, Character b) is static",
            baseAi.Methods.Any(m =>
                m.Name == "IsEnemy"
                && (m.Attributes & MethodAttributes.Static) != 0
                && m.Parameters.Count == 2
            )
        );
        FieldData tamableField = RequireField(game, "BaseAI", "m_tamable");
        Check.Equal("BaseAI.m_tamable type", "Tameable", tamableField.Type);

        TypeData character = game.GetType("Character");
        foreach (
            string methodName in new[]
            {
                "IsTamed",
                "SetTamed",
                "IsBoss",
                "InInterior",
                "GetLevel",
                "Damage",
                "RPC_Damage",
                "ApplyDamage"
            }
        )
        {
            Check.True(
                $"Character.{methodName} exists",
                character.Methods.Any(m => m.Name == methodName)
            );
        }
        Check.Equal(
            "Character.m_onDamaged type",
            "System.Action`2<float, Character>",
            RequireField(game, "Character", "m_onDamaged").Type
        );
        RequireField(game, "Character", "m_aiSkipTarget");

        TypeData location = game.GetType("Location");
        Check.True(
            "Location.GetLocation exists",
            location.Methods.Any(m => m.Name == "GetLocation")
        );
        FieldData locationHasInterior = RequireField(game, "Location", "m_hasInterior");
        Check.Equal("Location.m_hasInterior type", "bool", locationHasInterior.Type);

        TypeData humanoid = game.GetType("Humanoid");
        RequireMethod(game, "Humanoid", "GetInventory", 0);
        RequireMethod(game, "Humanoid", "GetCurrentWeapon", 0);
        RequireMethod(game, "Humanoid", "EquipItem", 2);
        RequireMethod(game, "Humanoid", "UnequipItem", 2);
        RequireMethod(game, "Humanoid", "PickupPrefab", 3);

        RequireMethod(game, "Player", "GetBodyArmor", 0);
        RequireField(game, "Player", "m_localPlayer");
        RequireField(game, "VisEquipment", "m_isPlayer");

        // Equipment item scoring surface.
        TypeData itemData = game.GetType("ItemDrop/ItemData");
        Check.True(
            "ItemData.GetArmor exists",
            itemData.Methods.Any(m => m.Name == "GetArmor" && m.Parameters.Count == 0)
        );
        Check.True(
            "ItemData.GetDamage exists",
            itemData.Methods.Any(m => m.Name == "GetDamage" && m.Parameters.Count == 0)
        );
        FieldData quality = RequireField(game, "ItemDrop/ItemData", "m_quality");
        FieldData worldLevel = RequireField(game, "ItemDrop/ItemData", "m_worldLevel");
        Check.Equal("ItemData.m_quality type", "int", quality.Type);
        Check.Equal("ItemData.m_worldLevel type", "int", worldLevel.Type);
        RequireField(game, "ItemDrop/ItemData", "m_shared");
        RequireField(game, "ItemDrop", "m_itemData");

        TypeData sharedData = game.GetType("ItemDrop/ItemData/SharedData");
        Check.True("SharedData.m_armor exists", sharedData.Fields.Any(f => f.Name == "m_armor"));
        Check.True(
            "SharedData.m_armorPerLevel exists",
            sharedData.Fields.Any(f => f.Name == "m_armorPerLevel")
        );
        Check.True(
            "SharedData.m_itemType exists",
            sharedData.Fields.Any(f => f.Name == "m_itemType")
        );
        Check.True(
            "SharedData.m_damages exists",
            sharedData.Fields.Any(f => f.Name == "m_damages")
        );
        Check.True(
            "SharedData.m_damagesPerLevel exists",
            sharedData.Fields.Any(f => f.Name == "m_damagesPerLevel")
        );

        TypeData itemType = game.GetType("ItemDrop/ItemData/ItemType");
        foreach (
            string enumName in new[]
            {
                "Helmet",
                "Chest",
                "Legs",
                "Shoulder",
                "OneHandedWeapon",
                "TwoHandedWeapon",
                "TwoHandedWeaponLeft",
                "Bow",
            }
        )
        {
            Check.True($"ItemType.{enumName} exists", itemType.Fields.Any(f => f.Name == enumName));
        }

        Check.True(
            "Inventory.GetEquippedItems exists",
            game.GetType("Inventory")
                .Methods.Any(m => m.Name == "GetEquippedItems" && m.Parameters.Count == 0)
        );
        RequireMethod(game, "Inventory", "GetAllItems", 0);
        RequireMethod(game, "Inventory", "GetHotbar", 1);
        var equippedItemsIl = game.DecodeIl("Inventory", "GetEquippedItems");
        Check.True(
            "Inventory.GetEquippedItems only returns items with m_equipped",
            equippedItemsIl.Any(i =>
                (i.OpCode == "ldfld" || i.OpCode == "ldflda")
                && i.TargetType == "ItemDrop/ItemData"
                && i.TargetMember == "m_equipped"
            )
        );

        // Remote player ZDO keys read for the equipment fallback.
        TypeData zdoVars = game.GetType("ZDOVars");
        foreach (
            string fieldName in new[]
            {
                "s_helmetItem",
                "s_chestItem",
                "s_legItem",
                "s_shoulderItem",
                "s_shoulderItemQuality",
                "s_rightItem",
                "s_rightItemQuality",
                "s_leftItem",
                "s_leftItemQuality",
            }
        )
        {
            Check.True($"ZDOVars.{fieldName} exists", zdoVars.Fields.Any(f => f.Name == fieldName));
        }
        RequireMethod(game, "ZDO", "GetInt", 2);
        Check.True(
            "ZDOVars.s_spawnPoint exists",
            zdoVars.Fields.Any(f => f.Name == "s_spawnPoint")
        );
        RequireMethod(game, "ZDO", "GetVec3", 2);
        RequireMethod(game, "ZNetView", "GetZDO", 0);
        RequireMethod(game, "ObjectDB", "GetItemPrefab", 1);
        RequireField(game, "ItemDrop/ItemData", "m_dropPrefab");
        RequireField(game, "ObjectDB", "m_recipes");
        RequireMethod(game, "ObjectDB", "GetRecipe", 1);
        RequireField(game, "Recipe", "m_item");
        RequireField(game, "Recipe", "m_resources");
        RequireField(game, "Piece/Requirement", "m_resItem");
        RequireField(game, "Piece/Requirement", "m_upgraderResource");
        RequireField(game, "ZoneSystem", "m_vegetation");
        RequireField(game, "ZoneSystem/ZoneVegetation", "m_prefab");
        RequireField(game, "ZoneSystem/ZoneVegetation", "m_enable");
        RequireField(game, "ZoneSystem/ZoneVegetation", "m_biome");
        RequireField(game, "SpawnSystemList", "m_spawners");
        RequireField(game, "SpawnSystem/SpawnData", "m_prefab");
        RequireField(game, "SpawnSystem/SpawnData", "m_enabled");
        RequireField(game, "SpawnSystem/SpawnData", "m_devDisabled");
        RequireField(game, "SpawnSystem/SpawnData", "m_biome");
        RequireField(game, "SpawnSystem/SpawnData", "m_requiredGlobalKey");
        RequireField(game, "SpawnSystem/SpawnData", "m_requiredPersistentEvent");
        RequireField(game, "Plant", "m_biome");
        RequireField(game, "Plant", "m_grownPrefabs");
        RequireField(game, "Beehive", "m_biome");
        RequireField(game, "Beehive", "m_honeyItem");
        RequireField(game, "CharacterDrop", "m_drops");
        RequireField(game, "CharacterDrop/Drop", "m_prefab");
        RequireField(game, "Pickable", "m_itemPrefab");
        RequireField(game, "Pickable", "m_extraDrops");
        RequireField(game, "Fish", "m_pickupItem");
        RequireField(game, "Fish", "m_extraDrops");
        RequireField(game, "TreeBase", "m_logPrefab");
        RequireField(game, "TreeBase", "m_dropWhenDestroyed");
        RequireField(game, "TreeLog", "m_dropWhenDestroyed");
        RequireField(game, "MineRock", "m_dropItems");
        RequireField(game, "MineRock5", "m_dropItems");
        RequireField(game, "Destructible", "m_spawnWhenDestroyed");
        RequireField(game, "DropOnDestroyed", "m_dropWhenDestroyed");
        RequireField(game, "Container", "m_defaultItems");
        RequireField(game, "DropTable", "m_drops");
        RequireField(game, "DropTable/DropData", "m_item");
        RequireField(game, "Smelter", "m_conversion");
        RequireField(game, "Smelter/ItemConversion", "m_from");
        RequireField(game, "Smelter/ItemConversion", "m_to");
        RequireField(game, "Fermenter", "m_conversion");
        RequireField(game, "Fermenter/ItemConversion", "m_from");
        RequireField(game, "Fermenter/ItemConversion", "m_to");
        RequireField(game, "CookingStation", "m_conversion");
        RequireField(game, "CookingStation/ItemConversion", "m_from");
        RequireField(game, "CookingStation/ItemConversion", "m_to");
        Check.True(
            "SharedData.m_name exists",
            game.GetType("ItemDrop/ItemData/SharedData").Fields.Any(f => f.Name == "m_name")
        );

        // Origin biome lookup from the ZDO spawn point and world generator.
        MethodData getBiome = RequireMethod(game, "WorldGenerator", "GetBiome", 1);
        Check.Equal(
            "WorldGenerator.GetBiome(Vector3) returns Heightmap.Biome",
            "Heightmap/Biome",
            getBiome.ReturnType
        );
        Check.True(
            "WorldGenerator.instance property exists",
            game.GetType("WorldGenerator")
                .Methods.Any(m => m.Name == "get_instance" && m.Parameters.Count == 0)
        );
        TypeData heightmapBiome = game.GetType("Heightmap/Biome");
        foreach (
            string biomeName in new[]
            {
                "None",
                "Meadows",
                "BlackForest",
                "Swamp",
                "Mountain",
                "Plains",
                "Mistlands",
                "AshLands",
                "DeepNorth",
                "Ocean",
            }
        )
        {
            Check.True(
                $"Heightmap.Biome.{biomeName} exists",
                heightmapBiome.Fields.Any(f => f.Name == biomeName)
            );
        }

        // IL: Character.ApplyDamage invokes the m_onDamaged delegate, and
        // MonsterAI.OnDamaged is the override bound to it in BaseAI.Awake.
        var applyDamageOps = game.FindReferenceOps("Character", "ApplyDamage");
        Check.True(
            "Character.ApplyDamage reads m_onDamaged",
            applyDamageOps.Any(op => op.Op == "field" && op.Member == "m_onDamaged")
        );

        var wakeOps = game.FindReferenceOps("BaseAI", "Awake");
        bool virtualOnDamaged = wakeOps.Any(op => op.Op == "ldvirtftn" && op.Member == "OnDamaged");
        bool directOnDamaged = wakeOps.Any(op => op.Op == "ldftn" && op.Member == "OnDamaged");
        Check.True(
            "BaseAI.Awake binds OnDamaged with ldvirtftn (virtual dispatch reaches MonsterAI.OnDamaged)",
            virtualOnDamaged && !directOnDamaged,
            $"virtual={virtualOnDamaged}, direct={directOnDamaged}"
        );
        Check.True(
            "BaseAI.Awake records the spawn position in ZDO spawnpoint",
            wakeOps.Any(op => op.Member == "s_spawnPoint")
                && wakeOps.Any(op => op.Member == "GetVec3")
                && wakeOps.Any(op => op.Member == "Set")
        );

        // IL: MonsterAI.Start equips a weapon so the enemy gear score reads
        // the equipped weapon, and MonsterAI.UpdateTarget calls BaseAI.FindEnemy.
        var startOps = game.FindReferenceOps("MonsterAI", "Start");
        Check.True(
            "MonsterAI.Start calls Humanoid.EquipBestWeapon",
            startOps.Any(op => op.Member == "EquipBestWeapon" && op.DeclaringType == "Humanoid")
        );
        var updateAIOps = game.FindReferenceOps("MonsterAI", "UpdateAI");
        Check.True(
            "MonsterAI.UpdateAI calls MonsterAI.UpdateTarget (clearing runs before any attack",
            updateAIOps.Any(op => op.Member == "UpdateTarget" && op.DeclaringType == "MonsterAI")
        );
        var updateTargetOps = game.FindReferenceOps("MonsterAI", "UpdateTarget", 4);
        Check.True(
            "MonsterAI.UpdateTarget calls BaseAI.FindEnemy",
            updateTargetOps.Any(op => op.Member == "FindEnemy" && op.DeclaringType == "BaseAI")
        );
        Check.True(
            "MonsterAI.UpdateTarget checks BaseAI.IsEnemy on its target",
            updateTargetOps.Any(op => op.Member == "IsEnemy" && op.DeclaringType == "BaseAI")
        );
        var setTargetOps = game.FindReferenceOps("MonsterAI", "SetTarget");
        Check.True(
            "MonsterAI.SetTarget writes m_targetCreature",
            setTargetOps.Any(op => op.Op == "field" && op.Member == "m_targetCreature")
        );
        var setTargetIl = game.DecodeIl("MonsterAI", "SetTarget", 1);
        int setTargetRead = -1;
        int setTargetWrite = -1;
        for (int i = 0; i < setTargetIl.Count; i++)
        {
            IlInstruction instruction = setTargetIl[i];
            if (
                instruction.TargetType != "MonsterAI"
                || instruction.TargetMember != "m_targetCreature"
            )
                continue;
            if (instruction.OpCode == "ldfld" && setTargetRead < 0)
                setTargetRead = i;
            else if (instruction.OpCode == "stfld" && setTargetWrite < 0)
                setTargetWrite = i;
        }
        Check.True(
            "MonsterAI.SetTarget only assigns m_targetCreature after checking it is null",
            setTargetRead >= 0 && setTargetWrite > setTargetRead
        );
        var projectileHitOps = game.FindReferenceOps("MonsterAI", "RPC_OnNearProjectileHit");
        Check.True(
            "MonsterAI.RPC_OnNearProjectileHit alerts and sets the attacker as target",
            projectileHitOps.Any(op => op.Member == "SetAlerted")
                && projectileHitOps.Any(op => op.Member == "SetTarget")
        );
        var makeTameOps = game.FindReferenceOps("MonsterAI", "MakeTame");
        Check.True(
            "MonsterAI.MakeTame clears the target and the alert state",
            makeTameOps.Any(op => op.Member == "m_targetCreature")
                && makeTameOps.Any(op => op.Member == "SetAlerted")
        );
        var monsterOnDamagedOps = game.FindReferenceOps("MonsterAI", "OnDamaged", 2);
        Check.True(
            "MonsterAI.OnDamaged calls SetAlerted",
            monsterOnDamagedOps.Any(op => op.Member == "SetAlerted")
        );
        Check.True(
            "MonsterAI.OnDamaged calls SetTarget",
            monsterOnDamagedOps.Any(op => op.Member == "SetTarget")
        );
        Check.True(
            "MonsterAI.OnDamaged calls base.OnDamaged",
            monsterOnDamagedOps.Any(op => op.Member == "OnDamaged" && op.DeclaringType == "BaseAI")
        );

        // IL: the score formulas used by GearRules match the game formulas.
        var getArmorIl = game.DecodeIl("ItemDrop/ItemData", "GetArmor", 2);
        Check.True(
            "ItemData.GetArmor(quality, worldLevel) uses base armor + quality steps",
            HasCall(getArmorIl, "UnityEngine.Mathf", "Max")
                && HasField(getArmorIl, "ItemDrop/ItemData/SharedData", "m_armor")
                && HasField(getArmorIl, "ItemDrop/ItemData/SharedData", "m_armorPerLevel")
        );
        var getDamageIl = game.DecodeIl("ItemDrop/ItemData", "GetDamage", 2);
        Check.True(
            "ItemData.GetDamage(quality, worldLevel) adds per-level damage",
            HasField(getDamageIl, "ItemDrop/ItemData/SharedData", "m_damages")
                && HasField(getDamageIl, "ItemDrop/ItemData/SharedData", "m_damagesPerLevel")
                && HasCall(getDamageIl, "HitData/DamageTypes", "Add")
        );
        var levelFactorIl = game.DecodeIl("Attack", "GetLevelDamageFactor");
        Check.True(
            "Attack.GetLevelDamageFactor is 1 + 0.5 * max(0, level - 1)",
            HasCall(levelFactorIl, "UnityEngine.Mathf", "Max")
                && levelFactorIl.Any(i => i.OpCode == "ldc.r4" && i.Operand == "0.5")
        );

        // IL: BaseAI.FindEnemy uses the same sensing rules as the mod prefix.
        var findEnemyIl = game.DecodeIl("BaseAI", "FindEnemy");
        Check.True(
            "BaseAI.FindEnemy scans Character.GetAllCharacters with IsEnemy, IsDead and CanSenseTarget",
            HasCall(findEnemyIl, "Character", "GetAllCharacters")
                && HasCall(findEnemyIl, "BaseAI", "IsEnemy")
                && HasCall(findEnemyIl, "Character", "IsDead")
                && HasCall(findEnemyIl, "BaseAI", "CanSenseTarget")
        );
        Check.True(
            "BaseAI.FindEnemy handles cinematic, skip-target, sleep and HuntPlayer fallback",
            HasCall(findEnemyIl, "CinematicsManager", "IsPlaying")
                && HasField(findEnemyIl, "Character", "m_aiSkipTarget")
                && HasCall(findEnemyIl, "BaseAI", "IsSleeping")
                && HasCall(findEnemyIl, "BaseAI", "HuntPlayer")
                && HasCall(findEnemyIl, "Player", "GetClosestPlayer")
                && HasCall(findEnemyIl, "Player", "InDebugFlyMode")
                && HasCall(findEnemyIl, "Character", "InGhostMode")
        );

        // IL: UpdateTarget writes m_targetCreature from FindEnemy, and UpdateAI
        // calls UpdateTarget before DoAttack.
        var updateTargetIl = game.DecodeIl("MonsterAI", "UpdateTarget", 4);
        Check.True(
            "MonsterAI.UpdateTarget stores the FindEnemy result in m_targetCreature",
            updateTargetIl.Any(i =>
                i.OpCode == "stfld"
                && i.TargetType == "MonsterAI"
                && i.TargetMember == "m_targetCreature"
            )
        );
        Check.True(
            "MonsterAI.UpdateTarget increments the attacking and sensed timers and gives up with SetAlerted(false) and a cleared target",
            HasField(updateTargetIl, "MonsterAI", "m_timeSinceAttacking")
                && HasField(updateTargetIl, "MonsterAI", "m_timeSinceSensedTargetCreature")
                && HasCall(updateTargetIl, "BaseAI", "SetAlerted")
                && updateTargetIl.Any(i =>
                    (i.OpCode == "stfld" || i.OpCode == "ldfld")
                    && i.TargetType == "MonsterAI"
                    && i.TargetMember == "m_targetCreature"
                )
        );
        var updateAiIl = game.DecodeIl("MonsterAI", "UpdateAI");
        int updateTargetIndex = IndexOfCall(updateAiIl, "MonsterAI", "UpdateTarget");
        int doAttackIndex = IndexOfCall(updateAiIl, "MonsterAI", "DoAttack");
        Check.True(
            "MonsterAI.UpdateAI calls UpdateTarget before DoAttack",
            updateTargetIndex >= 0 && doAttackIndex >= 0 && updateTargetIndex < doAttackIndex,
            $"UpdateTarget={updateTargetIndex}, DoAttack={doAttackIndex}"
        );
        int unreachableFleeIndex = IndexOfCall(updateAiIl, "BaseAI", "Flee");
        Check.True(
            "MonsterAI.UpdateAI checks the unreachable hurt target flee before DoAttack",
            unreachableFleeIndex >= 0
                && unreachableFleeIndex < doAttackIndex
                && HasField(updateAiIl, "MonsterAI", "m_fleeIfHurtWhenTargetCantBeReached")
                && HasField(updateAiIl, "MonsterAI", "m_timeSinceAttacking")
                && HasField(updateAiIl, "BaseAI", "m_timeSinceHurt")
        );
        Check.True(
            "MonsterAI.UpdateAI circle pause reads m_pauseTimer before DoAttack",
            updateAiIl.Any(i =>
                i.OpCode == "ldfld"
                && i.TargetType == "MonsterAI"
                && i.TargetMember == "m_pauseTimer"
            )
        );
        Check.True(
            "MonsterAI.UpdateAI attack path requires IsAlerted and calls DoAttack",
            HasCall(updateAiIl, "BaseAI", "IsAlerted")
                && HasCall(updateAiIl, "BaseAI", "IsLookingAt")
                && HasCall(updateAiIl, "MonsterAI", "DoAttack")
        );
        Check.True(
            "MonsterAI.UpdateAI rechecks the per-weapon attack cooldown on every attack",
            HasField(updateAiIl, "ItemDrop/ItemData", "m_lastAttackTime")
                && HasField(updateAiIl, "ItemDrop/ItemData/SharedData", "m_aiAttackInterval")
        );
        var attackStartIl = game.DecodeIl("Attack", "Start");
        Check.True(
            "Attack.Start rearms m_lastAttackTime on every attack",
            attackStartIl.Any(i =>
                i.OpCode == "stfld"
                && i.TargetType == "ItemDrop/ItemData"
                && i.TargetMember == "m_lastAttackTime"
            )
        );
        var doAttackIl = game.DecodeIl("MonsterAI", "DoAttack", 2);
        Check.True(
            "MonsterAI.DoAttack calls Character.StartAttack and resets m_timeSinceAttacking on success",
            HasCall(doAttackIl, "Character", "StartAttack")
                && doAttackIl.Any(i =>
                    i.OpCode == "stfld"
                    && i.TargetType == "MonsterAI"
                    && i.TargetMember == "m_timeSinceAttacking"
                )
        );
        var setAlertedIl = game.DecodeIl("BaseAI", "SetAlerted");
        Check.True(
            "BaseAI.SetAlerted writes m_alerted and the replicated alert flag",
            setAlertedIl.Any(i =>
                i.OpCode == "stfld" && i.TargetType == "BaseAI" && i.TargetMember == "m_alerted"
            )
        );
        var onDamagedIl = game.DecodeIl("MonsterAI", "OnDamaged", 2);
        int setAlertedIndex = IndexOfCall(onDamagedIl, "BaseAI", "SetAlerted");
        Check.True(
            "MonsterAI.OnDamaged alerts the enemy (SetAlerted(true)) and sets the attacker as target",
            setAlertedIndex > 0
                && onDamagedIl[setAlertedIndex - 1].IntValue == 1
                && IndexOfCall(onDamagedIl, "MonsterAI", "SetTarget") >= 0
        );
    }

    private static void VerifyPatches(string gameAssemblyPath, string modDllPath)
    {
        using AssemblyMetadata game = new AssemblyMetadata(gameAssemblyPath);
        using AssemblyMetadata mod = new AssemblyMetadata(modDllPath);

        IReadOnlyList<HarmonyPatchData> patches = mod.GetAllHarmonyPatches();
        string[] expected =
        {
            "BaseAI.FindEnemy",
            "Humanoid.EquipItem",
            "Humanoid.UnequipItem",
            "MonsterAI.DoAttack",
            "MonsterAI.OnDamaged",
            "MonsterAI.UpdateTarget",
            "Player.SetLocalPlayer",
        };
        string[] actual = patches
            .Select(p => $"{p.DeclaringType}.{p.MethodName}")
            .OrderBy(name => name)
            .ToArray();
        Check.Equal(
            "mod DLL declares exactly the seven expected HarmonyPatch targets",
            string.Join(", ", expected),
            string.Join(", ", actual)
        );

        foreach (HarmonyPatchData patch in patches)
        {
            VerifyPatch(game, mod, patch);
        }
    }

    private static void VerifyPatch(
        AssemblyMetadata game,
        AssemblyMetadata mod,
        HarmonyPatchData patch
    )
    {
        string label = $"{patch.DeclaringType}.{patch.MethodName}";
        Check.True(
            $"patch {patch.PatchType}: has a target type and method name",
            !string.IsNullOrEmpty(patch.DeclaringType) && !string.IsNullOrEmpty(patch.MethodName)
        );
        if (string.IsNullOrEmpty(patch.DeclaringType) || string.IsNullOrEmpty(patch.MethodName))
            return;

        Check.True(
            $"patch {label}: target type exists in game assembly",
            game.HasType(patch.DeclaringType)
        );
        if (!game.HasType(patch.DeclaringType))
            return;

        MethodData target = game.GetType(patch.DeclaringType)
            .Methods.FirstOrDefault(m => m.Name == patch.MethodName);
        Check.True($"patch {label}: target method exists", target != null);
        if (target == null)
            return;

        Check.True(
            $"patch {label}: target method is an instance method",
            (target.Attributes & MethodAttributes.Static) == 0
        );

        TypeData patchType = mod.GetType(patch.PatchType);
        List<MethodData> patchMethods = patchType
            .Methods.Where(m => m.Name == "Prefix" || m.Name == "Postfix")
            .ToList();
        Check.True($"patch {label}: has a Prefix or Postfix method", patchMethods.Count > 0);

        foreach (MethodData patchMethod in patchMethods)
        {
            string methodLabel = $"{patch.PatchType}.{patchMethod.Name}";
            foreach (ParameterData parameter in patchMethod.Parameters)
            {
                if (parameter.Name == "__instance")
                {
                    bool accepts =
                        parameter.Type == patch.DeclaringType
                        || IsBaseType(game, patch.DeclaringType, parameter.Type);
                    Check.True(
                        $"{methodLabel}: __instance type {parameter.Type} accepts {patch.DeclaringType}",
                        accepts
                    );
                }
                else if (parameter.Name == "__result")
                {
                    string type = StripByRef(parameter.Type);
                    Check.True(
                        $"{methodLabel}: __result type {type} matches return type {target.ReturnType}",
                        type == target.ReturnType && target.ReturnType != "void"
                    );
                }
                else
                {
                    ParameterData targetParameter = target.Parameters.FirstOrDefault(p =>
                        p.Name == parameter.Name
                    );
                    Check.True(
                        $"{methodLabel}: parameter '{parameter.Name}' exists in target {label}",
                        targetParameter != null,
                        "target parameters: "
                            + string.Join(", ", target.Parameters.Select(p => p.Name))
                    );
                    if (targetParameter != null)
                    {
                        Check.Equal(
                            $"{methodLabel}: parameter '{parameter.Name}' type matches target",
                            targetParameter.Type,
                            parameter.Type
                        );
                    }
                }
            }
        }
    }

    private static void VerifyHookBodies(string modDllPath)
    {
        using AssemblyMetadata mod = new AssemblyMetadata(modDllPath);
        const string FindEnemyPatch =
            "WeakEnemiesIgnoreYou.Patches/BaseAI_FindEnemy_SkipFearedPlayers";
        const string UpdateTargetPatch =
            "WeakEnemiesIgnoreYou.Patches/MonsterAI_UpdateTarget_DropFearedTarget";
        const string OnDamagedPatch =
            "WeakEnemiesIgnoreYou.Patches/MonsterAI_OnDamaged_Retaliation";
        const string DoAttackPatch =
            "WeakEnemiesIgnoreYou.Patches/MonsterAI_DoAttack_RetaliationLog";
        const string EquipItemPatch =
            "WeakEnemiesIgnoreYou.Patches/Humanoid_EquipItem_NotifyArmorChanged";
        const string UnequipItemPatch =
            "WeakEnemiesIgnoreYou.Patches/Humanoid_UnequipItem_NotifyArmorChanged";
        const string SetLocalPlayerPatch =
            "WeakEnemiesIgnoreYou.Patches/Player_SetLocalPlayer_RequestArmorRefresh";
        const string EnemyFearType = "WeakEnemiesIgnoreYou.EnemyFear";
        const string GearScoreType = "WeakEnemiesIgnoreYou.GearScore";
        const string FearRulesType = "WeakEnemiesIgnoreYou.FearRules";
        const string GearRulesType = "WeakEnemiesIgnoreYou.GearRules";
        const string FormulaRulesType = "WeakEnemiesIgnoreYou.FormulaRules";
        const string ArmorBiomeRulesType = "WeakEnemiesIgnoreYou.ArmorBiomeRules";
        const string ArmorBiomeScoreType = "WeakEnemiesIgnoreYou.ArmorBiomeScore";
        const string ItemCategoryAdapterType = "WeakEnemiesIgnoreYou.ItemCategoryAdapter";
        const string ScoringConfigType = "WeakEnemiesIgnoreYou.ScoringConfig";
        const string ScoringMethodsType = "WeakEnemiesIgnoreYou.ScoringMethods";
        const string ScoringMethodRulesType = "WeakEnemiesIgnoreYou.ScoringMethodRules";
        const string ScoringMethodType = "WeakEnemiesIgnoreYou.IScoringMethod";
        const string ArmorBiomeMethodType = "WeakEnemiesIgnoreYou.ArmorBiomeMethod";
        const string ScoreFormulaConfigType = "WeakEnemiesIgnoreYou.ScoreFormulaConfig";
        const string ArmorBiomeConfigType = "WeakEnemiesIgnoreYou.ArmorBiomeConfig";
        const string CrownRulesType = "WeakEnemiesIgnoreYou.CrownRules";
        const string CrownEquipmentType = "WeakEnemiesIgnoreYou.CrownEquipment";
        const string DiagnosticConfigType = "WeakEnemiesIgnoreYou.DiagnosticConfig";
        const string PluginType = "WeakEnemiesIgnoreYou.WeakEnemiesIgnoreYou";

        foreach (
            (string type, string method) in new[]
            {
                (FindEnemyPatch, "Prefix"),
                (UpdateTargetPatch, "Prefix"),
                (OnDamagedPatch, "Prefix"),
                (DoAttackPatch, "Postfix"),
                (EquipItemPatch, "Postfix"),
                (UnequipItemPatch, "Postfix"),
                (SetLocalPlayerPatch, "Postfix"),
            }
        )
        {
            MethodData patchMethod = mod.GetType(type).Methods.First(m => m.Name == method);
            Check.True(
                $"{type}.{method} is static",
                (patchMethod.Attributes & MethodAttributes.Static) != 0
            );
        }
        Check.Equal(
            "BaseAI.FindEnemy prefix returns bool",
            "bool",
            mod.GetType(FindEnemyPatch).Methods.First(m => m.Name == "Prefix").ReturnType
        );
        var equipPostfix = mod.DecodeIl(EquipItemPatch, "Postfix");
        var unequipPostfix = mod.DecodeIl(UnequipItemPatch, "Postfix");
        Check.True(
            "EquipItem and UnequipItem postfixes notify ArmorBiomeScore and never change targeting",
            HasCall(equipPostfix, ArmorBiomeScoreType, "NotifyLocalArmorChanged")
                && HasCall(unequipPostfix, ArmorBiomeScoreType, "NotifyLocalArmorChanged")
                && !HasCall(equipPostfix, EnemyFearType, "ClearTarget")
                && !HasCall(equipPostfix, EnemyFearType, "EnsureTarget")
                && !HasCall(unequipPostfix, EnemyFearType, "ClearTarget")
                && !HasCall(unequipPostfix, EnemyFearType, "EnsureTarget")
        );
        var setLocalPlayerPostfix = mod.DecodeIl(SetLocalPlayerPatch, "Postfix");
        Check.True(
            "Player.SetLocalPlayer postfix requests one armor refresh and never changes targeting",
            HasCall(setLocalPlayerPostfix, ArmorBiomeScoreType, "RequestLocalArmorRefresh")
                && !HasCall(setLocalPlayerPostfix, EnemyFearType, "ClearTarget")
                && !HasCall(setLocalPlayerPostfix, EnemyFearType, "EnsureTarget")
        );

        var findPrefix = mod.DecodeIl(FindEnemyPatch, "Prefix");
        Check.True(
            "FindEnemy prefix only filters MonsterAI",
            findPrefix.Any(i => i.OpCode == "isinst" && i.TargetType == "MonsterAI")
        );
        Check.True(
            "FindEnemy prefix checks Enabled and requires an uncrowned player",
            HasField(findPrefix, PluginType, "Enabled")
                && HasCall(findPrefix, EnemyFearType, "HasUncrownedPlayer")
        );
        var findPrefixCctor = mod.DecodeIl(FindEnemyPatch, ".cctor");
        var findPrefixInitialize = mod.DecodeIl(FindEnemyPatch, "Initialize");
        Check.True(
            "FindEnemy prefix reads the cached BaseAI.m_character field ref, initializes it at load and keeps GetComponent only as a null fallback",
            findPrefixCctor.Any(i =>
                i.TargetType == "HarmonyLib.AccessTools" && i.TargetMember == "FieldRefAccess"
            )
                && findPrefixCctor.Any(i => i.StringValue == "m_character")
                && HasField(findPrefixInitialize, FindEnemyPatch, "CharacterRef")
                && HasCall(findPrefixInitialize, "System.InvalidOperationException", ".ctor")
                && mod.GetType(FindEnemyPatch)
                    .Methods.Any(m =>
                        m.Name == "Initialize" && (m.Attributes & MethodAttributes.Static) != 0
                    )
                && findPrefix.Any(i =>
                    i.OpCode == "ldsfld"
                    && i.TargetType == FindEnemyPatch
                    && i.TargetMember == "CharacterRef"
                )
                && HasCall(findPrefix, "UnityEngine.Component", "GetComponent")
        );
        Check.True(
            "FindEnemy prefix delegates to the filtered FindEnemy",
            HasCall(findPrefix, FindEnemyPatch, "FindEnemy")
        );
        Check.True(
            "FindEnemy prefix lets vanilla run when the enemy can never fear anyone",
            HasCall(findPrefix, EnemyFearType, "CanEverFear")
        );

        var findEnemy = mod.DecodeIl(FindEnemyPatch, "FindEnemy");
        Check.True(
            "filtered FindEnemy scans Character.GetAllCharacters",
            HasCall(findEnemy, "Character", "GetAllCharacters")
        );
        Check.True(
            "filtered FindEnemy keeps vanilla IsEnemy/IsDead/Cinematics/skip-target checks",
            HasCall(findEnemy, "BaseAI", "IsEnemy")
                && HasCall(findEnemy, "Character", "IsDead")
                && HasCall(findEnemy, "CinematicsManager", "IsPlaying")
                && HasField(findEnemy, "Character", "m_aiSkipTarget")
        );
        Check.True(
            "filtered FindEnemy skips feared players via EnemyFear.IsFeared",
            HasCall(findEnemy, EnemyFearType, "IsFeared")
        );
        Check.True(
            "filtered FindEnemy keeps CanSenseTarget and HuntPlayer fallback",
            HasCall(findEnemy, "BaseAI", "CanSenseTarget")
                && HasCall(findEnemy, "BaseAI", "HuntPlayer")
                && HasCall(findEnemy, "Player", "GetClosestPlayer")
        );
        Check.True(
            "filtered FindEnemy searches another non-feared player when HuntPlayer applies",
            HasCall(findEnemy, FindEnemyPatch, "FindClosestNonFearedPlayer")
        );
        var findClosest = mod.DecodeIl(FindEnemyPatch, "FindClosestNonFearedPlayer");
        Check.True(
            "FindClosestNonFearedPlayer scans Player.GetAllPlayers and skips dead/fly/ghost/feared players",
            HasCall(findClosest, "Player", "GetAllPlayers")
                && HasCall(findClosest, "Character", "IsDead")
                && HasCall(findClosest, "Player", "InDebugFlyMode")
                && HasCall(findClosest, "Character", "InGhostMode")
                && HasCall(findClosest, EnemyFearType, "IsFeared")
        );

        var updatePrefix = mod.DecodeIl(UpdateTargetPatch, "Prefix");
        Check.True(
            "UpdateTarget prefix checks Enabled",
            HasField(updatePrefix, PluginType, "Enabled")
        );
        Check.True(
            "UpdateTarget prefix reads the current target and ignores crown wearers",
            HasCall(updatePrefix, EnemyFearType, "GetTarget")
                && HasCall(updatePrefix, EnemyFearType, "IsActiveFor")
        );
        Check.True(
            "UpdateTarget prefix tests fear with EnemyFear.IsFeared",
            HasCall(updatePrefix, EnemyFearType, "IsFeared")
        );
        Check.True(
            "UpdateTarget prefix clears the feared target",
            HasCall(updatePrefix, EnemyFearType, "ClearTarget")
        );
        Check.True(
            "UpdateTarget prefix calms the enemy unless HuntPlayer applies",
            HasCall(updatePrefix, "BaseAI", "HuntPlayer")
                && HasCall(updatePrefix, EnemyFearType, "CalmDown")
        );
        Check.True(
            "UpdateTarget patch has no postfix that would restore alert or combat timers every frame",
            mod.GetType(UpdateTargetPatch).Methods.All(m => m.Name != "Postfix")
        );

        var damagedPrefix = mod.DecodeIl(OnDamagedPatch, "Prefix");
        Check.True(
            "OnDamaged prefix only reacts to Player attackers",
            damagedPrefix.Any(i => i.OpCode == "isinst" && i.TargetType == "Player")
        );
        Check.True(
            "OnDamaged prefix checks Enabled, ignores crown wearers and has no retaliation setting",
            HasField(damagedPrefix, PluginType, "Enabled")
                && HasCall(damagedPrefix, EnemyFearType, "IsActiveFor")
                && !HasField(damagedPrefix, PluginType, "RetaliateWhenAttacked")
        );
        Check.True(
            "OnDamaged prefix records retaliation for any living wild hostile enemy without a gear comparison and makes the attacker the target once",
            HasCall(damagedPrefix, "Character", "IsDead")
                && HasCall(damagedPrefix, "Character", "IsTamed")
                && HasCall(damagedPrefix, "BaseAI", "IsEnemy")
                && HasCall(damagedPrefix, EnemyFearType, "RecordRetaliation")
                && HasCall(damagedPrefix, EnemyFearType, "EnsureTarget")
                && !HasCall(damagedPrefix, EnemyFearType, "ShouldFear")
                && !HasCall(damagedPrefix, EnemyFearType, "MaintainRetaliation")
        );
        Check.True(
            "OnDamaged patch has no postfix that would repeat work or restore alert and combat timers",
            mod.GetType(OnDamagedPatch).Methods.All(m => m.Name != "Postfix")
        );

        var doAttackPostfix = mod.DecodeIl(DoAttackPatch, "Postfix");
        Check.True(
            "DoAttack postfix checks Enabled, ignores crown wearers and only logs Player targets",
            HasField(doAttackPostfix, PluginType, "Enabled")
                && HasCall(doAttackPostfix, EnemyFearType, "IsActiveFor")
                && !HasField(doAttackPostfix, PluginType, "RetaliateWhenAttacked")
                && doAttackPostfix.Any(i => i.OpCode == "isinst" && i.TargetType == "Player")
                && HasCall(doAttackPostfix, EnemyFearType, "LogRetaliationAttack")
        );

        var shouldFear = mod.DecodeIl(EnemyFearType, "ShouldFear");
        Check.True(
            "EnemyFear.ShouldFear builds the input through ReadInput and delegates to FearRules.ShouldFear",
            HasCall(shouldFear, EnemyFearType, "ReadInput")
                && HasCall(shouldFear, FearRulesType, "ShouldFear")
        );
        var isFeared = mod.DecodeIl(EnemyFearType, "IsFeared");
        Check.True(
            "EnemyFear.IsFeared delegates to FearRules.IsFeared",
            HasCall(isFeared, FearRulesType, "IsFeared")
        );
        var isActiveFor = mod.DecodeIl(EnemyFearType, "IsActiveFor");
        Check.True(
            "EnemyFear.IsActiveFor requires Enabled and no equipped crown",
            HasField(isActiveFor, PluginType, "Enabled")
                && HasCall(isActiveFor, CrownEquipmentType, "IsEquipped")
        );
        var hasUncrownedPlayer = mod.DecodeIl(EnemyFearType, "HasUncrownedPlayer");
        Check.True(
            "EnemyFear.HasUncrownedPlayer scans the loaded players with the crown check and compares the cached player list",
            HasCall(hasUncrownedPlayer, "Player", "GetAllPlayers")
                && HasCall(hasUncrownedPlayer, CrownEquipmentType, "IsEquipped")
                && HasCall(hasUncrownedPlayer, EnemyFearType, "SameUncrownedPlayers")
                && HasCall(hasUncrownedPlayer, ScoringConfigType, "GetCacheDuration")
                && HasField(hasUncrownedPlayer, EnemyFearType, "_hasUncrownedPlayerCache")
        );
        var buildInput = mod.DecodeIl(EnemyFearType, "BuildInput", 5);
        Check.True(
            "BuildInput reads ExcludeBosses and ExcludeDungeons without a retaliation setting and takes Enabled and the crown state from the TargetGate",
            HasField(buildInput, PluginType, "ExcludeBosses")
                && HasField(buildInput, PluginType, "ExcludeDungeons")
                && !HasField(buildInput, PluginType, "Enabled")
                && !HasCall(buildInput, CrownEquipmentType, "IsEquipped")
                && HasCall(buildInput, EnemyFearType + "/TargetGate", "get_Enabled")
                && HasCall(buildInput, EnemyFearType + "/TargetGate", "get_Crown")
                && !HasField(buildInput, PluginType, "RetaliateWhenAttacked")
        );
        Check.True(
            "BuildInput reads dead, tamed, boss and hostility state and takes the precomputed dungeon state",
            HasCall(buildInput, "Character", "IsDead")
                && HasCall(buildInput, "Character", "IsTamed")
                && HasCall(buildInput, "Character", "IsBoss")
                && !HasCall(buildInput, EnemyFearType, "IsInDungeon")
                && !HasCall(buildInput, "Character", "InInterior")
                && HasCall(buildInput, "BaseAI", "IsEnemy")
                && HasField(buildInput, FearRulesType + "/Input", "ExcludeDungeons")
                && HasField(buildInput, FearRulesType + "/Input", "SelfInDungeon")
        );
        var beginSearch = mod.DecodeIl(EnemyFearType, "BeginSearch");
        Check.True(
            "BeginSearch runs the dungeon lookup only when ExcludeDungeons is enabled and uses the per-enemy cache",
            HasField(beginSearch, PluginType, "ExcludeDungeons")
                && HasCall(beginSearch, EnemyFearType, "IsInDungeonCached")
        );
        var isInDungeonCached = mod.DecodeIl(EnemyFearType, "IsInDungeonCached");
        Check.True(
            "IsInDungeonCached caches the dungeon state per enemy with Time.time and a bounded delay",
            HasCall(isInDungeonCached, EnemyFearType, "IsInDungeon")
                && HasField(isInDungeonCached, EnemyFearType, "DungeonCaches")
                && HasField(isInDungeonCached, EnemyFearType + "/DungeonCache", "InDungeon")
                && HasField(isInDungeonCached, EnemyFearType + "/DungeonCache", "Time")
                && HasCall(isInDungeonCached, "UnityEngine.Time", "get_time")
        );
        var isInDungeon = mod.DecodeIl(EnemyFearType, "IsInDungeon");
        Check.True(
            "EnemyFear.IsInDungeon requires the interior layer and a Location with m_hasInterior",
            HasCall(isInDungeon, "Character", "InInterior")
                && HasCall(isInDungeon, "Location", "GetLocation")
                && HasField(isInDungeon, "Location", "m_hasInterior")
                && !HasField(isInDungeon, "Location", "m_generator")
        );
        var readGate = mod.DecodeIl(EnemyFearType, "ReadGate");
        Check.True(
            "EnemyFear.ReadGate reads Enabled and the crown state once into a TargetGate",
            readGate.Count(i =>
                i.OpCode == "ldsfld" && i.TargetType == PluginType && i.TargetMember == "Enabled"
            ) == 1
                && readGate.Count(i =>
                    (i.OpCode == "call" || i.OpCode == "callvirt")
                    && i.TargetType == CrownEquipmentType
                    && i.TargetMember == "IsEquipped"
                ) == 1
                && readGate.Any(i =>
                    i.OpCode == "newobj" && i.TargetType == EnemyFearType + "/TargetGate"
                )
        );
        var readInput = mod.DecodeIl(EnemyFearType, "ReadInput");
        Check.True(
            "EnemyFear.ReadInput reads the gate through ReadGate, starts the search and calls BuildInput",
            HasCall(readInput, EnemyFearType, "ReadGate")
                && HasCall(readInput, EnemyFearType, "BeginSearch")
                && HasCall(readInput, EnemyFearType, "BuildInput")
        );
        Check.True(
            "EnemyFear.IsFeared builds the input through ReadInput without reading the gate again",
            HasCall(isFeared, EnemyFearType, "ReadInput")
                && !HasCall(isFeared, EnemyFearType, "ReadGate")
                && !HasCall(isFeared, EnemyFearType, "IsRetaliating")
                && !HasCall(isFeared, EnemyFearType, "IsActiveFor")
        );
        Check.True(
            "BuildInput reads retaliation state and the selected scoring method evaluation only after the cheap gates",
            HasCall(buildInput, EnemyFearType, "IsRetaliatingCore")
                && HasCall(buildInput, EnemyFearType, "ShouldEvaluateScores")
                && HasCall(buildInput, ScoringConfigType, "ResolveCurrentMethod")
                && HasCall(buildInput, ScoringMethodType, "Evaluate")
                && HasField(buildInput, FearRulesType + "/Input", "PlayerStronger")
                && HasField(buildInput, FearRulesType + "/Input", "ScoringFailureReason")
                && !HasCall(buildInput, GearScoreType, "Get")
                && !HasCall(buildInput, ArmorBiomeScoreType, "GetPlayerRank")
        );
        var shouldEvaluateScores = mod.DecodeIl(EnemyFearType, "ShouldEvaluateScores");
        Check.True(
            "ShouldEvaluateScores keeps the full evaluation when DetailedLogs is on and otherwise requires the cheap gates",
            HasCall(shouldEvaluateScores, DiagnosticConfigType, "get_DetailedLogs")
                && HasCall(shouldEvaluateScores, FearRulesType, "PassesCheapGates")
        );
        Check.True(
            "BuildInput marks a player wearing HelmetCrownofValheim as crown-protected",
            HasCall(readGate, CrownEquipmentType, "IsEquipped")
                && HasField(buildInput, FearRulesType + "/Input", "TargetWearsCrown")
        );
        Check.True(
            "EnemyFear provides the target-bound retaliation methods and removed the timer loop helpers",
            new[]
            {
                "RecordRetaliation",
                "LogRetaliationAttack",
                "IsRetaliating",
                "EnsureTarget",
            }.All(name => mod.GetType(EnemyFearType).Methods.Any(m => m.Name == name))
                && new[]
                {
                    "IsRetaliationAttacker",
                    "MaintainRetaliation",
                    "GetRetaliatingAttacker",
                    "ResetCombatTimers",
                }.All(name => mod.GetType(EnemyFearType).Methods.All(m => m.Name != name))
        );
        var logRetaliationAttack = mod.DecodeIl(EnemyFearType, "LogRetaliationAttack");
        Check.True(
            "LogRetaliationAttack checks the active retaliation and logs every successful attack with a count from the last hit",
            HasCall(logRetaliationAttack, EnemyFearType, "IsRetaliating")
                && logRetaliationAttack.Any(i =>
                    i.OpCode == "ldfld"
                    && i.TargetType == EnemyFearType + "/Retaliation"
                    && i.TargetMember == "AttackCount"
                )
                && logRetaliationAttack.Any(i =>
                    i.OpCode == "stfld"
                    && i.TargetType == EnemyFearType + "/Retaliation"
                    && i.TargetMember == "AttackCount"
                )
                && logRetaliationAttack.Any(i =>
                    i.OpCode == "ldfld"
                    && i.TargetType == EnemyFearType + "/Retaliation"
                    && i.TargetMember == "LastHitTime"
                )
                && !HasField(logRetaliationAttack, EnemyFearType + "/Retaliation", "Time")
                && HasCall(logRetaliationAttack, "BepInEx.Logging.ManualLogSource", "LogInfo")
        );
        var getOriginBiome = mod.DecodeIl(EnemyFearType, "GetOriginBiome");
        Check.True(
            "EnemyFear.GetOriginBiome reads the ZDO spawn point, asks WorldGenerator.GetBiome and resolves the live biome name",
            HasCall(getOriginBiome, "ZNetView", "GetZDO")
                && HasField(getOriginBiome, "ZDOVars", "s_spawnPoint")
                && HasCall(getOriginBiome, "ZDO", "GetVec3")
                && HasCall(getOriginBiome, "ZDO", "IsValid")
                && HasCall(getOriginBiome, "WorldGenerator", "get_instance")
                && HasCall(getOriginBiome, "WorldGenerator", "GetBiome")
                && HasCall(getOriginBiome, "WeakEnemiesIgnoreYou.BiomeCatalog", "GetBiomeName")
                && getOriginBiome.Any(i => i.StringValue == "Unknown")
        );
        var cctor = mod.DecodeIl(EnemyFearType, ".cctor");
        Check.True(
            "EnemyFear caches only target, static target, SetAlerted and SetTarget, never vanilla combat timers",
            cctor.Count(i =>
                (i.OpCode == "call" || i.OpCode == "callvirt")
                && i.TargetType == "HarmonyLib.AccessTools"
                && i.TargetMember == "FieldRefAccess"
            ) == 2
                && cctor.Count(i =>
                    (i.OpCode == "call" || i.OpCode == "callvirt")
                    && i.TargetType == "HarmonyLib.AccessTools"
                    && i.TargetMember == "Method"
                ) == 2
                && cctor.Any(i => i.StringValue == "m_targetCreature")
                && cctor.Any(i => i.StringValue == "m_targetStatic")
                && !cctor.Any(i => i.StringValue == "m_timeSinceAttacking")
                && !cctor.Any(i => i.StringValue == "m_timeSinceSensedTargetCreature")
                && !cctor.Any(i => i.StringValue == "m_unableToAttackTargetTimer")
                && !cctor.Any(i => i.StringValue == "m_pauseTimer")
                && cctor.Any(i => i.StringValue == "SetAlerted")
                && cctor.Any(i => i.StringValue == "SetTarget")
        );
        var calmDown = mod.DecodeIl(EnemyFearType, "CalmDown");
        Check.True(
            "CalmDown checks IsAlerted and invokes SetAlerted(false) without touching combat timers",
            !HasCall(calmDown, EnemyFearType, "ResetCombatTimers")
                && HasCall(calmDown, "BaseAI", "IsAlerted")
                && HasCall(calmDown, "System.Reflection.MethodBase", "Invoke")
        );
        var ensureTarget = mod.DecodeIl(EnemyFearType, "EnsureTarget");
        Check.True(
            "EnsureTarget replaces any other target through MonsterAI.SetTarget",
            HasCall(ensureTarget, EnemyFearType, "GetTarget")
                && HasCall(ensureTarget, EnemyFearType, "ClearTarget")
                && HasCall(ensureTarget, "System.Reflection.MethodBase", "Invoke")
        );
        var isRetaliating = mod.DecodeIl(EnemyFearType, "IsRetaliating");
        var isRetaliatingCore = mod.DecodeIl(EnemyFearType, "IsRetaliatingCore");
        Check.True(
            "IsRetaliating requires an active attacker, then the core check requires the recorded attacker and the current enemy target",
            HasCall(isRetaliating, EnemyFearType, "IsActiveFor")
                && HasCall(isRetaliating, EnemyFearType, "IsRetaliatingCore")
                && HasField(isRetaliatingCore, EnemyFearType + "/Retaliation", "Attacker")
                && HasCall(isRetaliatingCore, EnemyFearType, "GetTarget")
                && !HasField(isRetaliatingCore, EnemyFearType + "/Retaliation", "Time")
                && !HasCall(isRetaliatingCore, FearRulesType, "IsWithinRetaliationWindow")
        );
        var recordRetaliation = mod.DecodeIl(EnemyFearType, "RecordRetaliation");
        Check.True(
            "RecordRetaliation ignores crown wearers and stores the attacker and last hit time, resets the attack count on a new retaliation and logs without a timer",
            HasCall(recordRetaliation, EnemyFearType, "IsActiveFor")
                && HasCall(recordRetaliation, EnemyFearType, "IsRetaliating")
                && HasField(recordRetaliation, EnemyFearType + "/Retaliation", "Attacker")
                && HasField(recordRetaliation, EnemyFearType + "/Retaliation", "LastHitTime")
                && HasField(recordRetaliation, EnemyFearType + "/Retaliation", "AttackCount")
                && HasCall(recordRetaliation, "UnityEngine.Time", "get_time")
                && !HasCall(recordRetaliation, EnemyFearType, "ResetCombatTimers")
                && recordRetaliation.Any(i =>
                    i.StringValue != null && i.StringValue.Contains("will retaliate against")
                )
                && !recordRetaliation.Any(i =>
                    i.StringValue != null && i.StringValue.Contains("30 seconds")
                )
        );
        Check.True(
            "FearRules has no remaining retaliation duration or window helper",
            !mod.GetType(FearRulesType).Fields.Any(f => f.Name == "RetaliationDuration")
                && mod.GetType(FearRulesType)
                    .Methods.All(m => m.Name != "IsWithinRetaliationWindow")
        );
        Check.True(
            "Both enemy log lines include the origin biome through EnemyFear.GetOriginBiome",
            HasCall(recordRetaliation, EnemyFearType, "GetOriginBiome")
                && HasCall(logRetaliationAttack, EnemyFearType, "GetOriginBiome")
        );
        var initialize = mod.DecodeIl(EnemyFearType, "Initialize");
        Check.True(
            "Initialize requires the cached SetAlerted and SetTarget methods",
            HasField(initialize, EnemyFearType, "SetAlertedMethod")
                && HasField(initialize, EnemyFearType, "SetTargetMethod")
        );

        var fearShould = mod.DecodeIl(FearRulesType, "ShouldFear");
        var fearCheapGates = mod.DecodeIl(FearRulesType, "PassesCheapGates");
        Check.True(
            "FearRules.ShouldFear runs the cheap gates before the scoring result",
            HasCall(fearShould, FearRulesType, "PassesCheapGates")
                && HasField(fearShould, FearRulesType + "/Input", "PlayerStronger")
        );
        Check.True(
            "FearRules.PassesCheapGates checks Enabled, dead/tamed, player target, boss and dungeon exclusion and hostility",
            new[]
            {
                "Enabled",
                "SelfDead",
                "SelfTamed",
                "TargetIsPlayer",
                "TargetDead",
                "ExcludeBosses",
                "SelfIsBoss",
                "ExcludeDungeons",
                "SelfInDungeon",
                "HostileToTarget",
                "TargetWearsCrown",
            }.All(name => HasField(fearCheapGates, FearRulesType + "/Input", name))
        );
        Check.True(
            "FearRules.PassesCheapGates disables fear when the player wears HelmetCrownofValheim",
            HasField(fearCheapGates, FearRulesType + "/Input", "TargetWearsCrown")
        );
        Check.True(
            "FearRules.ShouldFear delegates the method comparison to the scoring evaluation",
            HasField(fearShould, FearRulesType + "/Input", "PlayerStronger")
                && !HasCall(fearShould, GearRulesType, "IsStronger")
                && !HasCall(fearShould, ArmorBiomeRulesType, "IsStronger")
                && !HasField(fearShould, FearRulesType + "/Input", "ArmorBiomeMethod")
        );
        var fearReason = mod.DecodeIl(FearRulesType, "GetReason");
        Check.True(
            "FearRules.GetReason reports the scoring evaluation failure reason",
            HasField(fearReason, FearRulesType + "/Input", "ScoringFailureReason")
                && !HasField(fearReason, FearRulesType + "/Input", "PlayerScore")
        );
        var resolveMethod = mod.DecodeIl(ScoringMethodsType, "Resolve");
        Check.True(
            "ScoringMethods.Resolve matches any registered method name and falls back to ArmorBiome",
            HasField(resolveMethod, ScoringMethodsType, "All")
                && HasCall(resolveMethod, ScoringMethodRulesType, "NameMatches")
                && HasField(resolveMethod, ArmorBiomeMethodType, "Instance")
        );
        var fearIsFeared = mod.DecodeIl(FearRulesType, "IsFeared");
        Check.True(
            "FearRules.IsFeared applies the retaliation exception without a retaliation setting",
            HasCall(fearIsFeared, FearRulesType, "ShouldFear")
                && HasField(fearIsFeared, FearRulesType + "/Input", "IsRetaliating")
                && !HasField(fearIsFeared, FearRulesType + "/Input", "RetaliateWhenAttacked")
        );
        var isStronger = mod.DecodeIl(GearRulesType, "IsStronger");
        Check.True(
            "GearRules.IsStronger uses strict greater-than (cgt)",
            isStronger.Any(i => i.OpCode == "cgt")
        );

        var compute = mod.DecodeIl(GearScoreType, "Compute");
        Check.True(
            "GearScore.Compute uses ZDO fallback for remote players",
            compute.Any(i => i.OpCode == "isinst" && i.TargetType == "Player")
                && HasCall(compute, GearScoreType, "ComputeFromZdo")
                && HasField(compute, "Player", "m_localPlayer")
        );
        Check.True(
            "GearScore.Compute collects the placeholder inputs and evaluates the score",
            HasCall(compute, GearScoreType, "CollectInputs")
                && HasCall(compute, GearScoreType, "EvaluateScore")
        );
        var collectInputs = mod.DecodeIl(GearScoreType, "CollectInputs");
        var accumulateArmor = mod.DecodeIl(GearScoreType, "AccumulateArmor");
        var accumulateWeapon = mod.DecodeIl(GearScoreType, "AccumulateWeapon");
        Check.True(
            "GearScore.CollectInputs reads the internal inventory item list once for equipped player armor, equipped or hotbar weapons, all carried enemy items, enemy weapon and level",
            HasCall(collectInputs, "Humanoid", "GetInventory")
                && HasCall(collectInputs, "Inventory", "GetAllItems")
                && !HasCall(collectInputs, "Inventory", "GetEquippedItems")
                && !HasCall(collectInputs, "Inventory", "GetHotbar")
                && HasField(collectInputs, "ItemDrop/ItemData", "m_equipped")
                && collectInputs.Any(i => i.TargetMember == "m_gridPos")
                && HasCall(collectInputs, "Humanoid", "GetCurrentWeapon")
                && HasCall(collectInputs, "Character", "GetLevel")
                && HasCall(collectInputs, "Character", "GetMaxHealth")
                && HasCall(collectInputs, "Character", "GetMaxStamina")
                && HasCall(collectInputs, "Character", "GetMaxEitr")
                && HasCall(collectInputs, GearScoreType, "AccumulateArmor")
                && HasCall(collectInputs, GearScoreType, "AccumulateWeapon")
                && HasCall(collectInputs, GearScoreType, "IsWeapon")
        );
        Check.True(
            "GearScore.AccumulateArmor and AccumulateWeapon read armor and damage",
            HasCall(accumulateArmor, "ItemDrop/ItemData", "GetArmor")
                && HasCall(accumulateWeapon, "ItemDrop/ItemData", "GetDamage")
                && HasCall(accumulateWeapon, "HitData/DamageTypes", "GetTotalDamage")
        );
        var getScoreInputs = mod.DecodeIl(GearScoreType, "GetScoreInputs");
        Check.True(
            "GearScore.GetScoreInputs reuses CollectInputs for the scorevalues command",
            HasCall(getScoreInputs, GearScoreType, "CollectInputs")
        );
        var computeZdo = mod.DecodeIl(GearScoreType, "ComputeFromZdo");
        Check.True(
            "GearScore.ComputeFromZdo reads all replicated equipment keys",
            new[]
            {
                "s_helmetItem",
                "s_chestItem",
                "s_legItem",
                "s_shoulderItem",
                "s_shoulderItemQuality",
                "s_rightItem",
                "s_rightItemQuality",
                "s_leftItem",
                "s_leftItemQuality",
            }.All(name => HasField(computeZdo, "ZDOVars", name))
        );
        Check.True(
            "GearScore.ComputeFromZdo reads ZDO ints, applies ZDO quality rules and uses the player score formula",
            HasCall(computeZdo, "ZDO", "GetInt")
                && HasCall(computeZdo, GearRulesType, "GetZdoQuality")
                && HasCall(computeZdo, GearScoreType, "AddZdoItem")
                && HasCall(computeZdo, "ZNetView", "GetZDO")
                && HasCall(computeZdo, "ZDO", "IsValid")
                && HasCall(computeZdo, GearScoreType, "EvaluateScore")
        );
        var evaluateScore = mod.DecodeIl(GearScoreType, "EvaluateScore");
        Check.True(
            "GearScore.EvaluateScore evaluates the slot, logs the runtime fallback warning and uses GearRules.ComputeScore as last resort",
            HasCall(evaluateScore, GearScoreType, "ReloadFormula")
                && HasCall(evaluateScore, "WeakEnemiesIgnoreYou.FormulaSlot", "Evaluate")
                && HasCall(evaluateScore, "BepInEx.Logging.ManualLogSource", "LogWarning")
                && HasCall(evaluateScore, GearRulesType, "ComputeScore")
        );
        var reloadFormula = mod.DecodeIl(GearScoreType, "ReloadFormula");
        Check.True(
            "GearScore.ReloadFormula reads ScoreFormula and EnemyScoreFormula, reloads both formula slots and clears cached scores",
            HasCall(reloadFormula, ScoreFormulaConfigType, "get_Entry")
                && HasCall(reloadFormula, ScoreFormulaConfigType, "get_EnemyEntry")
                && HasCall(reloadFormula, GearScoreType, "ReloadSlot")
                && HasField(reloadFormula, GearScoreType, "PlayerFormula")
                && HasField(reloadFormula, GearScoreType, "EnemyFormula")
                && HasField(reloadFormula, GearScoreType, "Cache")
        );
        var reloadSlot = mod.DecodeIl(GearScoreType, "ReloadSlot");
        Check.True(
            "GearScore.ReloadSlot reloads the slot and logs invalid formulas",
            HasCall(reloadSlot, "WeakEnemiesIgnoreYou.FormulaSlot", "Reload")
                && HasCall(reloadSlot, "BepInEx.Logging.ManualLogSource", "LogWarning")
        );
        var addZdoItem = mod.DecodeIl(GearScoreType, "AddZdoItem");
        Check.True(
            "GearScore.AddZdoItem resolves item prefabs and applies armor/damage formulas",
            HasCall(addZdoItem, "ObjectDB", "GetItemPrefab")
                && HasCall(addZdoItem, GearRulesType, "GetItemArmor")
                && HasCall(addZdoItem, GearRulesType, "GetItemDamage")
                && HasCall(addZdoItem, GearRulesType, "Accumulate")
        );
        const string FormulaParserType = "WeakEnemiesIgnoreYou.FormulaParser";
        const string FormulaExpressionType = "WeakEnemiesIgnoreYou.FormulaExpression";
        Check.True(
            "FormulaParser, FormulaExpression and FormulaFunctions types exist",
            mod.HasType(FormulaParserType)
                && mod.HasType(FormulaExpressionType)
                && mod.HasType("WeakEnemiesIgnoreYou.FormulaFunctions")
        );
        var formulaCompile = mod.DecodeIl(FormulaRulesType, "Compile");
        Check.True(
            "FormulaRules.Compile parses the normalized formula with FormulaParser and evaluates a sample through EvaluateNumber",
            HasCall(formulaCompile, FormulaParserType, "TryParse")
                && HasCall(formulaCompile, FormulaRulesType + "/Formula", "EvaluateNumber")
                && HasField(formulaCompile, FormulaRulesType, "ParameterNames")
        );
        var formulaEvaluate = mod.DecodeIl(FormulaRulesType + "/Formula", "Evaluate", 6);
        Check.True(
            "FormulaRules.Formula.Evaluate delegates to EvaluateNumber",
            HasCall(formulaEvaluate, FormulaRulesType + "/Formula", "EvaluateNumber")
        );
        var formulaEvaluateNumber = mod.DecodeIl(
            FormulaRulesType + "/Formula",
            "EvaluateNumber",
            7
        );
        Check.True(
            "FormulaRules.Formula.EvaluateNumber evaluates the parsed expression tree without NCalc",
            HasCall(formulaEvaluateNumber, FormulaExpressionType, "Evaluate")
                && !formulaEvaluateNumber.Any(i =>
                    i.TargetType != null && i.TargetType.Contains("NCalc")
                )
        );
        Check.True(
            "FormulaRules.Formula.EvaluateNumber reads the default formula arithmetic fast path and the parsed expression field",
            HasField(formulaEvaluateNumber, FormulaRulesType + "/Formula", "_fastPath")
                && HasField(formulaEvaluateNumber, FormulaRulesType + "/Formula", "_expression")
        );
        Check.True(
            "FormulaRules.Compile compares the normalized formula with the role default to select the fast path",
            HasCall(formulaCompile, "System.String", "Equals")
        );
        TypeData formulaType = mod.GetType(FormulaRulesType + "/Formula");
        Check.True(
            "FormulaRules.Formula stores the immutable parsed expression and has no lock field",
            formulaType.Fields.Any(field =>
                field.Name == "_expression" && field.Type == FormulaExpressionType
            )
                && formulaType.Fields.Any(field => field.Name == "_fastPath" && field.Type == "int")
                && formulaType.Fields.All(field => field.Name != "_sync")
        );

        Check.True("ArmorBiomeRules type exists", mod.HasType(ArmorBiomeRulesType));
        Check.True("ArmorBiomeScore type exists", mod.HasType(ArmorBiomeScoreType));
        if (mod.HasType(ArmorBiomeScoreType))
        {
            var playerBiome = mod.DecodeIl(ArmorBiomeScoreType, "ComputePlayerBiome");
            Check.True(
                "ArmorBiomeScore.ComputePlayerBiome collects equipped armor recipe ingredients and builds armor pieces",
                HasCall(playerBiome, "Humanoid", "GetInventory")
                    && HasCall(playerBiome, "Inventory", "GetEquippedItems")
                    && !HasCall(playerBiome, "Inventory", "GetAllItems")
                    && HasCall(playerBiome, ItemCategoryAdapterType, "GetCategory")
                    && HasField(playerBiome, "Player", "m_localPlayer")
                    && HasCall(playerBiome, ArmorBiomeScoreType, "CollectRecipeIngredients")
                    && HasCall(playerBiome, ArmorBiomeScoreType, "GetPieceName")
                    && HasCall(playerBiome, ArmorBiomeScoreType, "BuildArmorResult")
            );
            var zdoBiome = mod.DecodeIl(ArmorBiomeScoreType, "ComputeFromZdo");
            Check.True(
                "ArmorBiomeScore.ComputeFromZdo reads only the four replicated armor item hashes",
                HasCall(zdoBiome, "ZNetView", "GetZDO")
                    && HasCall(zdoBiome, "ZDO", "IsValid")
                    && HasCall(zdoBiome, "ZDO", "GetInt")
                    && HasCall(zdoBiome, "ObjectDB", "get_instance")
                    && new[] { "s_helmetItem", "s_chestItem", "s_legItem", "s_shoulderItem", }.All(
                        name => HasField(zdoBiome, "ZDOVars", name)
                    )
                    && !HasField(zdoBiome, "ZDOVars", "s_rightItem")
                    && !HasField(zdoBiome, "ZDOVars", "s_leftItem")
                    && HasCall(zdoBiome, ArmorBiomeScoreType, "AddZdoArmorIngredients")
                    && HasCall(zdoBiome, ArmorBiomeScoreType, "BuildArmorResult")
            );
            var addZdoArmor = mod.DecodeIl(ArmorBiomeScoreType, "AddZdoArmorIngredients");
            Check.True(
                "ArmorBiomeScore.AddZdoArmorIngredients reads armor prefabs from ObjectDB and collects their ingredients",
                HasCall(addZdoArmor, "ObjectDB", "GetItemPrefab")
                    && HasCall(addZdoArmor, ItemCategoryAdapterType, "GetCategory")
                    && HasCall(addZdoArmor, ArmorBiomeScoreType, "CollectRecipeIngredients")
            );
            var collectIngredients = mod.DecodeIl(ArmorBiomeScoreType, "CollectRecipeIngredients");
            Check.True(
                "ArmorBiomeScore.CollectRecipeIngredients reads the equipped recipe and delegates requirement filtering to pure rules",
                HasCall(collectIngredients, "ObjectDB", "GetRecipe")
                    && HasField(collectIngredients, "Recipe", "m_resources")
                    && HasField(collectIngredients, "ItemDrop/ItemData/SharedData", "m_name")
                    && HasCall(collectIngredients, ArmorBiomeScoreType, "GetRecipeRequirements")
                    && HasCall(collectIngredients, ArmorBiomeRulesType, "AddRecipeIngredients")
                    && !HasCall(collectIngredients, ArmorBiomeRulesType, "GetIngredientBiome")
            );
            var recipeRequirements = mod.DecodeIl(ArmorBiomeScoreType, "GetRecipeRequirements");
            Check.True(
                "ArmorBiomeScore.GetRecipeRequirements reads requirement items and upgrader flags and normalizes names",
                HasField(recipeRequirements, "Piece/Requirement", "m_resItem")
                    && HasField(recipeRequirements, "Piece/Requirement", "m_upgraderResource")
                    && HasCall(recipeRequirements, ArmorBiomeRulesType, "NormalizePrefabName")
            );
            var pieceName = mod.DecodeIl(ArmorBiomeScoreType, "GetPieceName");
            Check.True(
                "ArmorBiomeScore.GetPieceName prefers the equipped prefab name and falls back to the shared name",
                HasField(pieceName, "ItemDrop/ItemData", "m_dropPrefab")
                    && HasField(pieceName, "ItemDrop/ItemData/SharedData", "m_name")
                    && HasCall(pieceName, ArmorBiomeRulesType, "NormalizePrefabName")
            );
            var buildResult = mod.DecodeIl(ArmorBiomeScoreType, "BuildArmorResult");
            Check.True(
                "ArmorBiomeScore.BuildArmorResult delegates to pure armor piece resolution with the dynamic index and stores the biome rank",
                HasCall(buildResult, ArmorBiomeScoreType, "GetIngredientIndex")
                    && HasCall(buildResult, ArmorBiomeConfigType, "get_ActiveOrder")
                    && HasCall(buildResult, ArmorBiomeRulesType, "BuildArmorPieces")
                    && HasCall(buildResult, "WeakEnemiesIgnoreYou.BiomeRules", "GetRank")
                    && HasField(buildResult, ArmorBiomeScoreType + "/PlayerArmorResult", "Biome")
                    && HasField(buildResult, ArmorBiomeScoreType + "/PlayerArmorResult", "Pieces")
                    && HasField(buildResult, ArmorBiomeScoreType + "/PlayerArmorResult", "Rank")
            );
            var getIndex = mod.DecodeIl(ArmorBiomeScoreType, "GetIngredientIndex");
            var sourceSignature = mod.DecodeIl(ArmorBiomeScoreType, "GetIndexSourceSignature");
            var cachedSignature = mod.DecodeIl(ArmorBiomeScoreType, "GetCachedSourceSignature");
            var findSources = mod.DecodeIl(ArmorBiomeScoreType, "FindIndexSources");
            Check.True(
                "ArmorBiomeScore.GetIngredientIndex builds the dynamic index from ObjectDB, ZNetScene and ZoneSystem instances and counts",
                HasCall(getIndex, "ObjectDB", "get_instance")
                    && HasCall(getIndex, "ZNetScene", "get_instance")
                    && HasCall(getIndex, "ZoneSystem", "get_instance")
                    && HasField(getIndex, "ObjectDB", "m_recipes")
                    && HasField(getIndex, "ZNetScene", "m_prefabs")
                    && HasField(getIndex, "ZoneSystem", "m_vegetation")
                    && HasCall(getIndex, ArmorBiomeScoreType, "FindIndexSources")
                    && getIndex.Count(i =>
                        (i.OpCode == "call" || i.OpCode == "callvirt")
                        && i.TargetType == ArmorBiomeScoreType
                        && i.TargetMember == "FindIndexSources"
                    ) == 1
                    && HasCall(getIndex, ArmorBiomeScoreType, "GetCachedSourceSignature")
                    && getIndex.Count(i =>
                        (i.OpCode == "call" || i.OpCode == "callvirt")
                        && i.TargetType == ArmorBiomeScoreType
                        && i.TargetMember == "GetCachedSourceSignature"
                    ) == 2
                    && HasCall(getIndex, ArmorBiomeScoreType, "BuildIngredientIndex")
                    && getIndex.Count(i =>
                        (i.OpCode == "call" || i.OpCode == "callvirt")
                        && i.TargetType == ArmorBiomeScoreType
                        && i.TargetMember == "BuildIngredientIndex"
                    ) == 2
                    && !getIndex.Any(i =>
                        i.TargetType == "UnityEngine.Time" && i.TargetMember == "get_time"
                    )
            );
            Check.True(
                "ArmorBiomeScore.GetIngredientIndex never scans or rebuilds on armor changes",
                !HasField(getIndex, ArmorBiomeScoreType, "_localArmorVersion")
                    && !getIndex.Any(i =>
                        i.TargetType == ArmorBiomeScoreType
                        && i.TargetMember == "_indexArmorVersion"
                    )
                    && !HasCall(getIndex, "UnityEngine.Resources", "FindObjectsOfTypeAll")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexSourceSignature")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexSmelters")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexFermenters")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexStations")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexSpawnLists")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexPlants")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexBeehives")
                    && HasField(getIndex, ArmorBiomeScoreType, "_indexRebuildRequested")
            );
            var requestIndexRebuild = mod.DecodeIl(ArmorBiomeScoreType, "RequestIndexRebuild");
            Check.True(
                "ArmorBiomeScore.RequestIndexRebuild marks the index for a full rebuild",
                HasField(getIndex, ArmorBiomeScoreType, "_indexRebuildRequested")
                    && requestIndexRebuild.Any(i =>
                        i.OpCode == "stsfld"
                        && i.TargetType == ArmorBiomeScoreType
                        && i.TargetMember == "_indexRebuildRequested"
                    )
            );
            Check.True(
                "ArmorBiomeScore.GetCachedSourceSignature builds the signature from the cached source arrays",
                HasCall(cachedSignature, ArmorBiomeScoreType, "GetIndexSourceSignature")
                    && HasField(cachedSignature, ArmorBiomeScoreType, "_indexSmelters")
                    && HasField(cachedSignature, ArmorBiomeScoreType, "_indexFermenters")
                    && HasField(cachedSignature, ArmorBiomeScoreType, "_indexStations")
                    && HasField(cachedSignature, ArmorBiomeScoreType, "_indexSpawnLists")
                    && HasField(cachedSignature, ArmorBiomeScoreType, "_indexPlants")
                    && HasField(cachedSignature, ArmorBiomeScoreType, "_indexBeehives")
                    && !HasCall(cachedSignature, "UnityEngine.Resources", "FindObjectsOfTypeAll")
            );
            Check.True(
                "ArmorBiomeScore.FindIndexSources is the only source scan and reads every source type through one MonoBehaviour scan",
                !HasCall(sourceSignature, ArmorBiomeScoreType, "FindIndexSources")
                    && !HasCall(sourceSignature, "UnityEngine.Resources", "FindObjectsOfTypeAll")
                    && findSources.Count(i =>
                        (i.OpCode == "call" || i.OpCode == "callvirt")
                        && i.TargetType == "UnityEngine.Resources"
                        && i.TargetMember == "FindObjectsOfTypeAll"
                    ) == 1
                    && findSources.Any(i =>
                        i.TargetType == "Smelter" || i.TargetType == "Fermenter"
                    )
            );
            Check.True(
                "ArmorBiomeScore.GetIndexSourceSignature includes conversions, spawners, plants and beehives content",
                HasField(sourceSignature, "Smelter/ItemConversion", "m_from")
                    && HasField(sourceSignature, "Smelter/ItemConversion", "m_to")
                    && HasField(sourceSignature, "Fermenter/ItemConversion", "m_from")
                    && HasField(sourceSignature, "CookingStation/ItemConversion", "m_to")
                    && HasField(sourceSignature, "SpawnSystem/SpawnData", "m_enabled")
                    && HasField(sourceSignature, "SpawnSystem/SpawnData", "m_devDisabled")
                    && HasField(sourceSignature, "SpawnSystem/SpawnData", "m_biome")
                    && HasField(sourceSignature, "SpawnSystem/SpawnData", "m_prefab")
                    && HasField(sourceSignature, "SpawnSystem/SpawnData", "m_requiredGlobalKey")
                    && HasField(
                        sourceSignature,
                        "SpawnSystem/SpawnData",
                        "m_requiredPersistentEvent"
                    )
                    && HasField(sourceSignature, "Plant", "m_biome")
                    && HasField(sourceSignature, "Plant", "m_grownPrefabs")
                    && HasField(sourceSignature, "Beehive", "m_biome")
                    && HasField(sourceSignature, "Beehive", "m_honeyItem")
            );
            var buildIndex = mod.DecodeIl(ArmorBiomeScoreType, "BuildIngredientIndex");
            Check.True(
                "ArmorBiomeScore.BuildIngredientIndex reads recipes, conversions, vegetation, spawns, plants and beehives",
                HasCall(buildIndex, ArmorBiomeScoreType, "AddRecipes")
                    && HasCall(buildIndex, ArmorBiomeScoreType, "AddConversions")
                    && HasCall(buildIndex, ArmorBiomeScoreType, "AddVegetation")
                    && HasCall(buildIndex, ArmorBiomeScoreType, "AddSpawners")
                    && HasCall(buildIndex, ArmorBiomeScoreType, "AddPlants")
                    && HasCall(buildIndex, ArmorBiomeScoreType, "AddBeehives")
            );
            var addRecipes = mod.DecodeIl(ArmorBiomeScoreType, "AddRecipes");
            Check.True(
                "ArmorBiomeScore.AddRecipes records ObjectDB recipe requirements as dynamic sources",
                HasField(addRecipes, "ObjectDB", "m_recipes")
                    && HasField(addRecipes, "Recipe", "m_item")
                    && HasField(addRecipes, "Recipe", "m_resources")
                    && HasCall(addRecipes, ArmorBiomeScoreType, "GetRecipeRequirements")
                    && HasCall(addRecipes, ArmorBiomeRulesType, "AddRecipeToIndex")
            );
            var addConversions = mod.DecodeIl(ArmorBiomeScoreType, "AddConversions");
            Check.True(
                "ArmorBiomeScore.AddConversions records smelter, fermenter and cooking station conversions",
                HasField(addConversions, "Smelter", "m_conversion")
                    && HasField(addConversions, "Smelter/ItemConversion", "m_from")
                    && HasField(addConversions, "Smelter/ItemConversion", "m_to")
                    && HasField(addConversions, "Fermenter", "m_conversion")
                    && HasField(addConversions, "Fermenter/ItemConversion", "m_from")
                    && HasField(addConversions, "Fermenter/ItemConversion", "m_to")
                    && HasField(addConversions, "CookingStation", "m_conversion")
                    && HasField(addConversions, "CookingStation/ItemConversion", "m_from")
                    && HasField(addConversions, "CookingStation/ItemConversion", "m_to")
                    && HasCall(
                        addConversions,
                        "WeakEnemiesIgnoreYou.IngredientBiomeIndex",
                        "AddConversionSource"
                    )
            );
            var addVegetation = mod.DecodeIl(ArmorBiomeScoreType, "AddVegetation");
            Check.True(
                "ArmorBiomeScore.AddVegetation maps enabled ZoneSystem vegetation prefabs to their biome flags",
                HasField(addVegetation, "ZoneSystem", "m_vegetation")
                    && HasField(addVegetation, "ZoneSystem/ZoneVegetation", "m_prefab")
                    && HasField(addVegetation, "ZoneSystem/ZoneVegetation", "m_enable")
                    && HasField(addVegetation, "ZoneSystem/ZoneVegetation", "m_biome")
                    && HasCall(addVegetation, ArmorBiomeScoreType, "AddPrefabSources")
                    && HasCall(addVegetation, ArmorBiomeScoreType, "GetBiomeNames")
            );
            var addSpawners = mod.DecodeIl(ArmorBiomeScoreType, "AddSpawners");
            Check.True(
                "ArmorBiomeScore.AddSpawners reads spawn lists and skips conditional multi-biome spawners",
                HasField(addSpawners, "SpawnSystemList", "m_spawners")
                    && HasField(addSpawners, "SpawnSystem/SpawnData", "m_prefab")
                    && HasField(addSpawners, "SpawnSystem/SpawnData", "m_enabled")
                    && HasField(addSpawners, "SpawnSystem/SpawnData", "m_devDisabled")
                    && HasField(addSpawners, "SpawnSystem/SpawnData", "m_biome")
                    && HasField(addSpawners, "SpawnSystem/SpawnData", "m_requiredGlobalKey")
                    && HasField(addSpawners, "SpawnSystem/SpawnData", "m_requiredPersistentEvent")
                    && HasCall(addSpawners, "WeakEnemiesIgnoreYou.BiomeRules", "IsSingleBiome")
                    && HasCall(addSpawners, ArmorBiomeScoreType, "AddPrefabSources")
                    && HasCall(
                        addSpawners,
                        "WeakEnemiesIgnoreYou.IngredientBiomeIndex",
                        "AddDirectSources"
                    )
            );
            var addPlants = mod.DecodeIl(ArmorBiomeScoreType, "AddPlants");
            Check.True(
                "ArmorBiomeScore.AddPlants maps Plant grown prefabs to the plant biome",
                HasField(addPlants, "Plant", "m_biome")
                    && HasField(addPlants, "Plant", "m_grownPrefabs")
                    && HasCall(addPlants, ArmorBiomeScoreType, "AddPrefabSources")
                    && HasCall(addPlants, ArmorBiomeScoreType, "GetBiomeNames")
            );
            var addBeehives = mod.DecodeIl(ArmorBiomeScoreType, "AddBeehives");
            Check.True(
                "ArmorBiomeScore.AddBeehives maps Beehive honey items to the hive biome",
                HasField(addBeehives, "Beehive", "m_biome")
                    && HasField(addBeehives, "Beehive", "m_honeyItem")
                    && HasCall(
                        addBeehives,
                        "WeakEnemiesIgnoreYou.IngredientBiomeIndex",
                        "AddDirectSources"
                    )
            );
            var collectSources = mod.DecodeIl(ArmorBiomeScoreType, "CollectPrefabSources");
            Check.True(
                "ArmorBiomeScore.CollectPrefabSources reads pickables, fish, trees, miners, destructibles and containers",
                HasField(collectSources, "Pickable", "m_itemPrefab")
                    && HasField(collectSources, "Pickable", "m_extraDrops")
                    && HasField(collectSources, "Fish", "m_pickupItem")
                    && HasField(collectSources, "Fish", "m_extraDrops")
                    && HasField(collectSources, "TreeBase", "m_logPrefab")
                    && HasField(collectSources, "TreeBase", "m_dropWhenDestroyed")
                    && HasField(collectSources, "TreeLog", "m_dropWhenDestroyed")
                    && HasField(collectSources, "MineRock", "m_dropItems")
                    && HasField(collectSources, "MineRock5", "m_dropItems")
                    && HasField(collectSources, "Destructible", "m_spawnWhenDestroyed")
                    && HasField(collectSources, "DropOnDestroyed", "m_dropWhenDestroyed")
                    && HasField(collectSources, "Container", "m_defaultItems")
                    && HasCall(collectSources, ArmorBiomeScoreType, "AddCharacterDrops")
                    && HasCall(collectSources, ArmorBiomeScoreType, "AddDropTableItems")
            );
            var characterDrops = mod.DecodeIl(ArmorBiomeScoreType, "AddCharacterDrops");
            Check.True(
                "ArmorBiomeScore.AddCharacterDrops reads CharacterDrop drops and prefabs",
                HasField(characterDrops, "CharacterDrop", "m_drops")
                    && HasField(characterDrops, "CharacterDrop/Drop", "m_prefab")
            );
            var dropTableItems = mod.DecodeIl(ArmorBiomeScoreType, "AddDropTableItems");
            Check.True(
                "ArmorBiomeScore.AddDropTableItems reads DropTable rows and item prefabs",
                HasField(dropTableItems, "DropTable", "m_drops")
                    && HasField(dropTableItems, "DropTable/DropData", "m_item")
            );
            var biomeNames = mod.DecodeIl(ArmorBiomeScoreType, "GetBiomeNames");
            Check.True(
                "ArmorBiomeScore.GetBiomeNames converts each biome mask bit through BiomeCatalog",
                HasCall(biomeNames, "WeakEnemiesIgnoreYou.BiomeCatalog", "GetBiomeName")
            );
            var enemyRank = mod.DecodeIl(ArmorBiomeScoreType, "GetEnemyRank");
            Check.True(
                "ArmorBiomeScore.GetEnemyRank caches the rank with the BiomeOrder reference and uses BiomeRules.GetRank",
                HasCall(enemyRank, ArmorBiomeScoreType, "GetEnemyBiome")
                    && HasCall(enemyRank, "WeakEnemiesIgnoreYou.BiomeRules", "GetRank")
                    && HasCall(enemyRank, ArmorBiomeConfigType, "get_ActiveOrder")
                    && HasField(enemyRank, ArmorBiomeScoreType, "EnemyCache")
                    && HasField(enemyRank, ArmorBiomeScoreType + "/EnemyBiomeCache", "Rank")
            );
            var getPlayerRank = mod.DecodeIl(ArmorBiomeScoreType, "GetPlayerRank");
            Check.True(
                "ArmorBiomeScore.GetPlayerRank reuses the rank stored in the cached armor result",
                HasCall(getPlayerRank, ArmorBiomeScoreType, "GetLoggedPlayerArmorResult")
                    && HasField(getPlayerRank, ArmorBiomeScoreType + "/PlayerArmorResult", "Rank")
                    && !HasCall(getPlayerRank, "WeakEnemiesIgnoreYou.BiomeRules", "GetRank")
            );
        }
        var armorBiomeRuleType = mod.GetType(ArmorBiomeRulesType);
        Check.True(
            "ArmorBiomeRules.IsStronger compares biome rank differences against the margin",
            armorBiomeRuleType.Methods.Any(m => m.Name == "IsStronger")
                && ArmorBiomeRules.IsStronger(2, 1, 1)
                && !ArmorBiomeRules.IsStronger(2, 1, 2)
        );
        Check.True(
            "CrownRules and CrownEquipment types exist",
            mod.HasType(CrownRulesType) && mod.HasType(CrownEquipmentType)
        );
        if (mod.HasType(CrownEquipmentType))
        {
            var crownIsEquipped = mod.DecodeIl(CrownEquipmentType, "IsEquipped");
            Check.True(
                "CrownEquipment.IsEquipped only checks players and caches the result",
                crownIsEquipped.Any(i => i.OpCode == "isinst" && i.TargetType == "Player")
                    && HasField(crownIsEquipped, CrownEquipmentType, "Cache")
            );
            var crownCompute = mod.DecodeIl(CrownEquipmentType, "Compute");
            Check.True(
                "CrownEquipment.Compute reads equipped local items and the remote ZDO fallback only",
                HasCall(crownCompute, "Humanoid", "GetInventory")
                    && HasCall(crownCompute, "Inventory", "GetEquippedItems")
                    && !HasCall(crownCompute, "Inventory", "GetAllItems")
                    && HasField(crownCompute, "Player", "m_localPlayer")
                    && HasField(crownCompute, "ItemDrop/ItemData", "m_dropPrefab")
                    && HasCall(crownCompute, CrownEquipmentType, "ComputeFromZdo")
                    && HasCall(crownCompute, CrownEquipmentType, "IsCrownPrefab")
            );
            var crownFromZdo = mod.DecodeIl(CrownEquipmentType, "ComputeFromZdo");
            Check.True(
                "CrownEquipment.ComputeFromZdo reads only the replicated helmet hash",
                HasCall(crownFromZdo, "ZNetView", "GetZDO")
                    && HasCall(crownFromZdo, "ZDO", "IsValid")
                    && HasCall(crownFromZdo, "ZDO", "GetInt")
                    && HasField(crownFromZdo, "ZDOVars", "s_helmetItem")
                    && !HasField(crownFromZdo, "ZDOVars", "s_chestItem")
                    && HasCall(crownFromZdo, "ObjectDB", "get_instance")
                    && HasCall(crownFromZdo, "ObjectDB", "GetItemPrefab")
                    && HasCall(crownFromZdo, CrownEquipmentType, "IsCrownPrefab")
            );
            var crownIsPrefab = mod.DecodeIl(CrownEquipmentType, "IsCrownPrefab");
            Check.True(
                "CrownEquipment.IsCrownPrefab reads the prefab name and calls CrownRules.IsCrownPrefabName",
                HasCall(crownIsPrefab, CrownRulesType, "IsCrownPrefabName")
            );
        }
        string[] enabledGateTypes =
        {
            FindEnemyPatch,
            UpdateTargetPatch,
            OnDamagedPatch,
            DoAttackPatch,
            EnemyFearType,
        };
        int enabledReads = 0;
        HashSet<string> checkedMethods = new HashSet<string>();
        foreach (string typeName in enabledGateTypes)
        {
            foreach (MethodData method in mod.GetType(typeName).Methods)
            {
                if (string.IsNullOrEmpty(method.Name) || method.Name.StartsWith("."))
                    continue;
                // Each overload is decoded by its parameter count so an
                // Enabled read in any overload is audited.
                string methodKey = $"{typeName}.{method.Name}/{method.Parameters.Count}";
                if (!checkedMethods.Add(methodKey))
                    continue;
                var methodIl = mod.DecodeIl(typeName, method.Name, method.Parameters.Count);
                if (!HasField(methodIl, PluginType, "Enabled"))
                    continue;
                enabledReads++;
                bool neutralized =
                    HasCall(methodIl, CrownEquipmentType, "IsEquipped")
                    || HasCall(methodIl, EnemyFearType, "IsActiveFor")
                    || HasCall(methodIl, EnemyFearType, "HasUncrownedPlayer")
                    || HasField(methodIl, FearRulesType + "/Input", "TargetWearsCrown");
                Check.True(
                    $"{typeName}.{method.Name} Enabled read is neutralized by HelmetCrownofValheim",
                    neutralized
                );
            }
        }
        Check.True(
            "every behavioral Enabled read was found and checked for crown neutralization",
            enabledReads == 6,
            $"enabledReads={enabledReads}"
        );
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
        for (int i = 0; i < il.Count; i++)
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

    private static MethodData RequireMethod(
        AssemblyMetadata assembly,
        string typeName,
        string methodName,
        int parameterCount
    )
    {
        MethodData method = assembly
            .GetType(typeName)
            .Methods.FirstOrDefault(m =>
                m.Name == methodName && m.Parameters.Count == parameterCount
            );
        if (method == null)
            throw new InvalidOperationException(
                $"Method {typeName}.{methodName} with {parameterCount} parameter(s) not found."
            );
        return method;
    }

    private static FieldData RequireField(
        AssemblyMetadata assembly,
        string typeName,
        string fieldName
    )
    {
        FieldData field = assembly
            .GetType(typeName)
            .Fields.FirstOrDefault(f => f.Name == fieldName);
        if (field == null)
            throw new InvalidOperationException($"Field {typeName}.{fieldName} not found.");
        return field;
    }

    private static bool IsAccess(MethodData method, MethodAttributes access)
    {
        return (method.Attributes & MethodAttributes.MemberAccessMask) == access;
    }

    private static bool IsOverride(MethodData method)
    {
        return (method.Attributes & MethodAttributes.Virtual) != 0
            && (method.Attributes & MethodAttributes.NewSlot) == 0;
    }

    private static bool IsBaseType(AssemblyMetadata game, string typeName, string candidate)
    {
        string current = game.GetType(typeName).BaseType;
        while (!string.IsNullOrEmpty(current))
        {
            if (current == candidate)
                return true;
            if (!game.HasType(current))
                return false;
            current = game.GetType(current).BaseType;
        }
        return false;
    }

    private static string StripByRef(string type)
    {
        return type.EndsWith("&") ? type.Substring(0, type.Length - 1) : type;
    }
}
