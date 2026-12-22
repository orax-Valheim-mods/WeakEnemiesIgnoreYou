using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Registers the optional Valheim console command in Terminal.commands and
/// keeps it in sync with the configurable command name. The command dispatches
/// the help, armorinfo, armoringredients, biomes, scorevalues and scores subcommands and prints to
/// the in-game console and to the BepInEx log through the armor log category.
/// </summary>
internal static class ConsoleCommands
{
    private static Terminal.ConsoleCommand _command;
    private static string _registeredName;
    private static string _commandDisplayName;

    /// <summary>
    /// Reads the configured command name and registers, renames or removes the
    /// mod command. Called by Awake and after each config reload.
    /// </summary>
    public static void Refresh()
    {
        _commandDisplayName = CommandRules.GetDisplayCommandName(
            WeakEnemiesIgnoreYou.CommandName != null ? WeakEnemiesIgnoreYou.CommandName.Value : null
        );
        ApplyCommand(
            WeakEnemiesIgnoreYou.CommandName,
            "CommandName",
            "WeakEnemiesIgnoreYou armor and biome information command. Use the help subcommand for the subcommand list.",
            OnCommand,
            ref _command,
            ref _registeredName
        );
    }

    /// <summary>
    /// Removes the mod command from Terminal.commands. Called by OnDestroy so
    /// a hot reload does not leave stale command handlers behind.
    /// </summary>
    public static void UnregisterAll()
    {
        Unregister(ref _command, ref _registeredName);
        _commandDisplayName = null;
    }

    private static void ApplyCommand(
        ConfigEntry<string> entry,
        string configKey,
        string description,
        Terminal.ConsoleEvent action,
        ref Terminal.ConsoleCommand command,
        ref string registeredName
    )
    {
        string configuredName = entry != null ? entry.Value : null;
        CommandRules.CommandRegistrationDecision registration = CommandRules.ResolveRegistration(
            configuredName,
            registeredName
        );
        if (registration.Action == CommandRules.CommandRegistrationAction.Invalid)
        {
            Unregister(ref command, ref registeredName);
            WeakEnemiesIgnoreYou.Log?.LogWarning(
                $"Invalid {configKey} value '{configuredName}': command names must be one word without spaces."
            );
            return;
        }
        if (registration.Action == CommandRules.CommandRegistrationAction.Unchanged)
            return;
        Unregister(ref command, ref registeredName);
        if (registration.Action == CommandRules.CommandRegistrationAction.Disabled)
            return;
        string desiredName = registration.NormalizedName;
        if (Terminal.commands == null)
            return;
        if (Terminal.commands.ContainsKey(desiredName))
        {
            WeakEnemiesIgnoreYou.Log?.LogWarning(
                $"Console command '{desiredName}' already exists; {configKey} is not registered."
            );
            return;
        }
        command = new Terminal.ConsoleCommand(
            desiredName,
            description,
            action,
            false,
            false,
            false,
            false,
            false,
            false,
            null,
            false,
            false,
            false
        );
        registeredName = desiredName;
        WeakEnemiesIgnoreYou.Log?.LogInfo(
            $"Registered console command '{desiredName}' ({configKey})."
        );
    }

    private static void Unregister(ref Terminal.ConsoleCommand command, ref string registeredName)
    {
        if (command != null && registeredName != null && Terminal.commands != null)
        {
            if (
                Terminal.commands.TryGetValue(registeredName, out Terminal.ConsoleCommand existing)
                && ReferenceEquals(existing, command)
            )
                Terminal.commands.Remove(registeredName);
        }
        command = null;
        registeredName = null;
    }

    private static void OnCommand(Terminal.ConsoleEventArgs args)
    {
        CommandRules.CommandResolution resolution = CommandRules.ResolveCommand(
            args != null ? args.Args : null
        );
        switch (resolution.Action)
        {
            case CommandRules.CommandAction.Help:
                PrintHelp();
                return;
            case CommandRules.CommandAction.ArmorInfo:
                PrintArmorReport(false);
                return;
            case CommandRules.CommandAction.ArmorIngredients:
                PrintArmorReport(true);
                return;
            case CommandRules.CommandAction.Biomes:
                PrintBiomeAggression();
                return;
            case CommandRules.CommandAction.ScoreValues:
                PrintScoreValues();
                return;
            case CommandRules.CommandAction.Scores:
                PrintScores();
                return;
            default:
                foreach (
                    string line in CommandRules.FormatUnknownSubcommandOutput(
                        _commandDisplayName,
                        resolution.Subcommand
                    )
                )
                    Print(line);
                return;
        }
    }

    private static void PrintHelp()
    {
        foreach (string line in CommandRules.FormatHelp(_commandDisplayName))
            Print(line);
    }

    private static void PrintArmorReport(bool includeIngredients)
    {
        Player player = Player.m_localPlayer;
        if (player == null)
        {
            Print(CommandRules.FormatNoPlayer());
            return;
        }
        ArmorBiomeScore.PlayerArmorResult report = ArmorBiomeScore.GetPlayerArmorReport(
            player,
            true
        );
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] pieces =
            report != null && report.Pieces != null
                ? report.Pieces
                : Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>();
        string scoreMethod = ScoringConfig.Method != null ? ScoringConfig.Method.Value : null;
        int margin = ArmorBiomeConfig.GetMargin();
        string[] order = ArmorBiomeConfig.ActiveOrder ?? Array.Empty<string>();
        string armorBiome = report != null ? report.Biome : null;
        string[] lines = includeIngredients
            ? CommandRules.FormatArmorIngredients(
                player.name,
                scoreMethod,
                margin,
                armorBiome,
                pieces,
                order
            )
            : CommandRules.FormatArmorInfo(
                player.name,
                scoreMethod,
                margin,
                armorBiome,
                pieces,
                order
            );
        foreach (string line in lines)
            Print(line);
    }

    private static void PrintBiomeAggression()
    {
        string scoreMethod = ScoringConfig.Method != null ? ScoringConfig.Method.Value : null;
        if (!ScoringMethodRules.NameMatches(scoreMethod, ScoringMethodRules.ArmorBiomeMethod))
        {
            Print(CommandRules.FormatArmorBiomeRequired(scoreMethod));
            return;
        }
        Player player = Player.m_localPlayer;
        if (player == null)
        {
            Print(CommandRules.FormatNoPlayer());
            return;
        }
        ArmorBiomeScore.PlayerArmorResult report = ArmorBiomeScore.GetPlayerArmorReport(
            player,
            true
        );
        string armorBiome = report != null ? report.Biome : null;
        int margin = ArmorBiomeConfig.GetMargin();
        string[] order = ArmorBiomeConfig.ActiveOrder ?? Array.Empty<string>();
        foreach (
            string line in CommandRules.FormatBiomeAggression(
                player.name,
                scoreMethod,
                margin,
                armorBiome,
                order
            )
        )
            Print(line);
    }

    private static void PrintScoreValues()
    {
        Player player = Player.m_localPlayer;
        if (player == null)
        {
            Print(CommandRules.FormatNoPlayer());
            return;
        }
        GearScore.ScoreInputs inputs = GearScore.GetScoreInputs(player);
        foreach (
            string line in CommandRules.FormatScoreValues(
                player.name,
                inputs.Armor,
                inputs.WeaponDamage,
                inputs.Health,
                inputs.Stamina,
                inputs.Eitr
            )
        )
            Print(line);
    }

    private static void PrintScores()
    {
        string scoreMethod = ScoringConfig.Method != null ? ScoringConfig.Method.Value : null;
        if (!ScoringMethodRules.NameMatches(scoreMethod, ScoringMethodRules.ScoreFormulaMethod))
        {
            Print(CommandRules.FormatScoreFormulaRequired(scoreMethod));
            return;
        }
        Player player = Player.m_localPlayer;
        if (player == null)
        {
            Print(CommandRules.FormatNoPlayer());
            return;
        }
        float playerScore = GearScore.Get(player);
        List<CommandRules.EnemyScoreEntry> enemies = new List<CommandRules.EnemyScoreEntry>();
        Vector3 position = player.transform.position;
        foreach (Character character in Character.GetAllCharacters())
        {
            if (
                character == null
                || character == player
                || character is Player
                || character.IsDead()
                || character.IsTamed()
                || !BaseAI.IsEnemy(character, player)
            )
                continue;
            float distance = Vector3.Distance(position, character.transform.position);
            if (distance > CommandRules.NearbyEnemyRadius)
                continue;
            enemies.Add(
                new CommandRules.EnemyScoreEntry(
                    character.name,
                    character.GetLevel(),
                    GearScore.Get(character),
                    distance
                )
            );
        }
        enemies.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        foreach (
            string line in CommandRules.FormatScores(player.name, playerScore, enemies.ToArray())
        )
            Print(line);
    }

    private static void Print(string line)
    {
        if (global::Console.instance != null)
            global::Console.instance.Print(line);
        WeakEnemiesIgnoreYou.Log?.LogInfo(line);
    }
}
