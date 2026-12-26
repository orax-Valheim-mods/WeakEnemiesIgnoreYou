using System;
using System.IO;
using System.Threading;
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
    public const string PluginVersion = "0.2.0";

    // Fallback poll interval for the config file, used only when the file
    // watcher cannot start.
    private const float ConfigCheckInterval = 1f;

    // Biome catalog refresh builds name lists, reads Enum.GetNames and walks
    // the BiomeManager registry, so it runs every minute: modded biomes are
    // still picked up, at most one interval later.
    private const float BiomeRefreshInterval = 60f;

    internal static ManualLogSource Log;

    internal static ConfigEntry<bool> Enabled;
    internal static ConfigEntry<bool> ExcludeBosses;
    internal static ConfigEntry<bool> ExcludeDungeons;
    internal static ConfigEntry<string> CommandName;

    private static float _nextBiomeRefreshTime;
    private float _nextConfigCheckTime;
    private Harmony _harmony;
    private DateTime _configWriteTimeUtc;
    private FileSystemWatcher _configWatcher;
    private string _configFileName;
    private int _configFileChangePending;
    private int _configWatcherFailed;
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
        StartConfigWatcher();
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
        if (ConsumeConfigFileChange())
        {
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
                    ArmorBiomeScore.RequestIndexRebuild();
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
            {
                _configWriteTimeUtc = ReadConfigWriteTimeUtc(Config.ConfigFilePath);
                ArmorBiomeScore.RequestIndexRebuild();
                ArmorBiomeScore.RequestLocalArmorRefresh();
            }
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
        ArmorBiomeScore.RequestIndexRebuild();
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

    /// <summary>
    /// Starts a FileSystemWatcher on the config directory so config file
    /// changes come from the operating system instead of a periodic timestamp
    /// poll on the main thread. The events arrive on a background thread and
    /// only set a pending flag that Update consumes. When the watcher cannot
    /// start, Update keeps the periodic timestamp poll as a fallback.
    /// </summary>
    private void StartConfigWatcher()
    {
        string path = Config != null ? Config.ConfigFilePath : null;
        if (string.IsNullOrEmpty(path))
            return;
        string directory = Path.GetDirectoryName(path);
        string fileName = Path.GetFileName(path);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
            return;
        FileSystemWatcher watcher = null;
        try
        {
            _configFileName = fileName;
            watcher = new FileSystemWatcher
            {
                Path = directory,
                Filter = "*",
                IncludeSubdirectories = false,
            };
            watcher.Changed += OnConfigFileEvent;
            watcher.Created += OnConfigFileEvent;
            watcher.Deleted += OnConfigFileEvent;
            watcher.Renamed += OnConfigFileRenamed;
            watcher.Error += OnConfigWatcherError;
            _configWatcher = watcher;
            watcher.EnableRaisingEvents = true;
            // Check the file timestamp once on the next Update so a change
            // made between the baseline read and the watcher start is seen.
            Interlocked.Exchange(ref _configFileChangePending, 1);
        }
        catch (Exception ex)
        {
            _configWatcher = null;
            _configFileName = null;
            if (watcher != null)
            {
                try
                {
                    watcher.Dispose();
                }
                catch (Exception) { }
            }
            Interlocked.Exchange(ref _configFileChangePending, 0);
            Log.LogWarning(
                "Could not watch the configuration file, using the periodic check instead: "
                    + ex.Message
            );
        }
    }

    /// <summary>
    /// Handles a config directory change from the watcher thread. Only the
    /// configured file sets the pending flag; the flag is consumed by Update.
    /// </summary>
    private void OnConfigFileEvent(object sender, FileSystemEventArgs e)
    {
        if (!IsConfigFileName(e.Name))
            return;
        Interlocked.Exchange(ref _configFileChangePending, 1);
    }

    /// <summary>
    /// Handles a rename in the config directory, including an editor that
    /// saves by replacing the config file with a temporary file.
    /// </summary>
    private void OnConfigFileRenamed(object sender, RenamedEventArgs e)
    {
        if (!IsConfigFileName(e.Name) && !IsConfigFileName(e.OldName))
            return;
        Interlocked.Exchange(ref _configFileChangePending, 1);
    }

    /// <summary>
    /// Handles a watcher error. A buffer overflow drops individual events but
    /// the watcher keeps running, so the pending flag makes Update compare the
    /// file timestamp once and catch up. Any other error stops the watcher, so
    /// Update disposes it and falls back to the periodic timestamp poll.
    /// </summary>
    private void OnConfigWatcherError(object sender, ErrorEventArgs e)
    {
        if (e?.GetException() is not InternalBufferOverflowException)
            Interlocked.Exchange(ref _configWatcherFailed, 1);
        Interlocked.Exchange(ref _configFileChangePending, 1);
    }

    private bool IsConfigFileName(string name)
    {
        return !string.IsNullOrEmpty(name)
            && string.Equals(name, _configFileName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns true when the config file may have changed: the watcher raised
    /// an event since the last check, or, when no watcher is active, the
    /// fallback poll interval elapsed. Update then reads the file timestamp
    /// once and reloads only when it differs, so the mod's own config writes
    /// and repeated events from one save do not trigger a reload. A fatal
    /// watcher error disposes the watcher and switches to the periodic poll.
    /// </summary>
    private bool ConsumeConfigFileChange()
    {
        if (_configWatcher != null)
        {
            if (Interlocked.Exchange(ref _configWatcherFailed, 0) != 0)
            {
                DisposeConfigWatcher();
                Log.LogWarning(
                    "Configuration file watcher stopped after an error, using the periodic check instead."
                );
                _nextConfigCheckTime = Time.unscaledTime + ConfigCheckInterval;
            }
            return Interlocked.Exchange(ref _configFileChangePending, 0) != 0;
        }
        if (Time.unscaledTime < _nextConfigCheckTime)
            return false;
        _nextConfigCheckTime = Time.unscaledTime + ConfigCheckInterval;
        return true;
    }

    private void DisposeConfigWatcher()
    {
        FileSystemWatcher watcher = _configWatcher;
        _configWatcher = null;
        if (watcher == null)
            return;
        try
        {
            watcher.EnableRaisingEvents = false;
            watcher.Changed -= OnConfigFileEvent;
            watcher.Created -= OnConfigFileEvent;
            watcher.Deleted -= OnConfigFileEvent;
            watcher.Renamed -= OnConfigFileRenamed;
            watcher.Error -= OnConfigWatcherError;
            watcher.Dispose();
        }
        catch (Exception) { }
    }

    private void OnDestroy()
    {
        DisposeConfigWatcher();
        Config.SettingChanged -= OnConfigSettingChanged;
        Config.ConfigReloaded -= OnConfigReloaded;
        ConsoleCommands.UnregisterAll();
        _harmony?.UnpatchSelf();
    }
}
