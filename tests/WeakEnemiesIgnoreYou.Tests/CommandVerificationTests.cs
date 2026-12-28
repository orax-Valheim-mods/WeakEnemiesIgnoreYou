using System.Reflection;

namespace WeakEnemiesIgnoreYou.Tests;

/// <summary>
/// Verifies the configurable console command and its subcommands: Valheim's
/// Terminal command registry, the [Commands] config bindings, the dynamic
/// command name refresh on load/reload/unload, help dispatch, the pure report
/// formatting calls and the absence of any targeting side effects.
/// </summary>
internal static class CommandVerificationTests
{
    private const string PluginType = "WeakEnemiesIgnoreYou.WeakEnemiesIgnoreYou";
    private const string ConsoleCommandsType = "WeakEnemiesIgnoreYou.ConsoleCommands";
    private const string CommandRulesType = "WeakEnemiesIgnoreYou.CommandRules";
    private const string CommandConfigType = "WeakEnemiesIgnoreYou.CommandConfig";
    private const string ArmorBiomeScoreType = "WeakEnemiesIgnoreYou.ArmorBiomeScore";
    private const string ScoringConfigType = "WeakEnemiesIgnoreYou.ScoringConfig";
    private const string ScoringMethodRulesType = "WeakEnemiesIgnoreYou.ScoringMethodRules";
    private const string ArmorBiomeConfigType = "WeakEnemiesIgnoreYou.ArmorBiomeConfig";
    private const string TerminalCommandType = "Terminal/ConsoleCommand";
    private const string ConsoleEventArgsType = "Terminal/ConsoleEventArgs";
    private const string EnemyFearType = "WeakEnemiesIgnoreYou.EnemyFear";

    public static void Run(string gameAssemblyPath, string modDllPath)
    {
        using AssemblyMetadata game = new AssemblyMetadata(gameAssemblyPath);
        using AssemblyMetadata mod = new AssemblyMetadata(modDllPath);
        Check.Group("console command game surface", () => VerifyGameSurface(game));
        Check.Group("console command configuration", () => VerifyConfiguration(mod));
        Check.Group("console command registration and handlers", () => VerifyHandlers(mod));
    }

    private static void VerifyGameSurface(AssemblyMetadata game)
    {
        Check.True("Terminal type exists", game.HasType("Terminal"));
        Check.True("Console type exists", game.HasType("Console"));
        Check.True(
            "Terminal console command types exist",
            game.HasType(TerminalCommandType) && game.HasType(ConsoleEventArgsType)
        );
        if (
            !game.HasType("Terminal")
            || !game.HasType("Console")
            || !game.HasType(TerminalCommandType)
        )
            return;

        TypeData terminal = game.GetType("Terminal");
        Check.True(
            "Terminal exposes the static commands dictionary",
            terminal.Fields.Any(field =>
                field.Name == "commands"
                && (field.Attributes & FieldAttributes.Static) != 0
                && field.Type.Contains(
                    "Dictionary`2<string, Terminal/ConsoleCommand>",
                    StringComparison.Ordinal
                )
            )
        );

        TypeData console = game.GetType("Console");
        Check.True(
            "Console derives from Terminal and exposes instance and Print",
            console.BaseType == "Terminal"
                && console.Methods.Any(method =>
                    method.Name == "get_instance" && method.ReturnType == "Console"
                )
                && console.Methods.Any(method =>
                    method.Name == "Print"
                    && method.ReturnType == "void"
                    && method.Parameters.Count == 1
                    && method.Parameters[0].Type == "string"
                )
        );

        TypeData command = game.GetType(TerminalCommandType);
        Check.True(
            "ConsoleCommand has a constructor taking name, description and ConsoleEvent action",
            command.Methods.Any(method =>
                method.Name == ".ctor"
                && method.Parameters.Count == 13
                && method.Parameters[0].Type == "string"
                && method.Parameters[1].Type == "string"
                && method.Parameters[2].Type == "Terminal/ConsoleEvent"
            )
        );
        var ctorIl = game.DecodeIl(TerminalCommandType, ".ctor");
        Check.True(
            "ConsoleCommand registers itself in Terminal.commands under the lower-case name",
            HasField(ctorIl, "Terminal", "commands")
                && ctorIl.Any(i => i.OpCode == "callvirt" && i.TargetMember == "ToLower")
                && ctorIl.Any(i => i.OpCode == "callvirt" && i.TargetMember == "set_Item")
        );

        var tryRunIl = game.DecodeIl("Terminal", "TryRunCommand");
        Check.True(
            "Terminal.TryRunCommand looks up the lower-case command and runs ConsoleCommand.RunAction",
            HasField(tryRunIl, "Terminal", "commands")
                && tryRunIl.Any(i => i.OpCode == "callvirt" && i.TargetMember == "ToLower")
                && HasCall(tryRunIl, TerminalCommandType, "RunAction")
        );
    }

    private static void VerifyConfiguration(AssemblyMetadata mod)
    {
        Check.True(
            "ConsoleCommands and CommandRules types exist",
            mod.HasType(ConsoleCommandsType) && mod.HasType(CommandRulesType)
        );

        TypeData plugin = mod.GetType(PluginType);
        Check.True(
            "plugin has one CommandName string config entry",
            plugin.Fields.Any(field =>
                field.Name == "CommandName"
                && field.Type.Contains("ConfigEntry", StringComparison.Ordinal)
                && field.Type.Contains("string", StringComparison.Ordinal)
            )
                && !plugin.Fields.Any(field =>
                    field.Name == "ArmorInfoCommand" || field.Name == "ArmorIngredientsCommand"
                )
        );

        var awake = mod.DecodeIl(PluginType, "Awake");
        Check.True(
            "Awake binds CommandName through CommandConfig",
            HasCall(awake, CommandConfigType, "BindCommandName")
        );
        var bindCommandName = mod.DecodeIl(CommandConfigType, "BindCommandName");
        Check.True(
            "CommandConfig.BindCommandName binds CommandName in Commands with default WeakEnemiesIgnoreYou",
            HasBindWithStringDefault(
                bindCommandName,
                "Commands",
                "CommandName",
                CommandRules.DefaultCommandName
            )
        );
        Check.True(
            "CommandName description documents subcommands, empty disable, single-word names and lowercase typing",
            bindCommandName.Any(i =>
                i.StringValue != null
                && i.StringValue.Contains("Console command name", StringComparison.Ordinal)
            )
                && bindCommandName.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains(
                        "help, armorinfo, armoringredients, biomes, scorevalues and scores",
                        StringComparison.Ordinal
                    )
                )
                && bindCommandName.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("Leave empty to disable", StringComparison.Ordinal)
                )
                && bindCommandName.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("one word without spaces", StringComparison.Ordinal)
                )
                && bindCommandName.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains(
                        "registered in lowercase; type it in lowercase in the console",
                        StringComparison.Ordinal
                    )
                )
        );
        Check.True(
            "Awake removes the old separate command name entries through TakeLegacyCommands",
            HasCall(awake, PluginType, "TakeLegacyCommands")
                && HasCall(
                    mod.DecodeIl(PluginType, "TakeLegacyCommands"),
                    CommandConfigType,
                    "RemoveLegacyEntries"
                )
        );
        var legacyCommands = mod.DecodeIl(CommandConfigType, "RemoveLegacyEntries");
        Check.True(
            "RemoveLegacyEntries removes ArmorInfoCommand and ArmorIngredientsCommand only when present",
            legacyCommands.Any(i => i.StringValue == "Commands")
                && legacyCommands.Any(i => i.StringValue == "ArmorInfoCommand")
                && legacyCommands.Any(i => i.StringValue == "ArmorIngredientsCommand")
                && HasCall(
                    legacyCommands,
                    "WeakEnemiesIgnoreYou.LegacyConfigMigration",
                    "RemoveEntriesIfExist"
                )
        );

        var update = mod.DecodeIl(PluginType, "Update");
        Check.True(
            "Awake and Update log the command config name on load and reload",
            awake.Any(i => i.StringValue != null && i.StringValue.Contains("CommandName="))
                && update.Any(i => i.StringValue != null && i.StringValue.Contains("CommandName="))
        );
        Check.True(
            "Awake registers the console command and OnDestroy unregisters it",
            HasCall(awake, ConsoleCommandsType, "Refresh")
                && HasCall(
                    mod.DecodeIl(PluginType, "OnDestroy"),
                    ConsoleCommandsType,
                    "UnregisterAll"
                )
        );
        Check.True(
            "Update refreshes the console command after a config reload",
            HasCall(update, ConsoleCommandsType, "Refresh")
        );

        TypeData armorBiome = mod.GetType(ArmorBiomeScoreType);
        Check.True(
            "ArmorBiomeScore exposes GetPlayerArmorReport(Player, bool)",
            armorBiome.Methods.Any(method =>
                method.Name == "GetPlayerArmorReport"
                && method.ReturnType.EndsWith("PlayerArmorResult", StringComparison.Ordinal)
                && method.Parameters.Count == 2
                && method.Parameters[0].Type == "Player"
                && method.Parameters[1].Type == "bool"
                && (method.Attributes & MethodAttributes.Static) != 0
            )
        );
        var report = mod.DecodeIl(ArmorBiomeScoreType, "GetPlayerArmorReport");
        Check.True(
            "ArmorBiomeScore.GetPlayerArmorReport forces a fresh detailed calculation with a rebuilt index and caches it",
            HasCall(report, ArmorBiomeScoreType, "RequestIndexRebuild")
                && HasCall(report, ArmorBiomeScoreType, "ComputePlayerBiome")
                && HasCall(report, ArmorBiomeScoreType, "GetPlayerArmorResult")
                && HasField(report, ArmorBiomeScoreType, "Cache")
                && HasField(report, ArmorBiomeScoreType + "/CachedBiome", "Result")
        );
    }

    private static void VerifyHandlers(AssemblyMetadata mod)
    {
        TypeData consoleCommands = mod.GetType(ConsoleCommandsType);
        Check.True(
            "ConsoleCommands exposes Refresh and UnregisterAll",
            consoleCommands.Methods.Any(method =>
                method.Name == "Refresh"
                && method.ReturnType == "void"
                && method.Parameters.Count == 0
                && (method.Attributes & MethodAttributes.Static) != 0
            )
                && consoleCommands.Methods.Any(method =>
                    method.Name == "UnregisterAll"
                    && method.ReturnType == "void"
                    && method.Parameters.Count == 0
                    && (method.Attributes & MethodAttributes.Static) != 0
                )
        );

        var refresh = mod.DecodeIl(ConsoleCommandsType, "Refresh");
        Check.True(
            "Refresh reads the configurable command name, computes its display name and applies the command",
            HasField(refresh, PluginType, "CommandName")
                && HasCall(refresh, CommandRulesType, "GetDisplayCommandName")
                && HasCall(refresh, ConsoleCommandsType, "ApplyCommand")
        );

        var apply = mod.DecodeIl(ConsoleCommandsType, "ApplyCommand");
        Check.True(
            "ApplyCommand resolves the registration action through CommandRules.ResolveRegistration",
            HasCall(apply, CommandRulesType, "ResolveRegistration")
        );
        Check.True(
            "ApplyCommand unregisters the existing command when disabling or renaming",
            HasCall(apply, ConsoleCommandsType, "Unregister")
        );
        Check.True(
            "ApplyCommand protects existing commands and registers a Terminal.ConsoleCommand",
            HasField(apply, "Terminal", "commands")
                && apply.Any(i => i.OpCode == "callvirt" && i.TargetMember == "ContainsKey")
                && HasCall(apply, TerminalCommandType, ".ctor")
                && HasCall(apply, "BepInEx.Logging.ManualLogSource", "LogWarning")
                && apply.Any(i =>
                    i.StringValue != null
                    && i.StringValue.Contains("already exists", StringComparison.Ordinal)
                )
        );

        var unregister = mod.DecodeIl(ConsoleCommandsType, "Unregister");
        Check.True(
            "Unregister removes only the command instance registered by the mod",
            HasField(unregister, "Terminal", "commands")
                && unregister.Any(i => i.OpCode == "callvirt" && i.TargetMember == "TryGetValue")
                && unregister.Any(i => i.OpCode == "ceq")
                && unregister.Any(i => i.OpCode == "callvirt" && i.TargetMember == "Remove")
        );

        var onCommand = mod.DecodeIl(ConsoleCommandsType, "OnCommand");
        Check.True(
            "OnCommand resolves subcommands and routes help, armor reports, biome aggression and unknown output",
            HasField(onCommand, ConsoleEventArgsType, "Args")
                && HasCall(onCommand, CommandRulesType, "ResolveCommand")
                && HasCall(onCommand, ConsoleCommandsType, "PrintHelp")
                && HasCall(onCommand, ConsoleCommandsType, "PrintArmorReport")
                && HasCall(onCommand, ConsoleCommandsType, "PrintBiomeAggression")
                && HasCall(onCommand, ConsoleCommandsType, "PrintScoreValues")
                && HasCall(onCommand, ConsoleCommandsType, "PrintScores")
                && HasCall(onCommand, ConsoleCommandsType, "Print")
                && HasCall(onCommand, CommandRulesType, "FormatUnknownSubcommandOutput")
        );
        var printHelp = mod.DecodeIl(ConsoleCommandsType, "PrintHelp");
        Check.True(
            "PrintHelp uses CommandRules.FormatHelp with the configured display name",
            HasField(printHelp, ConsoleCommandsType, "_commandDisplayName")
                && HasCall(printHelp, CommandRulesType, "FormatHelp")
                && HasCall(printHelp, ConsoleCommandsType, "Print")
        );

        var printReport = mod.DecodeIl(ConsoleCommandsType, "PrintArmorReport");
        Check.True(
            "PrintArmorReport reads the local player and forces a fresh armor report",
            HasField(printReport, "Player", "m_localPlayer")
                && HasCall(printReport, ArmorBiomeScoreType, "GetPlayerArmorReport")
        );
        Check.True(
            "PrintArmorReport uses the report rules and current scoring settings",
            HasCall(printReport, CommandRulesType, "FormatArmorInfo")
                && HasCall(printReport, CommandRulesType, "FormatArmorIngredients")
                && HasCall(printReport, CommandRulesType, "FormatNoPlayer")
                && HasCall(printReport, ScoringConfigType, "get_Method")
                && HasCall(printReport, ArmorBiomeConfigType, "GetMargin")
                && HasCall(printReport, ArmorBiomeConfigType, "get_ActiveOrder")
                && HasCall(printReport, ConsoleCommandsType, "Print")
        );

        var printBiomeAggression = mod.DecodeIl(ConsoleCommandsType, "PrintBiomeAggression");
        Check.True(
            "PrintBiomeAggression requires ArmorBiome and prints the requirement otherwise",
            HasCall(printBiomeAggression, ScoringConfigType, "get_Method")
                && HasCall(printBiomeAggression, ScoringMethodRulesType, "NameMatches")
                && HasCall(printBiomeAggression, CommandRulesType, "FormatArmorBiomeRequired")
                && HasCall(printBiomeAggression, ConsoleCommandsType, "Print")
        );
        Check.True(
            "PrintBiomeAggression reads the local player, armor report and biome settings",
            HasField(printBiomeAggression, "Player", "m_localPlayer")
                && HasCall(printBiomeAggression, ArmorBiomeScoreType, "GetPlayerArmorReport")
                && HasCall(printBiomeAggression, CommandRulesType, "FormatNoPlayer")
                && HasCall(printBiomeAggression, ArmorBiomeConfigType, "GetMargin")
                && HasCall(printBiomeAggression, ArmorBiomeConfigType, "get_ActiveOrder")
                && HasCall(printBiomeAggression, CommandRulesType, "FormatBiomeAggression")
                && HasCall(printBiomeAggression, ConsoleCommandsType, "Print")
        );

        var printScoreValues = mod.DecodeIl(ConsoleCommandsType, "PrintScoreValues");
        Check.True(
            "PrintScoreValues reads the local player, gets the ScoreFormula placeholder values and prints them",
            HasField(printScoreValues, "Player", "m_localPlayer")
                && HasCall(printScoreValues, "WeakEnemiesIgnoreYou.GearScore", "GetScoreInputs")
                && HasCall(printScoreValues, CommandRulesType, "FormatNoPlayer")
                && HasCall(printScoreValues, CommandRulesType, "FormatScoreValues")
                && HasCall(printScoreValues, ConsoleCommandsType, "Print")
        );

        var printScores = mod.DecodeIl(ConsoleCommandsType, "PrintScores");
        Check.True(
            "PrintScores requires ScoreFormula and prints the requirement otherwise",
            HasCall(printScores, ScoringConfigType, "get_Method")
                && HasCall(printScores, ScoringMethodRulesType, "NameMatches")
                && HasCall(printScores, CommandRulesType, "FormatScoreFormulaRequired")
                && HasCall(printScores, ConsoleCommandsType, "Print")
        );
        Check.True(
            "PrintScores reads the local player and nearby enemies and prints their levels and scores",
            HasField(printScores, "Player", "m_localPlayer")
                && HasCall(printScores, CommandRulesType, "FormatNoPlayer")
                && HasCall(printScores, "Character", "GetAllCharacters")
                && HasCall(printScores, "BaseAI", "IsEnemy")
                && HasCall(printScores, "Character", "IsDead")
                && HasCall(printScores, "Character", "IsTamed")
                && HasCall(printScores, "Character", "GetLevel")
                && HasCall(printScores, "WeakEnemiesIgnoreYou.GearScore", "Get")
                && HasCall(printScores, CommandRulesType, "FormatScores")
                && HasCall(printScores, ConsoleCommandsType, "Print")
        );

        var print = mod.DecodeIl(ConsoleCommandsType, "Print");
        Check.True(
            "Print writes command lines to the in-game console and the BepInEx log",
            HasCall(print, "Console", "get_instance")
                && HasCall(print, "Console", "Print")
                && HasCall(print, "BepInEx.Logging.ManualLogSource", "LogInfo")
        );

        var methodsToCheck = new (string Name, IReadOnlyList<IlInstruction> Il)[]
        {
            ("Refresh", refresh),
            ("ApplyCommand", apply),
            ("Unregister", unregister),
            ("OnCommand", onCommand),
            ("PrintHelp", printHelp),
            ("PrintArmorReport", printReport),
            ("PrintBiomeAggression", printBiomeAggression),
            ("PrintScoreValues", printScoreValues),
            ("PrintScores", printScores),
            ("Print", print),
        };
        foreach ((string name, IReadOnlyList<IlInstruction> il) in methodsToCheck)
        {
            Check.True(
                $"console command method {name} does not change targeting",
                !HasCall(il, EnemyFearType, "ClearTarget")
                    && !HasCall(il, EnemyFearType, "EnsureTarget")
                    && !HasCall(il, EnemyFearType, "CalmDown")
                    && !HasCall(il, "BaseAI", "SetAlerted")
                    && !il.Any(i =>
                        i.OpCode == "stfld"
                        && (i.TargetType == "MonsterAI" || i.TargetType == "BaseAI")
                    )
            );
        }
    }

    private static bool HasBindWithStringDefault(
        IReadOnlyList<IlInstruction> il,
        string section,
        string key,
        string defaultValue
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
                        if (il[k].StringValue == defaultValue)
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
}
