using System;
using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Owns the ArmorBiome options: ArmorBiomeMargin, ArmorBiomeChangeMessage,
/// ArmorBiomePauseMessage, ArmorBiomeLocalizedNames, the message text
/// templates, the pause message coordinates, the pause message font size and
/// the pause message width in [Scoring], BiomeOrder and AcceptedBiomes in [Biomes], and the
/// ArmorIngredientLogs diagnostic option.
/// </summary>
internal static class ArmorBiomeConfig
{
    public const string ScoringSection = "Scoring";
    public const string MarginKey = "ArmorBiomeMargin";
    public const int DefaultMargin = 2;
    public const string MarginDescription =
        "Only used when ScoreMethod is ArmorBiome. Enemies spawned in a biome at least "
        + "this many tiers below the highest biome of the equipped armor pieces are "
        + "not aggressive. 1 ignores every lower biome; 2 ignores biomes two or more "
        + "tiers lower; 0 includes the same biome. Shown as a 0 to 10 slider; values "
        + "outside the range are clamped.";
    public const string LegacyArmorBiomeMessageKey = "ArmorBiomeMessage";
    public const bool DefaultMessageEnabled = true;
    public const string ChangeMessageKey = "ArmorBiomeChangeMessage";
    public const string ChangeMessageDescription =
        "When enabled, shows an on-screen message with the biomes where enemies are not "
        + "aggressive and the biomes where enemies are aggressive when the local player's "
        + "equipped armor changes. Only applies when ScoreMethod is ArmorBiome and the mod "
        + "is active for the player; disable to hide this message. See "
        + "ArmorBiomeLocalizedNames to choose the biome name display mode.";
    public const string PauseMessageKey = "ArmorBiomePauseMessage";
    public const string PauseMessageDescription =
        "When enabled, shows the on-screen ArmorBiome message with the biomes where enemies "
        + "are not aggressive and the biomes where enemies are aggressive while the pause "
        + "menu is open, at ArmorBiomePauseMessageX and ArmorBiomePauseMessageY. Only "
        + "applies when ScoreMethod is ArmorBiome and the mod is active for the player; "
        + "disable to hide this message. See ArmorBiomeLocalizedNames to choose the biome name "
        + "display mode.";
    public const string LocalizedNamesKey = "ArmorBiomeLocalizedNames";
    public const string LocalizedNamesDescription =
        "Format of the biome names in the two on-screen ArmorBiome messages (equipped armor "
        + "changes and pause menu): BiomeOrder uses the names from BiomeOrder, English uses "
        + "the English Valheim biome names, and Localized (default) uses the current game "
        + "language through Valheim's localization. Biomes without a matching name fall back "
        + "to their BiomeOrder name. BiomeOrder, scoring, logs and the biomes console command "
        + "keep the canonical biome names.";
    public const string NonAggressiveMessageKey = "ArmorBiomeNonAggressiveMessage";
    public const string NonAggressiveMessageDescription =
        "Text template of the non-aggressive line in the two on-screen ArmorBiome messages "
        + "(equipped armor changes and pause menu). {biomes} is replaced by the biome list (or "
        + "none); include {biomes} to show the list. An empty or blank value uses the default. "
        + "Default: "
        + ArmorBiomeMessageRules.DefaultNonAggressiveTemplate
        + ".";
    public const string AggressiveMessageKey = "ArmorBiomeAggressiveMessage";
    public const string AggressiveMessageDescription =
        "Text template of the aggressive line in the two on-screen ArmorBiome messages "
        + "(equipped armor changes and pause menu). {biomes} is replaced by the biome list (or "
        + "none); include {biomes} to show the list. An empty or blank value uses the default. "
        + "Default: "
        + ArmorBiomeMessageRules.DefaultAggressiveTemplate
        + ".";
    public const string DefaultNonAggressiveMessage =
        ArmorBiomeMessageRules.DefaultNonAggressiveTemplate;
    public const string DefaultAggressiveMessage = ArmorBiomeMessageRules.DefaultAggressiveTemplate;
    public const string PauseMessageXKey = "ArmorBiomePauseMessageX";
    public const string PauseMessageXDescription =
        "Horizontal position in screen pixels from the left edge of the on-screen ArmorBiome "
        + "pause message. Default 20.";
    public const string PauseMessageYKey = "ArmorBiomePauseMessageY";
    public const string PauseMessageYDescription =
        "Vertical position in screen pixels from the top edge of the on-screen ArmorBiome "
        + "pause message. Default 120.";
    public const string PauseMessageFontSizeKey = "ArmorBiomePauseMessageFontSize";
    public const string PauseMessageFontSizeDescription =
        "Font size in pixels of the on-screen ArmorBiome pause message. Default 18. Shown as "
        + "an 8 to 48 slider; values outside the range are clamped.";
    public const int DefaultPauseMessageX = 20;
    public const int DefaultPauseMessageY = 120;
    public const string PauseMessageWidthKey = "ArmorBiomePauseMessageWidth";
    public const string PauseMessageWidthDescription =
        "Width in pixels of the on-screen ArmorBiome pause message before it wraps to the next "
        + "line. Default 1200. Shown as a 100 to 4000 slider; values outside the range are "
        + "clamped.";
    public const string LegacyPauseMessageLineLengthKey = "ArmorBiomePauseMessageLineLength";
    public const int DefaultPauseMessageFontSize = 18;
    public const int MinPauseMessageFontSize = 8;
    public const int MaxPauseMessageFontSize = 48;
    public const int DefaultPauseMessageWidth = 1200;
    public const int MinPauseMessageWidth = 100;
    public const int MaxPauseMessageWidth = 4000;
    public const string DiagnosticsSection = "Diagnostics";
    public const string ArmorIngredientLogsKey = "ArmorIngredientLogs";
    public const string ArmorIngredientLogsDescription =
        "When enabled, logs the equipped armor pieces of each calculated player with each "
        + "recipe ingredient, the biome retained for each ingredient, each piece biome and "
        + "the final armor biome. Lines use the 'WeakEnemiesIgnoreYou armor:' category prefix "
        + "and are written only when the calculation result changes. Independent of "
        + "DetailedLogs and does not change targeting; use it to verify the dynamic "
        + "ingredient resolution.";
    public const string BiomesSection = "Biomes";
    public const string BiomeOrderKey = "BiomeOrder";
    public const string AcceptedBiomesKey = "AcceptedBiomes";
    public const string LegacySection = "General";

    public static ConfigEntry<int> Margin { get; private set; }
    public static ConfigEntry<bool> ChangeMessage { get; private set; }
    public static ConfigEntry<bool> PauseMessage { get; private set; }
    public static ConfigEntry<string> LocalizedNames { get; private set; }
    public static ConfigEntry<string> NonAggressiveMessage { get; private set; }
    public static ConfigEntry<string> AggressiveMessage { get; private set; }
    public static ConfigEntry<int> PauseMessageX { get; private set; }
    public static ConfigEntry<int> PauseMessageY { get; private set; }
    public static ConfigEntry<int> PauseMessageFontSize { get; private set; }
    public static ConfigEntry<int> PauseMessageWidth { get; private set; }
    public static ConfigEntry<bool> ArmorIngredientLogs { get; private set; }
    public static ConfigEntry<string> BiomeOrder { get; private set; }
    public static ConfigEntry<string> AcceptedBiomes { get; private set; }
    public static string[] ActiveOrder { get; private set; }

    private static string _biomeCatalogSignature = "";
    private static string _changeMessageSignature;
    private static int _changeSignatureMargin = int.MinValue;
    private static string _changeSignatureMode;
    private static string _changeSignatureNonAggressive;
    private static string _changeSignatureAggressive;
    private static string[] _changeSignatureOrder;

    public static void Bind(ConfigFile config, string[] knownBiomes)
    {
        bool legacyMessageEnabled = TakeLegacyArmorMessage(config);
        Margin = config.Bind(
            ScoringSection,
            MarginKey,
            DefaultMargin,
            new ConfigDescription(MarginDescription, new AcceptableValueRange<int>(0, 10))
        );
        ChangeMessage = config.Bind(
            ScoringSection,
            ChangeMessageKey,
            DefaultMessageEnabled,
            ChangeMessageDescription
        );
        PauseMessage = config.Bind(
            ScoringSection,
            PauseMessageKey,
            DefaultMessageEnabled,
            PauseMessageDescription
        );
        if (legacyMessageEnabled != DefaultMessageEnabled)
        {
            ChangeMessage.Value = legacyMessageEnabled;
            PauseMessage.Value = legacyMessageEnabled;
            config.Save();
        }
        LocalizedNames = config.Bind(
            ScoringSection,
            LocalizedNamesKey,
            ArmorBiomeNameRules.DefaultMode,
            new ConfigDescription(
                LocalizedNamesDescription,
                new AcceptableValueList<string>(ArmorBiomeNameRules.ModeNames)
            )
        );
        MigrateLocalizedNames(config);
        NonAggressiveMessage = config.Bind(
            ScoringSection,
            NonAggressiveMessageKey,
            DefaultNonAggressiveMessage,
            NonAggressiveMessageDescription
        );
        AggressiveMessage = config.Bind(
            ScoringSection,
            AggressiveMessageKey,
            DefaultAggressiveMessage,
            AggressiveMessageDescription
        );
        PauseMessageX = config.Bind(
            ScoringSection,
            PauseMessageXKey,
            DefaultPauseMessageX,
            PauseMessageXDescription
        );
        PauseMessageY = config.Bind(
            ScoringSection,
            PauseMessageYKey,
            DefaultPauseMessageY,
            PauseMessageYDescription
        );
        PauseMessageFontSize = config.Bind(
            ScoringSection,
            PauseMessageFontSizeKey,
            DefaultPauseMessageFontSize,
            new ConfigDescription(
                PauseMessageFontSizeDescription,
                new AcceptableValueRange<int>(MinPauseMessageFontSize, MaxPauseMessageFontSize)
            )
        );
        RemoveLegacyPauseMessageLineLength(config);
        PauseMessageWidth = config.Bind(
            ScoringSection,
            PauseMessageWidthKey,
            DefaultPauseMessageWidth,
            new ConfigDescription(
                PauseMessageWidthDescription,
                new AcceptableValueRange<int>(MinPauseMessageWidth, MaxPauseMessageWidth)
            )
        );
        BindBiomes(config, knownBiomes);
    }

    public static void BindDiagnostics(ConfigFile config)
    {
        ArmorIngredientLogs = config.Bind(
            DiagnosticsSection,
            ArmorIngredientLogsKey,
            false,
            ArmorIngredientLogsDescription
        );
    }

    private static void BindBiomes(ConfigFile config, string[] knownBiomes)
    {
        string legacyBiomeOrder = TakeLegacyBiomeOrder(config);
        string biomeOrderDefault = string.IsNullOrWhiteSpace(legacyBiomeOrder)
            ? BiomeRules.DefaultOrder
            : legacyBiomeOrder;
        string acceptedBiomeList = string.Join(", ", knownBiomes);
        BiomeOrder = config.Bind(
            BiomesSection,
            BiomeOrderKey,
            biomeOrderDefault,
            "Comma-separated biome names ordered from weakest to strongest. Accepted names: "
                + acceptedBiomeList
                + " (plus biomes added by mods; AcceptedBiomes shows the live list). Case, spaces, "
                + "hyphens and underscores are ignored. The default order excludes Ocean, which is "
                + "not a progression biome; add it at the position you want. An unknown, duplicate "
                + "or empty order logs a warning and falls back to the default order."
        );
        AcceptedBiomes = config.Bind(
            BiomesSection,
            AcceptedBiomesKey,
            acceptedBiomeList,
            new ConfigDescription(
                "Read-only list of biome names accepted by BiomeOrder, generated by the mod from the "
                    + "running game's live biome list. Biomes added by mods appear after they load. "
                    + "Manual edits to this value are overwritten.",
                null,
                new ConfigurationManagerAttributes { ReadOnly = true }
            )
        );
    }

    /// <summary>
    /// Removes the short-lived ArmorBiomePauseMessageLineLength option so the
    /// config file has no obsolete key when the pause message uses
    /// ArmorBiomePauseMessageWidth.
    /// </summary>
    private static void RemoveLegacyPauseMessageLineLength(ConfigFile config)
    {
        LegacyConfigMigration.RemoveIfExists(
            config,
            ScoringSection,
            LegacyPauseMessageLineLengthKey
        );
    }

    /// <summary>
    /// Converts the old single ArmorBiomeMessage option into the two separate
    /// message options by returning its value (true when absent) and removing
    /// the legacy entry so the config file has no obsolete key. The config is
    /// saved only when the legacy entry exists.
    /// </summary>
    private static bool TakeLegacyArmorMessage(ConfigFile config)
    {
        if (
            !LegacyConfigMigration.TryTake(
                config,
                ScoringSection,
                LegacyArmorBiomeMessageKey,
                DefaultMessageEnabled,
                out bool enabled
            )
        )
            return DefaultMessageEnabled;
        return enabled;
    }

    /// <summary>
    /// Moves biome settings created by older versions from the General
    /// section to the Biomes section. Returns the legacy BiomeOrder value, or
    /// an empty string when none exists. The legacy entries are removed and
    /// the config is saved only when at least one legacy entry exists.
    /// </summary>
    private static string TakeLegacyBiomeOrder(ConfigFile config)
    {
        string order = "";
        if (LegacyConfigMigration.HasEntry(config, LegacySection, BiomeOrderKey))
            order = config.Bind(LegacySection, BiomeOrderKey, "").Value;
        LegacyConfigMigration.RemoveEntriesIfExist(
            config,
            LegacySection,
            BiomeOrderKey,
            AcceptedBiomesKey
        );
        return order;
    }

    public static int GetMargin()
    {
        return Margin != null ? Margin.Value : DefaultMargin;
    }

    public static bool IsChangeMessageEnabled()
    {
        return ChangeMessage != null && ChangeMessage.Value;
    }

    public static bool IsPauseMessageEnabled()
    {
        return PauseMessage != null && PauseMessage.Value;
    }

    public static string GetBiomeNamesMode()
    {
        return ArmorBiomeNameRules.NormalizeMode(
            LocalizedNames != null ? LocalizedNames.Value : null
        );
    }

    /// <summary>
    /// Returns a signature of the live settings used to format the on-screen
    /// ArmorBiome messages. A change to the margin, biome name mode, either
    /// message template or BiomeOrder changes the signature so the
    /// armor-change message is shown again with the new content. The joined
    /// string is cached and rebuilt only when a raw setting value changes, so
    /// an event-driven message check does not allocate when the settings are
    /// unchanged.
    /// </summary>
    public static string GetChangeMessageSignature()
    {
        int margin = GetMargin();
        string mode = LocalizedNames != null ? LocalizedNames.Value : null;
        string nonAggressive = NonAggressiveMessage != null ? NonAggressiveMessage.Value : null;
        string aggressive = AggressiveMessage != null ? AggressiveMessage.Value : null;
        string[] order = ActiveOrder;
        if (
            _changeMessageSignature != null
            && margin == _changeSignatureMargin
            && ReferenceEquals(mode, _changeSignatureMode)
            && ReferenceEquals(nonAggressive, _changeSignatureNonAggressive)
            && ReferenceEquals(aggressive, _changeSignatureAggressive)
            && ReferenceEquals(order, _changeSignatureOrder)
        )
            return _changeMessageSignature;
        _changeSignatureMargin = margin;
        _changeSignatureMode = mode;
        _changeSignatureNonAggressive = nonAggressive;
        _changeSignatureAggressive = aggressive;
        _changeSignatureOrder = order;
        _changeMessageSignature = string.Join(
            "|",
            margin.ToString(),
            GetBiomeNamesMode(),
            GetNonAggressiveMessage() ?? "",
            GetAggressiveMessage() ?? "",
            string.Join(",", order ?? Array.Empty<string>())
        );
        return _changeMessageSignature;
    }

    /// <summary>
    /// Converts the legacy boolean ArmorBiomeLocalizedNames value into a mode
    /// name: true becomes Localized and false becomes BiomeOrder. The config
    /// is saved only when the stored value was a legacy boolean.
    /// </summary>
    private static void MigrateLocalizedNames(ConfigFile config)
    {
        if (LocalizedNames == null)
            return;
        string configured = LocalizedNames.Value;
        if (!ArmorBiomeNameRules.IsLegacyBoolean(configured))
            return;
        LocalizedNames.Value = ArmorBiomeNameRules.NormalizeMode(configured);
        config.Save();
    }

    public static string GetNonAggressiveMessage()
    {
        return NonAggressiveMessage != null
            ? NonAggressiveMessage.Value
            : DefaultNonAggressiveMessage;
    }

    public static string GetAggressiveMessage()
    {
        return AggressiveMessage != null ? AggressiveMessage.Value : DefaultAggressiveMessage;
    }

    public static int GetPauseMessageX()
    {
        return PauseMessageX != null ? PauseMessageX.Value : DefaultPauseMessageX;
    }

    public static int GetPauseMessageY()
    {
        return PauseMessageY != null ? PauseMessageY.Value : DefaultPauseMessageY;
    }

    public static int GetPauseMessageFontSize()
    {
        return PauseMessageFontSize != null
            ? PauseMessageFontSize.Value
            : DefaultPauseMessageFontSize;
    }

    public static int GetPauseMessageWidth()
    {
        return PauseMessageWidth != null ? PauseMessageWidth.Value : DefaultPauseMessageWidth;
    }

    public static bool IsArmorLogsEnabled()
    {
        return ArmorIngredientLogs != null && ArmorIngredientLogs.Value;
    }

    /// <summary>
    /// Parses the configured biome order against the biome names known to the
    /// running game and keeps the effective order in ActiveOrder. An invalid
    /// order logs a warning and falls back to the default order. Returns true
    /// when AcceptedBiomes was updated and saved.
    /// </summary>
    public static bool ReloadBiomeOrder(string[] knownBiomes)
    {
        return ApplyBiomeOrder(knownBiomes);
    }

    /// <summary>
    /// Re-applies BiomeOrder when mods have added or removed biome names
    /// since the last check. Mods can load their biome list after plugin
    /// startup, so the config is parsed again when that list changes. Returns
    /// true when AcceptedBiomes was updated and saved.
    /// </summary>
    public static bool RefreshBiomeOrderIfCatalogChanged(string[] knownBiomes)
    {
        string signature = GetBiomeSignature(knownBiomes);
        if (string.Equals(signature, _biomeCatalogSignature, StringComparison.Ordinal))
            return false;
        string previousOrder = string.Join(", ", ActiveOrder ?? Array.Empty<string>());
        bool acceptedBiomesChanged = ApplyBiomeOrder(knownBiomes);
        string currentOrder = string.Join(", ", ActiveOrder ?? Array.Empty<string>());
        if (!string.Equals(previousOrder, currentOrder, StringComparison.Ordinal))
            WeakEnemiesIgnoreYou.Log?.LogInfo($"Biome list changed. BiomeOrder={currentOrder}");
        return acceptedBiomesChanged;
    }

    private static bool ApplyBiomeOrder(string[] knownBiomes)
    {
        _biomeCatalogSignature = GetBiomeSignature(knownBiomes);
        bool acceptedBiomesChanged = UpdateAcceptedBiomes(knownBiomes);
        if (
            BiomeRules.TryParseOrder(
                BiomeOrder.Value,
                knownBiomes,
                out string[] order,
                out string error
            )
        )
        {
            ActiveOrder = ReuseEqualOrder(ActiveOrder, order);
            return acceptedBiomesChanged;
        }
        if (
            !BiomeRules.TryParseOrder(
                BiomeRules.DefaultOrder,
                knownBiomes,
                out string[] fallbackOrder,
                out _
            )
        )
            fallbackOrder = SplitDefaultOrder();
        ActiveOrder = ReuseEqualOrder(ActiveOrder, fallbackOrder);
        WeakEnemiesIgnoreYou.Log?.LogWarning(
            $"Invalid BiomeOrder: {error} Falling back to the default order."
        );
        return acceptedBiomesChanged;
    }

    /// <summary>
    /// Returns the current order array when the parsed order has the same
    /// entries, so a config reload that does not change BiomeOrder keeps the
    /// ActiveOrder reference and the cached armor result and message settings
    /// signature stay reusable. Returns the new array when the order changed.
    /// </summary>
    private static string[] ReuseEqualOrder(string[] current, string[] next)
    {
        if (current == null || next == null || current.Length != next.Length)
            return next;
        for (int i = 0; i < current.Length; i++)
        {
            if (!string.Equals(current[i], next[i], StringComparison.Ordinal))
                return next;
        }
        return current;
    }

    /// <summary>
    /// Keeps the read-only AcceptedBiomes entry in sync with the live biome
    /// list. Returns true when the config value changed and was saved.
    /// </summary>
    private static bool UpdateAcceptedBiomes(string[] knownBiomes)
    {
        if (AcceptedBiomes == null)
            return false;
        string accepted = string.Join(", ", knownBiomes);
        if (string.Equals(AcceptedBiomes.Value, accepted, StringComparison.Ordinal))
            return false;
        AcceptedBiomes.Value = accepted;
        return true;
    }

    private static string GetBiomeSignature(string[] knownBiomes)
    {
        return string.Join(",", knownBiomes);
    }

    private static string[] SplitDefaultOrder()
    {
        string[] parts = BiomeRules.DefaultOrder.Split(',');
        for (int i = 0; i < parts.Length; i++)
            parts[i] = parts[i].Trim();
        return parts;
    }
}
