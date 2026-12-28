using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Owns the [Commands] config entries: removes the old separate command
/// name entries and binds the single configurable main command name.
/// </summary>
internal static class CommandConfig
{
    public const string Section = "Commands";
    public const string CommandNameKey = "CommandName";
    public const string LegacyArmorInfoKey = "ArmorInfoCommand";
    public const string LegacyArmorIngredientsKey = "ArmorIngredientsCommand";
    public const string CommandNameDescription =
        "Console command name for the WeakEnemiesIgnoreYou command with the subcommands "
        + "help, armorinfo, armoringredients, biomes, scorevalues and scores. Leave empty to disable the command. The "
        + "name must be one word without spaces and is registered in lowercase; type it in lowercase in the console.";

    /// <summary>
    /// Removes the old separate command name entries from the Commands
    /// section now that one main command with subcommands replaces them.
    /// </summary>
    public static void RemoveLegacyEntries(ConfigFile config)
    {
        LegacyConfigMigration.RemoveEntriesIfExist(
            config,
            Section,
            LegacyArmorInfoKey,
            LegacyArmorIngredientsKey
        );
    }

    /// <summary>
    /// Binds CommandName in the Commands section. An existing value is kept;
    /// otherwise the default WeakEnemiesIgnoreYou name is used.
    /// </summary>
    public static ConfigEntry<string> BindCommandName(ConfigFile config)
    {
        return config.Bind(
            Section,
            CommandNameKey,
            CommandRules.DefaultCommandName,
            CommandNameDescription
        );
    }
}
