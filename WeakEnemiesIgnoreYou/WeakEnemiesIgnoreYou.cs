using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

[BepInPlugin(PluginGUID, PluginName, PluginVersion)]
internal class WeakEnemiesIgnoreYou : BaseUnityPlugin
{
    public const string PluginGUID = "orax.WeakEnemiesIgnoreYou";
    public const string PluginName = "WeakEnemiesIgnoreYou";
    public const string PluginVersion = "0.1.0";
    private const float ConfigCheckInterval = 1f;

    // Biome catalog refresh builds name lists and calls Enum.GetNames, so it
    // runs less often than the cheap config file write-time check.
    private const float BiomeRefreshInterval = 15f;

    internal static ManualLogSource Log;

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> ExcludeBosses;
    internal static ConfigEntry<bool> ExcludeDungeons;
    internal static ConfigEntry<string> CommandName;

    private static float _nextBiomeRefreshTime;
    private float _nextConfigCheckTime;
    private Harmony _harmony;
    private DateTime _configWriteTimeUtc;
    private GUIStyle _pauseMessageStyle;

    static WeakEnemiesIgnoreYou()
    {
        DependencyResolver.Install(PluginName);
    }

    private void Awake()
    {
        Log = base.Logger;

        Enabled = Config.Bind(
            "General",
            "Enabled",
            true,
            "While enabled, aggressive enemies ignore players who are stronger according to "
                + "ScoreMethod (ScoreFormula gear score or ArmorBiome armor biome) instead of "
                + "attacking them. An enemy attacked by a player fights back against that attacker, "
                + "regardless of its level, gear score or armor biome, as long as the game keeps it "
                + "targeting the attacker. When the enemy loses its target through the normal game "
                + "rules (distance, sight, hearing or combat timers), it returns to the normal fear "
                + "comparison. The gear score formulas are set by ScoreFormula for players and "
                + "EnemyScoreFormula for enemies. The mod has no effect for a player wearing the Crown of "
                + "Valheim (HelmetCrownofValheim), as if Enabled were false for that player."
        );

        ExcludeBosses = Config.Bind(
            "General",
            "ExcludeBosses",
            true,
            "When enabled, bosses never fear a player and always fight normally."
        );

        ExcludeDungeons = Config.Bind(
            "General",
            "ExcludeDungeons",
            true,
            "When enabled, enemies in loaded Valheim dungeon interiors never fear a player and "
                + "always fight normally. Detection requires Character.InInterior() and "
                + "Location.GetLocation(position) returning a Location with m_hasInterior true. "
                + "Player-built buildings and modded interiors without Location.m_hasInterior keep "
                + "the normal comparison. Applies to both ScoreFormula and ArmorBiome."
        );

        string[] knownBiomes = BiomeCatalog.GetKnownBiomeNames();
        DiagnosticConfig.Bind(Config);
        ScoringConfig.Bind(Config, knownBiomes);

        TakeLegacyCommands();
        CommandName = CommandConfig.BindCommandName(Config);

        GearScore.ReloadFormula();
        ArmorBiomeConfig.ReloadBiomeOrder(knownBiomes);
        ConsoleCommands.Refresh();
        _nextConfigCheckTime = Time.unscaledTime + ConfigCheckInterval;
        _nextBiomeRefreshTime = Time.unscaledTime + BiomeRefreshInterval;
        EnemyFear.Initialize();
        Patches.BaseAI_FindEnemy_SkipFearedPlayers.Initialize();
        _harmony = new Harmony(PluginGUID);
        _harmony.PatchAll();
        Config.SettingChanged += OnConfigSettingChanged;
        Config.ConfigReloaded += OnConfigReloaded;
        _configWriteTimeUtc = ReadConfigWriteTimeUtc(Config.ConfigFilePath);
        ArmorBiomeScore.RequestLocalArmorRefresh();
        Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
        Log.LogInfo(
            $"Enabled={Enabled.Value}, ExcludeBosses={ExcludeBosses.Value}, "
                + $"ExcludeDungeons={ExcludeDungeons.Value}, "
                + $"DetailedLogs={DiagnosticConfig.DetailedLogs.Value}, "
                + $"ScoreMethod={ScoringConfig.Method.Value}, "
                + $"{ScoringConfig.FormatLogFields()}, "
                + $"CommandName={CommandName.Value}"
        );
    }

    /// <summary>
    /// Removes the old separate command name entries from the Commands
    /// section through CommandConfig before CommandName is bound.
    /// </summary>
    private void TakeLegacyCommands()
    {
        CommandConfig.RemoveLegacyEntries(Config);
    }

    private void Update()
    {
        if (Time.unscaledTime >= _nextConfigCheckTime)
        {
            _nextConfigCheckTime = Time.unscaledTime + ConfigCheckInterval;
            DateTime writeTime = ReadConfigWriteTimeUtc(Config.ConfigFilePath);
            if (writeTime != DateTime.MinValue && writeTime != _configWriteTimeUtc)
            {
                _configWriteTimeUtc = writeTime;
                try
                {
                    Config.Reload();
                    GearScore.ReloadFormula();
                    if (ArmorBiomeConfig.ReloadBiomeOrder(BiomeCatalog.GetKnownBiomeNames()))
                        _configWriteTimeUtc = ReadConfigWriteTimeUtc(Config.ConfigFilePath);
                    ConsoleCommands.Refresh();
                    ArmorBiomeScore.RequestLocalArmorRefresh();
                    Log.LogInfo(
                        $"Configuration reloaded. Enabled={Enabled.Value}, ExcludeBosses={ExcludeBosses.Value}, "
                            + $"ExcludeDungeons={ExcludeDungeons.Value}, "
                            + $"DetailedLogs={DiagnosticConfig.DetailedLogs.Value}, "
                            + $"ScoreMethod={ScoringConfig.Method.Value}, "
                            + $"{ScoringConfig.FormatLogFields()}, "
                            + $"CommandName={CommandName.Value}"
                    );
                }
                catch (Exception ex)
                {
                    Log.LogWarning($"Could not reload configuration: {ex.Message}");
                }
            }
        }

        if (Time.unscaledTime >= _nextBiomeRefreshTime)
        {
            _nextBiomeRefreshTime = Time.unscaledTime + BiomeRefreshInterval;
            string[] orderBefore = ArmorBiomeConfig.ActiveOrder;
            if (
                ArmorBiomeConfig.RefreshBiomeOrderIfCatalogChanged(
                    BiomeCatalog.GetKnownBiomeNames()
                )
            )
                _configWriteTimeUtc = ReadConfigWriteTimeUtc(Config.ConfigFilePath);
            if (!ReferenceEquals(orderBefore, ArmorBiomeConfig.ActiveOrder))
                ArmorBiomeScore.RequestLocalArmorRefresh();
        }

        if (ArmorBiomeScore.ConsumeLocalArmorRefresh())
        {
            Player player = Player.m_localPlayer;
            ArmorBiomeScore.LogArmorDetailsIfEnabled(player);
            ArmorBiomeScore.ShowArmorMessageIfEnabled(player);
            ArmorBiomeScore.RefreshPauseMessage(player);
        }
    }

    private void OnConfigSettingChanged(object sender, SettingChangedEventArgs e)
    {
        ArmorBiomeScore.RequestLocalArmorRefresh();
    }

    private void OnConfigReloaded(object sender, EventArgs e)
    {
        ArmorBiomeScore.RequestLocalArmorRefresh();
    }

    private void OnGUI()
    {
        if (Event.current == null || Event.current.type != EventType.Repaint)
            return;
        Player player = Player.m_localPlayer;
        if (player == null || !Menu.IsActive())
            return;
        string message = ArmorBiomeScore.GetCachedBiomeMessage(player);
        if (message == null)
            return;
        int fontSize = ArmorBiomeConfig.GetPauseMessageFontSize();
        if (_pauseMessageStyle == null)
        {
            _pauseMessageStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = fontSize,
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
            };
            _pauseMessageStyle.normal.textColor = Color.white;
        }
        _pauseMessageStyle.fontSize = fontSize;
        int x = ArmorBiomeConfig.GetPauseMessageX();
        int y = ArmorBiomeConfig.GetPauseMessageY();
        GUI.Label(
            new Rect(
                x,
                y,
                ArmorBiomeConfig.GetPauseMessageWidth(),
                Mathf.Max(0f, Screen.height - y)
            ),
            message,
            _pauseMessageStyle
        );
    }

    private static DateTime ReadConfigWriteTimeUtc(string path)
    {
        try
        {
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
        catch (IOException)
        {
            return DateTime.MinValue;
        }
        catch (UnauthorizedAccessException)
        {
            return DateTime.MinValue;
        }
    }

    private void OnDestroy()
    {
        Config.SettingChanged -= OnConfigSettingChanged;
        Config.ConfigReloaded -= OnConfigReloaded;
        ConsoleCommands.UnregisterAll();
        _harmony?.UnpatchSelf();
    }
}
