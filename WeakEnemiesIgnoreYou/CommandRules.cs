using System;
using System.Collections.Generic;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Pure validation and formatting rules for the optional Valheim console
/// command and its subcommands. The command name is trimmed, lowercased and
/// must be one word; an empty name disables the command. The help, armorinfo
/// and armoringredients subcommands list the equipped armor piece biomes, ranks
/// and ingredient biomes. The biomes subcommand lists the biomes where enemies
/// are not aggressive and the biomes where enemies are aggressive when
/// ScoreMethod is ArmorBiome. The scorevalues subcommand lists the ScoreFormula
/// placeholder values of the local player. The scores subcommand lists the
/// ScoreFormula score of the local player and the EnemyScoreFormula score of
/// each nearby enemy when ScoreMethod is ScoreFormula.
/// </summary>
internal static class CommandRules
{
    public const string DefaultCommandName = "WeakEnemiesIgnoreYou";
    public const string HelpSubcommand = "help";
    public const string ArmorInfoSubcommand = "armorinfo";
    public const string ArmorIngredientsSubcommand = "armoringredients";
    public const string BiomesSubcommand = "biomes";
    public const string ScoreValuesSubcommand = "scorevalues";
    public const string ScoresSubcommand = "scores";
    public const float NearbyEnemyRadius = 30f;

    public enum CommandAction
    {
        Help,
        ArmorInfo,
        ArmorIngredients,
        Biomes,
        ScoreValues,
        Scores,
        Unknown,
    }

    public readonly struct CommandResolution
    {
        public CommandResolution(CommandAction action, string subcommand)
        {
            Action = action;
            Subcommand = subcommand;
        }

        public CommandAction Action { get; }
        public string Subcommand { get; }
    }

    public enum CommandRegistrationAction
    {
        Invalid,
        Unchanged,
        Disabled,
        Register,
    }

    public readonly struct CommandRegistrationDecision
    {
        public CommandRegistrationDecision(CommandRegistrationAction action, string normalizedName)
        {
            Action = action;
            NormalizedName = normalizedName;
        }

        public CommandRegistrationAction Action { get; }
        public string NormalizedName { get; }
    }

    /// <summary>
    /// Normalizes a configured command name. Returns true with a null
    /// normalized name when the setting is empty (command disabled), true with
    /// the trimmed lower-case name when valid, and false when the name contains
    /// whitespace.
    /// </summary>
    public static bool TryNormalizeCommandName(string configuredName, out string normalizedName)
    {
        normalizedName = null;
        if (string.IsNullOrWhiteSpace(configuredName))
            return true;
        string trimmed = configuredName.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            if (char.IsWhiteSpace(trimmed[i]))
                return false;
        }
        normalizedName = trimmed.ToLowerInvariant();
        return true;
    }

    /// <summary>
    /// Returns the configured command name trimmed for display, or the default
    /// command name when it is empty.
    /// </summary>
    public static string GetDisplayCommandName(string configuredName)
    {
        return string.IsNullOrWhiteSpace(configuredName)
            ? DefaultCommandName
            : configuredName.Trim();
    }

    /// <summary>
    /// Returns the lower-case subcommand token after the main command, or null
    /// when no subcommand was typed.
    /// </summary>
    public static string GetSubcommand(string[] args)
    {
        if (args == null || args.Length < 2 || string.IsNullOrWhiteSpace(args[1]))
            return null;
        return args[1].Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Resolves the typed command tokens to the action the command handler
    /// runs. Missing, blank or help tokens select Help; armorinfo and
    /// armoringredients select their armor reports; biomes selects the biome
    /// aggression report; scorevalues selects the ScoreFormula placeholder
    /// report; scores selects the ScoreFormula score report; other tokens
    /// select Unknown with the normalized token.
    /// </summary>
    public static CommandResolution ResolveCommand(string[] args)
    {
        string subcommand = GetSubcommand(args);
        if (subcommand == null || subcommand == HelpSubcommand)
            return new CommandResolution(CommandAction.Help, subcommand);
        if (subcommand == ArmorInfoSubcommand)
            return new CommandResolution(CommandAction.ArmorInfo, subcommand);
        if (subcommand == ArmorIngredientsSubcommand)
            return new CommandResolution(CommandAction.ArmorIngredients, subcommand);
        if (subcommand == BiomesSubcommand)
            return new CommandResolution(CommandAction.Biomes, subcommand);
        if (subcommand == ScoreValuesSubcommand)
            return new CommandResolution(CommandAction.ScoreValues, subcommand);
        if (subcommand == ScoresSubcommand)
            return new CommandResolution(CommandAction.Scores, subcommand);
        return new CommandResolution(CommandAction.Unknown, subcommand);
    }

    /// <summary>
    /// Resolves how a configured command name changes the current
    /// registration. An empty name disables the command, an invalid name is
    /// rejected, an unchanged normalized name is a no-op and any other valid
    /// name registers under the normalized name.
    /// </summary>
    public static CommandRegistrationDecision ResolveRegistration(
        string configuredName,
        string registeredName
    )
    {
        if (!TryNormalizeCommandName(configuredName, out string normalizedName))
            return new CommandRegistrationDecision(CommandRegistrationAction.Invalid, null);
        if (normalizedName == null)
            return new CommandRegistrationDecision(CommandRegistrationAction.Disabled, null);
        if (string.Equals(normalizedName, registeredName, StringComparison.Ordinal))
            return new CommandRegistrationDecision(
                CommandRegistrationAction.Unchanged,
                normalizedName
            );
        return new CommandRegistrationDecision(CommandRegistrationAction.Register, normalizedName);
    }

    /// <summary>
    /// Formats the help output for the main command and its fixed subcommands
    /// help, armorinfo, armoringredients, biomes, scorevalues and scores.
    /// </summary>
    public static string[] FormatHelp(string commandName)
    {
        string label = GetDisplayCommandName(commandName);
        return new[]
        {
            $"{ArmorBiomeDiagnosticRules.Prefix}{label} subcommands=[{HelpSubcommand}, {ArmorInfoSubcommand}, {ArmorIngredientsSubcommand}, {BiomesSubcommand}, {ScoreValuesSubcommand}, {ScoresSubcommand}].",
            $"{ArmorBiomeDiagnosticRules.Prefix}{label} {HelpSubcommand} - Shows this help.",
            $"{ArmorBiomeDiagnosticRules.Prefix}{label} {ArmorInfoSubcommand} - Shows the final armor biome, rank, ScoreMethod, ArmorBiomeMargin and each equipped armor piece biome and rank.",
            $"{ArmorBiomeDiagnosticRules.Prefix}{label} {ArmorIngredientsSubcommand} - Shows the same summary plus each equipped armor piece recipe ingredients and retained biome.",
            $"{ArmorBiomeDiagnosticRules.Prefix}{label} {BiomesSubcommand} - Shows the biomes where enemies are not aggressive and the biomes where enemies are aggressive; requires ScoreMethod ArmorBiome.",
            $"{ArmorBiomeDiagnosticRules.Prefix}{label} {ScoreValuesSubcommand} - Shows the ScoreFormula placeholder values of the local player: armor, weapon, health, stamina and eitr.",
            $"{ArmorBiomeDiagnosticRules.Prefix}{label} {ScoresSubcommand} - Shows the ScoreFormula score of the local player and the EnemyScoreFormula score of each nearby enemy; requires ScoreMethod ScoreFormula.",
        };
    }

    /// <summary>
    /// Formats the message for an unknown subcommand, including the help hint.
    /// </summary>
    public static string FormatUnknownSubcommand(string commandName, string subcommand)
    {
        string label = GetDisplayCommandName(commandName);
        return $"{ArmorBiomeDiagnosticRules.Prefix}Unknown subcommand '{FormatName(subcommand)}'. Use {label} {HelpSubcommand}.";
    }

    /// <summary>
    /// Formats the complete response for an unknown subcommand: the error
    /// line followed by the help lines.
    /// </summary>
    public static string[] FormatUnknownSubcommandOutput(string commandName, string subcommand)
    {
        List<string> lines = new List<string>(5)
        {
            FormatUnknownSubcommand(commandName, subcommand),
        };
        lines.AddRange(FormatHelp(commandName));
        return lines.ToArray();
    }

    /// <summary>
    /// Formats the summary console command output: one header line with the
    /// scoring method, margin, final armor biome and rank, then one line per
    /// equipped armor piece with its retained biome and rank.
    /// </summary>
    public static string[] FormatArmorInfo(
        string playerName,
        string scoreMethod,
        int margin,
        string armorBiome,
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] pieces,
        string[] order
    )
    {
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] entries =
            pieces ?? Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>();
        List<string> lines = new List<string>(entries.Length + 1)
        {
            FormatHeader(playerName, scoreMethod, margin, armorBiome, order),
        };
        for (int i = 0; i < entries.Length; i++)
        {
            ArmorBiomeDiagnosticRules.ArmorPieceEntry piece = entries[i];
            lines.Add(
                $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)} piece={FormatName(piece.Piece)}"
                    + $" biome={FormatName(piece.Biome)} rank={BiomeRules.GetRank(order, piece.Biome)}."
            );
        }
        return lines.ToArray();
    }

    /// <summary>
    /// Formats the detailed console command output: one header line with the
    /// scoring method, margin, final armor biome and rank, then one line per
    /// equipped armor piece with its retained biome, rank and ingredients with
    /// the biome retained for each ingredient.
    /// </summary>
    public static string[] FormatArmorIngredients(
        string playerName,
        string scoreMethod,
        int margin,
        string armorBiome,
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] pieces,
        string[] order
    )
    {
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] entries =
            pieces ?? Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>();
        List<string> lines = new List<string>(entries.Length + 1)
        {
            FormatHeader(playerName, scoreMethod, margin, armorBiome, order),
        };
        for (int i = 0; i < entries.Length; i++)
        {
            ArmorBiomeDiagnosticRules.ArmorPieceEntry piece = entries[i];
            lines.Add(
                $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)} piece={FormatName(piece.Piece)}"
                    + $" biome={FormatName(piece.Biome)} rank={BiomeRules.GetRank(order, piece.Biome)}"
                    + $" ingredients=[{FormatIngredients(piece.Ingredients)}]."
            );
        }
        return lines.ToArray();
    }

    /// <summary>
    /// Formats the biomes console output: the same armor header, then one line
    /// with the biomes where enemies are not aggressive and one line with the
    /// biomes where enemies are aggressive. A biome is not aggressive when
    /// ArmorBiomeRules.IsStronger considers the equipped armor biome stronger
    /// than that biome.
    /// </summary>
    public static string[] FormatBiomeAggression(
        string playerName,
        string scoreMethod,
        int margin,
        string armorBiome,
        string[] order
    )
    {
        int playerRank = BiomeRules.GetRank(order, armorBiome);
        ArmorBiomeRules.PartitionBiomes(
            order,
            playerRank,
            margin,
            out string[] nonAggressive,
            out string[] aggressive
        );
        return new[]
        {
            FormatHeader(playerName, scoreMethod, margin, armorBiome, order),
            $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)} non-aggressive biomes=[{FormatNameList(nonAggressive)}].",
            $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)} aggressive biomes=[{FormatNameList(aggressive)}].",
        };
    }

    /// <summary>
    /// Formats the message used when the biomes subcommand runs with a scoring
    /// method other than ArmorBiome.
    /// </summary>
    public static string FormatArmorBiomeRequired(string scoreMethod)
    {
        return $"{ArmorBiomeDiagnosticRules.Prefix}ScoreMethod={FormatName(scoreMethod)} is not ArmorBiome;"
            + " ScoreMethod=ArmorBiome must be selected to list non-aggressive and aggressive biomes.";
    }

    /// <summary>
    /// Formats the ScoreFormula placeholder values of the local player. The
    /// values are the ones substituted in the formula: negative armor, weapon
    /// damage, health, stamina and Eitr count as 0.
    /// </summary>
    public static string[] FormatScoreValues(
        string playerName,
        float armor,
        float weaponDamage,
        float health,
        float stamina,
        float eitr
    )
    {
        return new[]
        {
            $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)}"
                + $" armor={DiagnosticRules.FormatScore(armor)}"
                + $" weapon={DiagnosticRules.FormatScore(weaponDamage)}"
                + $" health={DiagnosticRules.FormatScore(health)}"
                + $" stamina={DiagnosticRules.FormatScore(stamina)}"
                + $" eitr={DiagnosticRules.FormatScore(eitr)}.",
        };
    }

    /// <summary>
    /// One nearby enemy score line: enemy name, star level, score and distance
    /// from the local player.
    /// </summary>
    public readonly struct EnemyScoreEntry
    {
        public EnemyScoreEntry(string name, int level, float score, float distance)
        {
            Name = name;
            Level = level;
            Score = score;
            Distance = distance;
        }

        public string Name { get; }
        public int Level { get; }
        public float Score { get; }
        public float Distance { get; }
    }

    /// <summary>
    /// Formats the score console output: one line with the local player
    /// ScoreFormula score, then one line per nearby enemy with its
    /// EnemyScoreFormula score, star level and distance. A missing player name
    /// prints `none`.
    /// </summary>
    public static string[] FormatScores(
        string playerName,
        float playerScore,
        EnemyScoreEntry[] enemies
    )
    {
        EnemyScoreEntry[] entries = enemies ?? Array.Empty<EnemyScoreEntry>();
        List<string> lines = new List<string>(entries.Length + 1)
        {
            $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)} score={DiagnosticRules.FormatScore(playerScore)}.",
        };
        for (int i = 0; i < entries.Length; i++)
        {
            EnemyScoreEntry enemy = entries[i];
            lines.Add(
                $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)} enemy={FormatName(enemy.Name)}"
                    + $" level={enemy.Level}"
                    + $" score={DiagnosticRules.FormatScore(enemy.Score)}"
                    + $" distance={DiagnosticRules.FormatScore(enemy.Distance)}."
            );
        }
        return lines.ToArray();
    }

    /// <summary>
    /// Formats the message used when the scores subcommand runs with a scoring
    /// method other than ScoreFormula.
    /// </summary>
    public static string FormatScoreFormulaRequired(string scoreMethod)
    {
        return $"{ArmorBiomeDiagnosticRules.Prefix}ScoreMethod={FormatName(scoreMethod)} is not ScoreFormula;"
            + " ScoreMethod=ScoreFormula must be selected to show formula scores.";
    }

    /// <summary>
    /// Formats the message used when no local player is available.
    /// </summary>
    public static string FormatNoPlayer()
    {
        return $"{ArmorBiomeDiagnosticRules.Prefix}no local player.";
    }

    private static string FormatHeader(
        string playerName,
        string scoreMethod,
        int margin,
        string armorBiome,
        string[] order
    )
    {
        return $"{ArmorBiomeDiagnosticRules.Prefix}{FormatName(playerName)}"
            + $" method={FormatName(scoreMethod)} margin={margin}"
            + $" armor biome={FormatName(armorBiome)}"
            + $" rank={BiomeRules.GetRank(order, armorBiome)}.";
    }

    private static string FormatIngredients(
        ArmorBiomeDiagnosticRules.ArmorIngredientEntry[] ingredients
    )
    {
        if (ingredients == null || ingredients.Length == 0)
            return "";
        string result = "";
        for (int i = 0; i < ingredients.Length; i++)
        {
            if (i > 0)
                result += ", ";
            result += $"{FormatName(ingredients[i].Ingredient)}={FormatName(ingredients[i].Biome)}";
        }
        return result;
    }

    private static string FormatNameList(string[] names)
    {
        string result = "";
        for (int i = 0; i < names.Length; i++)
        {
            if (i > 0)
                result += ", ";
            result += FormatName(names[i]);
        }
        return result;
    }

    private static string FormatName(string value)
    {
        return string.IsNullOrWhiteSpace(value) ? "none" : value;
    }
}
