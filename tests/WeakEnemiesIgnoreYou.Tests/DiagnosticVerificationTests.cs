namespace WeakEnemiesIgnoreYou.Tests;

/// <summary>
/// Verifies the optional DetailedLogs diagnostic path: the diagnostic runs
/// inside EnemyFear.IsFeared without changing the fear result or any targeting
/// state, uses the selected method, the biome names and ranks, the margin and
/// the pure decision helpers, and only writes a log line when the state
/// changes.
/// </summary>
internal static class DiagnosticVerificationTests
{
    private const string EnemyFearType = "WeakEnemiesIgnoreYou.EnemyFear";
    private const string ArmorBiomeScoreType = "WeakEnemiesIgnoreYou.ArmorBiomeScore";
    private const string ItemCategoryAdapterType = "WeakEnemiesIgnoreYou.ItemCategoryAdapter";
    private const string FearRulesType = "WeakEnemiesIgnoreYou.FearRules";
    private const string DiagnosticRulesType = "WeakEnemiesIgnoreYou.DiagnosticRules";
    private const string BiomeRulesType = "WeakEnemiesIgnoreYou.BiomeRules";
    private const string DiagnosticConfigType = "WeakEnemiesIgnoreYou.DiagnosticConfig";
    private const string ArmorBiomeConfigType = "WeakEnemiesIgnoreYou.ArmorBiomeConfig";
    private const string ArmorBiomeDiagnosticRulesType =
        "WeakEnemiesIgnoreYou.ArmorBiomeDiagnosticRules";
    private const string ArmorBiomeMethodType = "WeakEnemiesIgnoreYou.ArmorBiomeMethod";
    private const string CrownEquipmentType = "WeakEnemiesIgnoreYou.CrownEquipment";
    private const string BiomeCatalogType = "WeakEnemiesIgnoreYou.BiomeCatalog";
    private const string ArmorBiomeNameRulesType = "WeakEnemiesIgnoreYou.ArmorBiomeNameRules";
    private const string ScoringConfigType = "WeakEnemiesIgnoreYou.ScoringConfig";
    private const string ScoringMethodType = "WeakEnemiesIgnoreYou.IScoringMethod";
    private const string PluginType = "WeakEnemiesIgnoreYou.WeakEnemiesIgnoreYou";

    public static void Run(string gameAssemblyPath, string modDllPath)
    {
        using AssemblyMetadata game = new AssemblyMetadata(gameAssemblyPath);
        using AssemblyMetadata mod = new AssemblyMetadata(modDllPath);
        Check.Group("diagnostic config and log wiring", () => VerifyConfig(mod));
        Check.Group("diagnostic decision adapter", () => VerifyAdapter(mod));
        Check.Group("armor biome message wiring", () => VerifyBiomeMessage(game, mod));
    }

    private static void VerifyConfig(AssemblyMetadata mod)
    {
        Check.True(
            "DetailedLogs config entry exists on DiagnosticConfig",
            mod.GetType(DiagnosticConfigType)
                .Methods.Any(method =>
                    method.Name == "get_DetailedLogs"
                    && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    && method.ReturnType.Contains("bool", StringComparison.Ordinal)
                )
        );
        Check.True("DiagnosticRules type exists", mod.HasType(DiagnosticRulesType));

        Check.True(
            "ArmorIngredientLogs config entry exists on ArmorBiomeConfig",
            mod.GetType(ArmorBiomeConfigType)
                .Methods.Any(method =>
                    method.Name == "get_ArmorIngredientLogs"
                    && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    && method.ReturnType.Contains("bool", StringComparison.Ordinal)
                )
        );

        var awake = mod.DecodeIl(PluginType, "Awake");
        var diagnosticBind = mod.DecodeIl(DiagnosticConfigType, "Bind");
        var armorIngredientBind = mod.DecodeIl(ArmorBiomeConfigType, "BindDiagnostics");
        Check.True(
            "Awake binds DetailedLogs through DiagnosticConfig in Diagnostics with default false",
            HasCall(awake, DiagnosticConfigType, "Bind")
                && HasBind(diagnosticBind, "Diagnostics", "DetailedLogs", true)
        );
        Check.True(
            "Awake binds ArmorIngredientLogs through the ArmorBiome method in Diagnostics with default false",
            HasCall(awake, ScoringConfigType, "Bind")
                && HasBind(armorIngredientBind, "Diagnostics", "ArmorIngredientLogs", true)
        );
        Check.True(
            "Awake and Update log the DetailedLogs value on load and reload",
            awake.Any(i => i.StringValue != null && i.StringValue.Contains("DetailedLogs="))
                && mod.DecodeIl(PluginType, "Update")
                    .Any(i => i.StringValue != null && i.StringValue.Contains("DetailedLogs="))
        );
        var armorMethodLogFields = mod.DecodeIl(ArmorBiomeMethodType, "FormatLogFields");
        Check.True(
            "Awake and Update log the scoring method fields including ArmorIngredientLogs",
            HasCall(awake, ScoringConfigType, "FormatLogFields")
                && HasCall(mod.DecodeIl(PluginType, "Update"), ScoringConfigType, "FormatLogFields")
                && armorMethodLogFields.Any(i =>
                    i.StringValue != null && i.StringValue.Contains("ArmorIngredientLogs=")
                )
        );
        Check.True(
            "DetailedLogs description documents the displayed fields and decisions",
            diagnosticBind.Any(i =>
                i.StringValue != null
                && i.StringValue.Contains("armor biome", StringComparison.Ordinal)
            )
                && diagnosticBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("origin biome", StringComparison.Ordinal)
                )
                && diagnosticBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("ArmorBiomeMargin", StringComparison.Ordinal)
                )
                && diagnosticBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("decision: fear", StringComparison.Ordinal)
                )
                && diagnosticBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("retaliation", StringComparison.Ordinal)
                )
                && diagnosticBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("vanilla", StringComparison.Ordinal)
                )
        );
        Check.True(
            "ArmorIngredientLogs description documents the armor category, ingredients, retained biomes and independence",
            armorIngredientBind.Any(i =>
                i.StringValue != null
                && i.StringValue.Contains("equipped armor pieces", StringComparison.Ordinal)
            )
                && armorIngredientBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("recipe ingredient", StringComparison.Ordinal)
                )
                && armorIngredientBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("biome retained", StringComparison.Ordinal)
                )
                && armorIngredientBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains(
                        "WeakEnemiesIgnoreYou armor:",
                        StringComparison.Ordinal
                    )
                )
                && armorIngredientBind.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains(
                        "Independent of DetailedLogs",
                        StringComparison.Ordinal
                    )
                )
        );
        var update = mod.DecodeIl(PluginType, "Update");
        Check.True(
            "Update logs local player armor details only after a pending armor refresh",
            HasCall(update, ArmorBiomeScoreType, "ConsumeLocalArmorRefresh")
                && HasCall(update, ArmorBiomeScoreType, "LogArmorDetailsIfEnabled")
                && HasField(update, "Player", "m_localPlayer")
        );
    }

    private static void VerifyAdapter(AssemblyMetadata mod)
    {
        TypeData armorBiome = mod.GetType(ArmorBiomeScoreType);
        Check.True(
            "ArmorBiomeScore exposes the cached player and enemy biome names",
            armorBiome.Methods.Any(m =>
                m.Name == "GetPlayerBiome"
                && m.ReturnType == "string"
                && m.Parameters.Count == 1
                && m.Parameters[0].Type == "Character"
                && (m.Attributes & System.Reflection.MethodAttributes.Static) != 0
            )
                && armorBiome.Methods.Any(m =>
                    m.Name == "GetEnemyBiome"
                    && m.ReturnType == "string"
                    && m.Parameters.Count == 1
                    && m.Parameters[0].Type == "MonsterAI"
                    && (m.Attributes & System.Reflection.MethodAttributes.Static) != 0
                )
        );
        var getEnemyRank = mod.DecodeIl(ArmorBiomeScoreType, "GetEnemyRank");
        Check.True(
            "ArmorBiomeScore.GetEnemyRank caches the enemy rank with the BiomeOrder reference and reuses GetEnemyBiome",
            HasCall(getEnemyRank, ArmorBiomeScoreType, "GetEnemyBiome")
                && HasCall(getEnemyRank, BiomeRulesType, "GetRank")
                && HasCall(getEnemyRank, ArmorBiomeConfigType, "get_ActiveOrder")
                && HasField(getEnemyRank, ArmorBiomeScoreType, "EnemyCache")
                && HasField(getEnemyRank, ArmorBiomeScoreType + "/EnemyBiomeCache", "Rank")
                && HasField(getEnemyRank, ArmorBiomeScoreType + "/EnemyBiomeCache", "Order")
        );
        var getEnemyBiome = mod.DecodeIl(ArmorBiomeScoreType, "GetEnemyBiome");
        Check.True(
            "ArmorBiomeScore.GetEnemyBiome caches the origin biome once per enemy and retries unknown or position-based biomes",
            HasCall(getEnemyBiome, EnemyFearType, "GetOriginBiome")
                && HasCall(getEnemyBiome, EnemyFearType, "HasFixedSpawnPoint")
                && HasField(getEnemyBiome, ArmorBiomeScoreType, "EnemyCache")
                && getEnemyBiome.Any(i => i.StringValue == "Unknown")
                && !HasCall(getEnemyBiome, "UnityEngine.Time", "get_time")
        );
        var getPlayerRank = mod.DecodeIl(ArmorBiomeScoreType, "GetPlayerRank");
        Check.True(
            "ArmorBiomeScore.GetPlayerRank reuses the rank stored in the cached armor result",
            HasCall(getPlayerRank, ArmorBiomeScoreType, "GetLoggedPlayerArmorResult")
                && HasField(getPlayerRank, ArmorBiomeScoreType + "/PlayerArmorResult", "Rank")
                && !HasCall(getPlayerRank, BiomeRulesType, "GetRank")
        );

        var isFeared = mod.DecodeIl(EnemyFearType, "IsFeared");
        int buildInputIndex = IndexOfCall(isFeared, EnemyFearType, "BuildInput");
        int logIndex = IndexOfCall(isFeared, EnemyFearType, "LogDiagnosticIfEnabled");
        int rulesIndex = IndexOfCall(isFeared, FearRulesType, "IsFeared");
        Check.True(
            "EnemyFear.IsFeared builds the input, logs diagnostics when enabled, then returns the unchanged fear rule",
            buildInputIndex >= 0
                && logIndex > buildInputIndex
                && rulesIndex > logIndex
                && !HasCall(isFeared, EnemyFearType, "ClearTarget")
                && !HasCall(isFeared, EnemyFearType, "EnsureTarget")
                && !HasCall(isFeared, EnemyFearType, "CalmDown")
        );

        var log = mod.DecodeIl(EnemyFearType, "LogDiagnosticIfEnabled");
        Check.True(
            "diagnostic logging is gated by the DetailedLogs config entry",
            HasCall(log, DiagnosticConfigType, "get_DetailedLogs")
                && log.Any(i => i.OpCode == "ret")
        );
        Check.True(
            "diagnostic logging builds the shared context and delegates formatting to the selected method",
            HasCall(log, ArmorBiomeScoreType, "GetPlayerBiome")
                && HasCall(log, ArmorBiomeScoreType, "GetEnemyBiome")
                && HasCall(log, BiomeRulesType, "GetRank")
                && HasCall(log, FearRulesType, "GetDecision")
                && HasCall(log, FearRulesType, "GetReason")
                && HasCall(log, ArmorBiomeConfigType, "GetMargin")
                && HasCall(log, ArmorBiomeConfigType, "get_ActiveOrder")
                && HasCall(log, ScoringConfigType, "ResolveCurrentMethod")
                && HasCall(log, ScoringMethodType, "GetDiagnosticScores")
                && HasCall(log, ScoringMethodType, "FormatDiagnostic")
                && !HasCall(log, DiagnosticRulesType, "Format")
        );
        Check.True(
            "diagnostic logging writes only a log line and no targeting or timer fields",
            HasCall(log, "BepInEx.Logging.ManualLogSource", "LogInfo")
                && !HasCall(log, EnemyFearType, "ClearTarget")
                && !HasCall(log, EnemyFearType, "EnsureTarget")
                && !HasCall(log, EnemyFearType, "CalmDown")
                && !HasCall(log, "BaseAI", "SetAlerted")
                && !log.Any(i =>
                    i.OpCode == "stfld" && (i.TargetType == "MonsterAI" || i.TargetType == "BaseAI")
                )
        );
        Check.True(
            "diagnostic logging caches every displayed value and formats a line only when the state changes",
            HasField(log, EnemyFearType, "DiagnosticStates")
                && HasField(log, EnemyFearType + "/DiagnosticState", "Line")
                && HasField(log, EnemyFearType + "/DiagnosticState", "Generation")
                && HasField(log, EnemyFearType + "/DiagnosticState", "Method")
                && HasField(log, EnemyFearType + "/DiagnosticState", "EnemyName")
                && HasField(log, EnemyFearType + "/DiagnosticState", "PlayerName")
                && HasField(log, EnemyFearType + "/DiagnosticState", "PlayerBiome")
                && HasField(log, EnemyFearType + "/DiagnosticState", "EnemyBiome")
                && HasField(log, EnemyFearType + "/DiagnosticState", "PlayerRank")
                && HasField(log, EnemyFearType + "/DiagnosticState", "EnemyRank")
                && HasField(log, EnemyFearType + "/DiagnosticState", "Margin")
                && HasField(log, EnemyFearType + "/DiagnosticState", "Decision")
                && HasField(log, EnemyFearType + "/DiagnosticState", "Reason")
                && HasField(log, EnemyFearType + "/DiagnosticState", "PlayerScore")
                && HasField(log, EnemyFearType + "/DiagnosticState", "EnemyScore")
                && log.Any(i => i.OpCode == "callvirt" && i.TargetMember == "GetOrCreateValue")
                && HasCall(log, "System.String", "Equals")
        );

        Check.True(
            "ArmorBiomeScore exposes the armor ingredient logging entry point",
            armorBiome.Methods.Any(m =>
                m.Name == "LogArmorDetailsIfEnabled"
                && m.ReturnType == "void"
                && m.Parameters.Count == 1
                && m.Parameters[0].Type == "Character"
                && (m.Attributes & System.Reflection.MethodAttributes.Static) != 0
            )
        );
        var getPlayerBiome = mod.DecodeIl(ArmorBiomeScoreType, "GetPlayerBiome");
        var getLoggedPlayerArmorResult = mod.DecodeIl(
            ArmorBiomeScoreType,
            "GetLoggedPlayerArmorResult"
        );
        Check.True(
            "ArmorBiomeScore caches the detailed result and logs armor details through one helper used by biome and rank",
            HasCall(getPlayerBiome, ArmorBiomeScoreType, "GetLoggedPlayerArmorResult")
                && HasCall(getPlayerRank, ArmorBiomeScoreType, "GetLoggedPlayerArmorResult")
                && HasCall(getLoggedPlayerArmorResult, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && HasCall(
                    getLoggedPlayerArmorResult,
                    ArmorBiomeScoreType,
                    "LogArmorDetailsIfEnabled"
                )
        );
        var getPlayerArmorResult = mod.DecodeIl(ArmorBiomeScoreType, "GetPlayerArmorResult");
        Check.True(
            "ArmorBiomeScore.GetPlayerArmorResult caches the detailed armor result per player",
            HasField(getPlayerArmorResult, ArmorBiomeScoreType, "Cache")
                && HasField(getPlayerArmorResult, ArmorBiomeScoreType + "/CachedBiome", "Time")
                && HasField(getPlayerArmorResult, ArmorBiomeScoreType + "/CachedBiome", "Result")
                && HasCall(getPlayerArmorResult, ArmorBiomeScoreType, "ComputePlayerBiome")
        );
        Check.True(
            "ArmorBiomeScore exposes NotifyLocalArmorChanged(Character, ItemDrop.ItemData)",
            armorBiome.Methods.Any(m =>
                m.Name == "NotifyLocalArmorChanged"
                && m.ReturnType == "void"
                && m.Parameters.Count == 2
                && m.Parameters[0].Type == "Character"
                && m.Parameters[1].Type == "ItemDrop/ItemData"
                && (m.Attributes & System.Reflection.MethodAttributes.Static) != 0
            )
        );
        var notifyArmorChanged = mod.DecodeIl(ArmorBiomeScoreType, "NotifyLocalArmorChanged");
        Check.True(
            "NotifyLocalArmorChanged invalidates the local player armor cache only for armor items",
            HasField(notifyArmorChanged, "Player", "m_localPlayer")
                && HasCall(notifyArmorChanged, ItemCategoryAdapterType, "GetCategory")
                && HasField(notifyArmorChanged, ArmorBiomeScoreType, "_localArmorVersion")
                && HasField(notifyArmorChanged, ArmorBiomeScoreType, "Cache")
                && notifyArmorChanged.Any(i => i.OpCode == "callvirt" && i.TargetMember == "Remove")
        );
        Check.True(
            "NotifyLocalArmorChanged invalidates the crown cache and requests one armor refresh without an index rebuild",
            HasCall(notifyArmorChanged, CrownEquipmentType, "Invalidate")
                && HasCall(notifyArmorChanged, ArmorBiomeScoreType, "RequestLocalArmorRefresh")
                && !HasCall(notifyArmorChanged, ArmorBiomeScoreType, "RequestIndexRebuild")
        );
        int categoryCall = IndexOfCall(notifyArmorChanged, ItemCategoryAdapterType, "GetCategory");
        int armorVersionStore = -1;
        for (int i = 0; i < notifyArmorChanged.Count; i++)
        {
            if (
                notifyArmorChanged[i].OpCode == "stsfld"
                && notifyArmorChanged[i].TargetType == ArmorBiomeScoreType
                && notifyArmorChanged[i].TargetMember == "_localArmorVersion"
            )
            {
                armorVersionStore = i;
                break;
            }
        }
        Check.True(
            "NotifyLocalArmorChanged increments the armor version only after the armor category check",
            categoryCall >= 0 && armorVersionStore > categoryCall
        );
        Check.True(
            "ArmorBiomeScore exposes event-driven refresh request and consume methods",
            armorBiome.Methods.Any(m =>
                m.Name == "RequestLocalArmorRefresh"
                && m.ReturnType == "void"
                && m.Parameters.Count == 0
                && (m.Attributes & System.Reflection.MethodAttributes.Static) != 0
            )
                && armorBiome.Methods.Any(m =>
                    m.Name == "ConsumeLocalArmorRefresh"
                    && m.ReturnType == "bool"
                    && m.Parameters.Count == 0
                    && (m.Attributes & System.Reflection.MethodAttributes.Static) != 0
                )
        );
        var requestArmorRefresh = mod.DecodeIl(ArmorBiomeScoreType, "RequestLocalArmorRefresh");
        Check.True(
            "RequestLocalArmorRefresh sets the pending flag and never requests an index rebuild or a source scan",
            requestArmorRefresh.Any(i =>
                i.OpCode == "stsfld"
                && i.TargetType == ArmorBiomeScoreType
                && i.TargetMember == "_localArmorRefreshPending"
            )
                && !HasCall(requestArmorRefresh, ArmorBiomeScoreType, "RequestIndexRebuild")
                && !HasCall(requestArmorRefresh, ArmorBiomeScoreType, "FindIndexSources")
                && !HasCall(requestArmorRefresh, "UnityEngine.Resources", "FindObjectsOfTypeAll")
        );
        var consumeArmorRefresh = mod.DecodeIl(ArmorBiomeScoreType, "ConsumeLocalArmorRefresh");
        Check.True(
            "ConsumeLocalArmorRefresh reads and clears the pending flag",
            HasField(consumeArmorRefresh, ArmorBiomeScoreType, "_localArmorRefreshPending")
                && consumeArmorRefresh.Any(i =>
                    i.OpCode == "stsfld"
                    && i.TargetType == ArmorBiomeScoreType
                    && i.TargetMember == "_localArmorRefreshPending"
                )
        );
        var crownInvalidate = mod.DecodeIl(CrownEquipmentType, "Invalidate");
        Check.True(
            "CrownEquipment.Invalidate removes the character from the crown cache",
            HasField(crownInvalidate, CrownEquipmentType, "Cache")
                && crownInvalidate.Any(i => i.OpCode == "callvirt" && i.TargetMember == "Remove")
        );
        var armorLogEntry = mod.DecodeIl(ArmorBiomeScoreType, "LogArmorDetailsIfEnabled", 1);
        Check.True(
            "armor ingredient logging is gated by the ArmorIngredientLogs config entry",
            HasCall(armorLogEntry, ArmorBiomeConfigType, "IsArmorLogsEnabled")
                && HasCall(armorLogEntry, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && HasField(armorLogEntry, ArmorBiomeScoreType, "_localArmorVersion")
                && HasField(armorLogEntry, ArmorBiomeScoreType + "/ArmorLogState", "ArmorVersion")
                && HasField(armorLogEntry, ArmorBiomeScoreType + "/ArmorLogState", "Order")
        );
        int logVersionIndex = armorLogEntry
            .ToList()
            .FindIndex(i =>
                (i.OpCode == "ldsfld" || i.OpCode == "ldfld")
                && i.TargetType == ArmorBiomeScoreType
                && i.TargetMember == "_localArmorVersion"
            );
        Check.True(
            "armor ingredient logging reads the armor version before requesting the armor result",
            logVersionIndex >= 0
                && IndexOfCall(armorLogEntry, ArmorBiomeScoreType, "GetPlayerArmorResult")
                    > logVersionIndex
        );
        var isArmorLogsEnabled = mod.DecodeIl(ArmorBiomeConfigType, "IsArmorLogsEnabled");
        Check.True(
            "IsArmorLogsEnabled reads the separate ArmorIngredientLogs option",
            HasCall(isArmorLogsEnabled, ArmorBiomeConfigType, "get_ArmorIngredientLogs")
        );
        var armorLog = mod.DecodeIl(ArmorBiomeScoreType, "LogArmorDetailsIfEnabled", 2);
        Check.True(
            "armor ingredient logging formats each piece and the summary with the armor category",
            HasCall(armorLog, ArmorBiomeDiagnosticRulesType, "FormatArmorPiece")
                && HasCall(armorLog, ArmorBiomeDiagnosticRulesType, "FormatArmorSummary")
                && HasCall(armorLog, BiomeRulesType, "GetRank")
                && HasCall(armorLog, ArmorBiomeConfigType, "get_ActiveOrder")
                && HasCall(armorLog, "BepInEx.Logging.ManualLogSource", "LogInfo")
        );
        Check.True(
            "armor ingredient logging writes only log lines and no targeting or timer fields",
            !HasCall(armorLog, EnemyFearType, "ClearTarget")
                && !HasCall(armorLog, EnemyFearType, "EnsureTarget")
                && !HasCall(armorLog, EnemyFearType, "CalmDown")
                && !HasCall(armorLog, "BaseAI", "SetAlerted")
                && !armorLog.Any(i =>
                    i.OpCode == "stfld" && (i.TargetType == "MonsterAI" || i.TargetType == "BaseAI")
                )
        );
        Check.True(
            "armor ingredient logging keeps one line set per player state and skips repeated identical lines",
            HasField(armorLog, ArmorBiomeScoreType, "ArmorLogStates")
                && HasField(armorLog, ArmorBiomeScoreType + "/ArmorLogState", "Signature")
                && HasField(armorLog, ArmorBiomeScoreType + "/ArmorLogState", "Generation")
                && armorLog.Any(i => i.OpCode == "callvirt" && i.TargetMember == "GetOrCreateValue")
                && HasCall(armorLog, "System.String", "Equals")
        );
    }

    private static void VerifyBiomeMessage(AssemblyMetadata game, AssemblyMetadata mod)
    {
        Check.True(
            "MessageHud and MessageType types exist",
            game.HasType("MessageHud") && game.HasType("MessageHud/MessageType")
        );
        TypeData hud = game.GetType("MessageHud");
        Check.True(
            "MessageHud exposes instance and ShowMessage(MessageType, string, int, Sprite, bool, bool)",
            hud.Methods.Any(method =>
                method.Name == "get_instance"
                && method.ReturnType == "MessageHud"
                && method.Parameters.Count == 0
            )
                && hud.Methods.Any(method =>
                    method.Name == "ShowMessage"
                    && method.ReturnType == "void"
                    && method.Parameters.Count == 6
                    && method.Parameters[0].Type == "MessageHud/MessageType"
                    && method.Parameters[1].Type == "string"
                    && method.Parameters[2].Type == "int"
                    && method.Parameters[3].Type == "UnityEngine.Sprite"
                    && method.Parameters[4].Type == "bool"
                    && method.Parameters[5].Type == "bool"
                )
        );
        Check.True(
            "Menu exposes static IsActive() for the pause overlay",
            game.HasType("Menu")
                && game.GetType("Menu")
                    .Methods.Any(method =>
                        method.Name == "IsActive"
                        && method.ReturnType == "bool"
                        && method.Parameters.Count == 0
                        && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                    )
        );
        Check.True(
            "ArmorBiomeConfig exposes the ChangeMessage and PauseMessage entries and readers",
            mod.GetType(ArmorBiomeConfigType)
                .Methods.Any(method =>
                    method.Name == "get_ChangeMessage"
                    && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    && method.ReturnType.Contains("bool", StringComparison.Ordinal)
                )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "get_PauseMessage"
                        && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                        && method.ReturnType.Contains("bool", StringComparison.Ordinal)
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "IsChangeMessageEnabled"
                        && method.ReturnType == "bool"
                        && method.Parameters.Count == 0
                        && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "IsPauseMessageEnabled"
                        && method.ReturnType == "bool"
                        && method.Parameters.Count == 0
                        && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                    )
        );
        var isChangeMessageEnabled = mod.DecodeIl(ArmorBiomeConfigType, "IsChangeMessageEnabled");
        var isPauseMessageEnabled = mod.DecodeIl(ArmorBiomeConfigType, "IsPauseMessageEnabled");
        Check.True(
            "IsChangeMessageEnabled reads ArmorBiomeChangeMessage",
            HasCall(isChangeMessageEnabled, ArmorBiomeConfigType, "get_ChangeMessage")
        );
        Check.True(
            "IsPauseMessageEnabled reads ArmorBiomePauseMessage",
            HasCall(isPauseMessageEnabled, ArmorBiomeConfigType, "get_PauseMessage")
        );
        Check.True(
            "ArmorBiomeConfig exposes the LocalizedNames entry and mode reader",
            mod.GetType(ArmorBiomeConfigType)
                .Methods.Any(method =>
                    method.Name == "get_LocalizedNames"
                    && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    && method.ReturnType.Contains("string", StringComparison.Ordinal)
                )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "GetBiomeNamesMode"
                        && method.ReturnType == "string"
                        && method.Parameters.Count == 0
                        && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                    )
        );
        var getBiomeNamesMode = mod.DecodeIl(ArmorBiomeConfigType, "GetBiomeNamesMode");
        Check.True(
            "GetBiomeNamesMode reads ArmorBiomeLocalizedNames and normalizes through ArmorBiomeNameRules",
            HasCall(getBiomeNamesMode, ArmorBiomeConfigType, "get_LocalizedNames")
                && HasCall(getBiomeNamesMode, ArmorBiomeNameRulesType, "NormalizeMode")
        );
        Check.True(
            "ArmorBiomeConfig exposes message text entries and readers",
            mod.GetType(ArmorBiomeConfigType)
                .Methods.Any(method =>
                    method.Name == "get_NonAggressiveMessage"
                    && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    && method.ReturnType.Contains("string", StringComparison.Ordinal)
                )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "get_AggressiveMessage"
                        && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                        && method.ReturnType.Contains("string", StringComparison.Ordinal)
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "GetNonAggressiveMessage"
                        && method.ReturnType == "string"
                        && method.Parameters.Count == 0
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "GetAggressiveMessage"
                        && method.ReturnType == "string"
                        && method.Parameters.Count == 0
                    )
        );
        var getNonAggressiveMessage = mod.DecodeIl(ArmorBiomeConfigType, "GetNonAggressiveMessage");
        var getAggressiveMessage = mod.DecodeIl(ArmorBiomeConfigType, "GetAggressiveMessage");
        Check.True(
            "GetNonAggressiveMessage and GetAggressiveMessage read the configured entries",
            HasCall(getNonAggressiveMessage, ArmorBiomeConfigType, "get_NonAggressiveMessage")
                && HasCall(getAggressiveMessage, ArmorBiomeConfigType, "get_AggressiveMessage")
        );
        Check.True(
            "ArmorBiomeConfig exposes pause message coordinate, font size and width entries and readers",
            mod.GetType(ArmorBiomeConfigType)
                .Methods.Any(method =>
                    method.Name == "get_PauseMessageX"
                    && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "get_PauseMessageY"
                        && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "get_PauseMessageFontSize"
                        && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "get_PauseMessageWidth"
                        && method.ReturnType.Contains("ConfigEntry", StringComparison.Ordinal)
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "GetPauseMessageX"
                        && method.ReturnType == "int"
                        && method.Parameters.Count == 0
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "GetPauseMessageY"
                        && method.ReturnType == "int"
                        && method.Parameters.Count == 0
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "GetPauseMessageFontSize"
                        && method.ReturnType == "int"
                        && method.Parameters.Count == 0
                    )
                && mod.GetType(ArmorBiomeConfigType)
                    .Methods.Any(method =>
                        method.Name == "GetPauseMessageWidth"
                        && method.ReturnType == "int"
                        && method.Parameters.Count == 0
                    )
        );
        var getPauseX = mod.DecodeIl(ArmorBiomeConfigType, "GetPauseMessageX");
        var getPauseY = mod.DecodeIl(ArmorBiomeConfigType, "GetPauseMessageY");
        var getPauseFontSize = mod.DecodeIl(ArmorBiomeConfigType, "GetPauseMessageFontSize");
        var getPauseWidth = mod.DecodeIl(ArmorBiomeConfigType, "GetPauseMessageWidth");
        Check.True(
            "GetPauseMessageX, GetPauseMessageY, GetPauseMessageFontSize and GetPauseMessageWidth read the configured entries",
            HasCall(getPauseX, ArmorBiomeConfigType, "get_PauseMessageX")
                && HasCall(getPauseY, ArmorBiomeConfigType, "get_PauseMessageY")
                && HasCall(getPauseFontSize, ArmorBiomeConfigType, "get_PauseMessageFontSize")
                && HasCall(getPauseWidth, ArmorBiomeConfigType, "get_PauseMessageWidth")
        );
        var isChangeMessageActive = mod.DecodeIl(ArmorBiomeScoreType, "IsChangeMessageActive");
        var isPauseMessageActive = mod.DecodeIl(ArmorBiomeScoreType, "IsPauseMessageActive");
        var isArmorMethodActive = mod.DecodeIl(ArmorBiomeScoreType, "IsArmorMethodActive");
        Check.True(
            "IsChangeMessageActive gates on ArmorBiomeChangeMessage and the shared ArmorBiome gates",
            HasCall(isChangeMessageActive, ArmorBiomeConfigType, "IsChangeMessageEnabled")
                && HasCall(isChangeMessageActive, ArmorBiomeScoreType, "IsArmorMethodActive")
        );
        Check.True(
            "IsPauseMessageActive gates on ArmorBiomePauseMessage and the shared ArmorBiome gates",
            HasCall(isPauseMessageActive, ArmorBiomeConfigType, "IsPauseMessageEnabled")
                && HasCall(isPauseMessageActive, ArmorBiomeScoreType, "IsArmorMethodActive")
        );
        Check.True(
            "IsArmorMethodActive gates on ScoreMethod ArmorBiome and active mod",
            HasCall(isArmorMethodActive, ScoringConfigType, "get_Method")
                && HasCall(
                    isArmorMethodActive,
                    "WeakEnemiesIgnoreYou.ScoringMethodRules",
                    "NameMatches"
                )
                && HasCall(isArmorMethodActive, EnemyFearType, "IsActiveFor")
        );
        var formatBiomeMessage = mod.DecodeIl(ArmorBiomeScoreType, "FormatBiomeMessage");
        Check.True(
            "ArmorBiomeScore.FormatBiomeMessage uses current armor, order, margin and message templates",
            HasCall(formatBiomeMessage, BiomeRulesType, "GetRank")
                && HasCall(formatBiomeMessage, ArmorBiomeConfigType, "GetMargin")
                && HasCall(formatBiomeMessage, ArmorBiomeConfigType, "get_ActiveOrder")
                && HasCall(formatBiomeMessage, ArmorBiomeConfigType, "GetNonAggressiveMessage")
                && HasCall(formatBiomeMessage, ArmorBiomeConfigType, "GetAggressiveMessage")
                && HasCall(
                    formatBiomeMessage,
                    "WeakEnemiesIgnoreYou.ArmorBiomeMessageRules",
                    "FormatBiomeMessage"
                )
        );
        Check.True(
            "ArmorBiomeScore.FormatBiomeMessage selects the biome name formatter from ArmorBiomeLocalizedNames",
            HasCall(formatBiomeMessage, ArmorBiomeConfigType, "GetBiomeNamesMode")
                && formatBiomeMessage.Any(i =>
                    i.TargetType == BiomeCatalogType && i.TargetMember == "GetEnglishBiomeName"
                )
                && formatBiomeMessage.Any(i =>
                    i.TargetType == BiomeCatalogType && i.TargetMember == "GetLocalizedBiomeName"
                )
                && formatBiomeMessage.Any(i => i.StringValue == ArmorBiomeNameRules.EnglishMode)
                && formatBiomeMessage.Any(i => i.StringValue == ArmorBiomeNameRules.BiomeOrderMode)
        );
        Check.True(
            "ArmorBiomeScore exposes ShowArmorMessageIfEnabled(Character)",
            mod.GetType(ArmorBiomeScoreType)
                .Methods.Any(method =>
                    method.Name == "ShowArmorMessageIfEnabled"
                    && method.ReturnType == "void"
                    && method.Parameters.Count == 1
                    && method.Parameters[0].Type == "Character"
                    && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                )
        );
        var showMessage = mod.DecodeIl(ArmorBiomeScoreType, "ShowArmorMessageIfEnabled");
        Check.True(
            "ShowArmorMessageIfEnabled requires the local player and active armor-change message",
            HasField(showMessage, "Player", "m_localPlayer")
                && HasCall(showMessage, ArmorBiomeScoreType, "IsChangeMessageActive")
        );
        Check.True(
            "ShowArmorMessageIfEnabled retries on the next Update when MessageHud is not ready",
            HasCall(showMessage, ArmorBiomeScoreType, "RequestLocalArmorRefresh")
        );
        Check.True(
            "ShowArmorMessageIfEnabled detects equipped armor changes with a per-player signature",
            HasCall(showMessage, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && HasCall(showMessage, ArmorBiomeScoreType, "GetArmorSignature")
                && HasField(showMessage, ArmorBiomeScoreType, "ArmorMessageStates")
                && HasField(showMessage, ArmorBiomeScoreType, "_localArmorVersion")
                && HasField(showMessage, ArmorBiomeScoreType + "/ArmorMessageState", "Signature")
                && HasField(showMessage, ArmorBiomeScoreType + "/ArmorMessageState", "Generation")
                && HasField(showMessage, ArmorBiomeScoreType + "/ArmorMessageState", "ArmorVersion")
                && HasCall(showMessage, "System.String", "Equals")
        );
        int messageVersionIndex = showMessage
            .ToList()
            .FindIndex(i =>
                (i.OpCode == "ldsfld" || i.OpCode == "ldfld")
                && i.TargetType == ArmorBiomeScoreType
                && i.TargetMember == "_localArmorVersion"
            );
        Check.True(
            "ShowArmorMessageIfEnabled reads the armor version before requesting the armor result",
            messageVersionIndex >= 0
                && IndexOfCall(showMessage, ArmorBiomeScoreType, "GetPlayerArmorResult")
                    > messageVersionIndex
        );
        Check.True(
            "ShowArmorMessageIfEnabled formats the biome message and shows it through MessageHud",
            HasCall(showMessage, ArmorBiomeScoreType, "FormatBiomeMessage")
                && HasCall(showMessage, "MessageHud", "get_instance")
                && HasCall(showMessage, "MessageHud", "ShowMessage")
        );
        var armorSignature = mod.DecodeIl(ArmorBiomeScoreType, "GetArmorSignature");
        Check.True(
            "GetArmorSignature includes the live message settings so template, margin, biome order and name mode changes refresh the message",
            HasCall(
                armorSignature,
                "WeakEnemiesIgnoreYou.ArmorBiomeMessageRules",
                "GetArmorMessageSignature"
            ) && HasCall(armorSignature, ArmorBiomeConfigType, "GetChangeMessageSignature")
        );
        Check.True(
            "ShowArmorMessageIfEnabled only shows a message and never changes targeting",
            !HasCall(showMessage, EnemyFearType, "ClearTarget")
                && !HasCall(showMessage, EnemyFearType, "EnsureTarget")
                && !HasCall(showMessage, EnemyFearType, "CalmDown")
                && !HasCall(showMessage, "BaseAI", "SetAlerted")
                && !showMessage.Any(i =>
                    i.OpCode == "stfld" && (i.TargetType == "MonsterAI" || i.TargetType == "BaseAI")
                )
        );
        var update = mod.DecodeIl(PluginType, "Update");
        Check.True(
            "Update runs the armor biome message only after a pending armor refresh",
            HasCall(update, ArmorBiomeScoreType, "ConsumeLocalArmorRefresh")
                && HasCall(update, ArmorBiomeScoreType, "ShowArmorMessageIfEnabled")
                && HasCall(update, ArmorBiomeScoreType, "RefreshPauseMessage")
                && HasField(update, "Player", "m_localPlayer")
                && !HasCall(update, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && !HasCall(update, ArmorBiomeScoreType, "GetActiveBiomeMessage")
        );
        int consumeRefreshIndex = IndexOfCall(
            update,
            ArmorBiomeScoreType,
            "ConsumeLocalArmorRefresh"
        );
        int logArmorIndex = IndexOfCall(update, ArmorBiomeScoreType, "LogArmorDetailsIfEnabled");
        int showArmorIndex = IndexOfCall(update, ArmorBiomeScoreType, "ShowArmorMessageIfEnabled");
        int pauseRefreshIndex = IndexOfCall(update, ArmorBiomeScoreType, "RefreshPauseMessage");
        Check.True(
            "Update checks the pending armor refresh before the armor log, message and pause message",
            consumeRefreshIndex >= 0
                && logArmorIndex > consumeRefreshIndex
                && showArmorIndex > consumeRefreshIndex
                && pauseRefreshIndex > consumeRefreshIndex
        );
        bool hasPendingSkipBranch = false;
        for (int i = consumeRefreshIndex + 1; i >= 0 && i < update.Count && i < logArmorIndex; i++)
        {
            if (update[i].OpCode.StartsWith("brfalse", StringComparison.Ordinal))
                hasPendingSkipBranch = true;
        }
        Check.True(
            "Update skips the armor log and message when the pending flag is false",
            consumeRefreshIndex >= 0 && hasPendingSkipBranch
        );
        var armorMethodLogFields = mod.DecodeIl(ArmorBiomeMethodType, "FormatLogFields");
        Check.True(
            "FormatLogFields includes ArmorBiomeChangeMessage",
            armorMethodLogFields.Any(i =>
                i.StringValue != null && i.StringValue.Contains("ArmorBiomeChangeMessage=")
            ) && HasCall(armorMethodLogFields, ArmorBiomeConfigType, "IsChangeMessageEnabled")
        );
        Check.True(
            "FormatLogFields includes ArmorBiomePauseMessage",
            armorMethodLogFields.Any(i =>
                i.StringValue != null && i.StringValue.Contains("ArmorBiomePauseMessage=")
            ) && HasCall(armorMethodLogFields, ArmorBiomeConfigType, "IsPauseMessageEnabled")
        );
        Check.True(
            "FormatLogFields includes ArmorBiomeLocalizedNames",
            armorMethodLogFields.Any(i =>
                i.StringValue != null && i.StringValue.Contains("ArmorBiomeLocalizedNames=")
            ) && HasCall(armorMethodLogFields, ArmorBiomeConfigType, "GetBiomeNamesMode")
        );
        Check.True(
            "BiomeCatalog exposes GetEnglishBiomeName(string)",
            mod.HasType(BiomeCatalogType)
                && mod.GetType(BiomeCatalogType)
                    .Methods.Any(method =>
                        method.Name == "GetEnglishBiomeName"
                        && method.ReturnType == "string"
                        && method.Parameters.Count == 1
                        && method.Parameters[0].Type == "string"
                        && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                    )
        );
        var englishBiomeName = mod.DecodeIl(BiomeCatalogType, "GetEnglishBiomeName");
        Check.True(
            "BiomeCatalog.GetEnglishBiomeName builds the biome_ key, reads cached English names and falls back",
            englishBiomeName.Any(i =>
                i.StringValue != null && i.StringValue.Contains("biome_", StringComparison.Ordinal)
            )
                && HasCall(englishBiomeName, BiomeCatalogType, "GetEnglishBiomeNames")
                && englishBiomeName.Any(i => i.TargetMember == "TryGetValue")
        );
        var englishBiomeNames = mod.DecodeIl(BiomeCatalogType, "GetEnglishBiomeNames");
        Check.True(
            "BiomeCatalog.GetEnglishBiomeNames loads the game localization asset and parses English names once",
            englishBiomeNames.Any(i => i.StringValue == "localization")
                && HasCall(englishBiomeNames, "UnityEngine.Resources", "Load")
                && HasCall(englishBiomeNames, BiomeCatalogType, "ParseEnglishBiomeNames")
        );
        var parseEnglishBiomeNames = mod.DecodeIl(BiomeCatalogType, "ParseEnglishBiomeNames");
        var findEnglishColumn = mod.DecodeIl(BiomeCatalogType, "FindEnglishColumn");
        var addEnglishBiomeName = mod.DecodeIl(BiomeCatalogType, "AddEnglishBiomeName");
        Check.True(
            "BiomeCatalog.ParseEnglishBiomeNames reads the English column and biome_ rows",
            HasCall(parseEnglishBiomeNames, BiomeCatalogType, "FindEnglishColumn")
                && HasCall(parseEnglishBiomeNames, BiomeCatalogType, "AddEnglishBiomeName")
                && findEnglishColumn.Any(i => i.StringValue == "English")
                && addEnglishBiomeName.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("biome_", StringComparison.Ordinal)
                )
        );
        Check.True(
            "BiomeCatalog exposes GetLocalizedBiomeName(string)",
            mod.HasType(BiomeCatalogType)
                && mod.GetType(BiomeCatalogType)
                    .Methods.Any(method =>
                        method.Name == "GetLocalizedBiomeName"
                        && method.ReturnType == "string"
                        && method.Parameters.Count == 1
                        && method.Parameters[0].Type == "string"
                        && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                    )
        );
        string guiUtilsPath = Path.Combine(
            Path.GetDirectoryName(game.Path) ?? "",
            "assembly_guiutils.dll"
        );
        Check.True("game assembly_guiutils.dll exists", File.Exists(guiUtilsPath), guiUtilsPath);
        if (File.Exists(guiUtilsPath))
        {
            using AssemblyMetadata guiUtils = new AssemblyMetadata(guiUtilsPath);
            Check.True(
                "game Localization type exposes static instance and Localize(string)",
                guiUtils.HasType("Localization")
                    && guiUtils
                        .GetType("Localization")
                        .Methods.Any(method =>
                            method.Name == "get_instance"
                            && method.ReturnType == "Localization"
                            && method.Parameters.Count == 0
                            && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                        )
                    && guiUtils
                        .GetType("Localization")
                        .Methods.Any(method =>
                            method.Name == "Localize"
                            && method.ReturnType == "string"
                            && method.Parameters.Count == 1
                            && method.Parameters[0].Type == "string"
                        )
            );
        }
        var localizedBiomeName = mod.DecodeIl(BiomeCatalogType, "GetLocalizedBiomeName");
        Check.True(
            "BiomeCatalog.GetLocalizedBiomeName uses Valheim Localization with the $biome_ key and falls back on missing keys",
            HasCall(localizedBiomeName, "Localization", "get_instance")
                && HasCall(localizedBiomeName, "Localization", "Localize")
                && localizedBiomeName.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("biome_", StringComparison.Ordinal)
                )
                && localizedBiomeName.Any(i => i.StringValue == "[")
                && localizedBiomeName.Any(i => i.StringValue == "]")
        );
        Check.True(
            "ArmorBiomeScore exposes GetActiveBiomeMessage(Character)",
            mod.GetType(ArmorBiomeScoreType)
                .Methods.Any(method =>
                    method.Name == "GetActiveBiomeMessage"
                    && method.ReturnType == "string"
                    && method.Parameters.Count == 1
                    && method.Parameters[0].Type == "Character"
                    && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                )
        );
        var activeMessage = mod.DecodeIl(ArmorBiomeScoreType, "GetActiveBiomeMessage");
        Check.True(
            "GetActiveBiomeMessage returns the current pause message only for the active local player",
            HasField(activeMessage, "Player", "m_localPlayer")
                && HasCall(activeMessage, ArmorBiomeScoreType, "IsPauseMessageActive")
                && HasCall(activeMessage, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && HasCall(activeMessage, ArmorBiomeScoreType, "FormatBiomeMessage")
        );
        var refreshPause = mod.DecodeIl(ArmorBiomeScoreType, "RefreshPauseMessage");
        Check.True(
            "RefreshPauseMessage recomputes and stores the pause message through GetActiveBiomeMessage",
            HasCall(refreshPause, ArmorBiomeScoreType, "GetActiveBiomeMessage")
                && refreshPause.Any(i =>
                    i.OpCode == "stsfld"
                    && i.TargetType == ArmorBiomeScoreType
                    && i.TargetMember == "_pauseBiomeMessage"
                )
        );
        Check.True(
            "ArmorBiomeScore exposes GetCachedBiomeMessage(Character)",
            mod.GetType(ArmorBiomeScoreType)
                .Methods.Any(method =>
                    method.Name == "GetCachedBiomeMessage"
                    && method.ReturnType == "string"
                    && method.Parameters.Count == 1
                    && method.Parameters[0].Type == "Character"
                    && (method.Attributes & System.Reflection.MethodAttributes.Static) != 0
                )
        );
        var cachedMessage = mod.DecodeIl(ArmorBiomeScoreType, "GetCachedBiomeMessage");
        Check.True(
            "GetCachedBiomeMessage returns the cached pause text for the local player without recomputing it",
            HasField(cachedMessage, "Player", "m_localPlayer")
                && HasField(cachedMessage, ArmorBiomeScoreType, "_pauseBiomeMessage")
                && !HasCall(cachedMessage, ArmorBiomeScoreType, "IsPauseMessageActive")
                && !HasCall(cachedMessage, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && !HasCall(cachedMessage, ArmorBiomeScoreType, "FormatBiomeMessage")
        );
        Check.True(
            "Plugin exposes OnGUI for the pause overlay",
            mod.GetType(PluginType)
                .Methods.Any(method =>
                    method.Name == "OnGUI"
                    && method.ReturnType == "void"
                    && method.Parameters.Count == 0
                    && (method.Attributes & System.Reflection.MethodAttributes.Static) == 0
                )
        );
        var onGui = mod.DecodeIl(PluginType, "OnGUI");
        Check.True(
            "OnGUI draws the cached biome message only while the pause menu is active",
            HasCall(onGui, "UnityEngine.Event", "get_current")
                && HasField(onGui, "Player", "m_localPlayer")
                && HasCall(onGui, "Menu", "IsActive")
                && HasCall(onGui, ArmorBiomeScoreType, "GetCachedBiomeMessage")
                && !HasCall(onGui, ArmorBiomeScoreType, "GetActiveBiomeMessage")
                && !HasCall(onGui, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && !HasCall(onGui, ArmorBiomeScoreType, "IsPauseMessageActive")
                && HasCall(onGui, ArmorBiomeConfigType, "GetPauseMessageX")
                && HasCall(onGui, ArmorBiomeConfigType, "GetPauseMessageY")
                && HasCall(onGui, ArmorBiomeConfigType, "GetPauseMessageFontSize")
                && HasCall(onGui, ArmorBiomeConfigType, "GetPauseMessageWidth")
                && HasCall(onGui, "UnityEngine.GUI", "Label")
        );
        Check.True(
            "OnGUI applies the configured pause message font size to its GUIStyle",
            onGui.Any(i =>
                i.TargetType == "UnityEngine.GUIStyle" && i.TargetMember == "set_fontSize"
            )
        );
        int wordWrapIndex = -1;
        for (int i = 0; i < onGui.Count; i++)
        {
            if (
                onGui[i].TargetType == "UnityEngine.GUIStyle"
                && onGui[i].TargetMember == "set_wordWrap"
            )
            {
                wordWrapIndex = i;
                break;
            }
        }
        Check.True(
            "OnGUI keeps automatic word wrap with the configured pause message width",
            wordWrapIndex > 0 && onGui[wordWrapIndex - 1].OpCode == "ldc.i4.1"
        );
        Check.True(
            "OnGUI only draws the pause message and never changes targeting",
            !HasCall(onGui, EnemyFearType, "ClearTarget")
                && !HasCall(onGui, EnemyFearType, "EnsureTarget")
                && !HasCall(onGui, EnemyFearType, "CalmDown")
                && !HasCall(onGui, "BaseAI", "SetAlerted")
                && !onGui.Any(i =>
                    i.OpCode == "stfld" && (i.TargetType == "MonsterAI" || i.TargetType == "BaseAI")
                )
        );
    }

    private static bool HasBind(
        IReadOnlyList<IlInstruction> il,
        string section,
        string key,
        bool expectFalse
    )
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].StringValue != section)
                continue;
            for (int j = i + 1; j < il.Count; j++)
            {
                if (il[j].StringValue == key)
                {
                    for (int k = j + 1; k < il.Count; k++)
                    {
                        if (il[k].OpCode == "call" && il[k].TargetMember == "Bind")
                            break;
                        if (expectFalse && il[k].OpCode == "ldc.i4.0")
                            return true;
                    }
                }
                if (il[j].OpCode == "call" && il[j].TargetMember == "Bind")
                    break;
            }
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
}
