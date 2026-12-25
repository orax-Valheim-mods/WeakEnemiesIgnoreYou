using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using BepInEx.Configuration;

namespace WeakEnemiesIgnoreYou.Tests;

/// <summary>
/// Checks the BepInEx loading chain in the Gale dev profile without launching
/// the game: plugin entry point metadata, GUID uniqueness, dependency
/// resolution, Script Engine scanning rules and the deployed DLL hash.
/// </summary>
internal static class ProfileVerificationTests
{
    private const string ExpectedGuid = "orax.WeakEnemiesIgnoreYou";
    private const string ExpectedName = "WeakEnemiesIgnoreYou";
    private const string ExpectedVersion = "0.1.0";
    private const string ScriptEngineGuid = "com.bepis.bepinex.scriptengine";

    private static readonly string[] RuntimeDependencies =
    {
        "Microsoft.Bcl.AsyncInterfaces.dll",
        "Microsoft.Extensions.DependencyInjection.Abstractions.dll",
        "Microsoft.Extensions.Logging.Abstractions.dll",
        "NCalc.Core.dll",
        "NCalc.Domain.dll",
        "NCalc.Parser.dll",
        "System.Buffers.dll",
        "System.Collections.Immutable.dll",
        "System.Memory.dll",
        "System.Numerics.Vectors.dll",
        "System.Runtime.CompilerServices.Unsafe.dll",
        "System.Text.Encodings.Web.dll",
        "System.Text.Json.dll",
        "System.Threading.Tasks.Extensions.dll",
    };

    public static void Run(string profilePath, string modDllPath, string gameAssemblyPath)
    {
        string bepInEx = Path.Combine(profilePath, "BepInEx");
        string core = Path.Combine(bepInEx, "core");
        string plugins = Path.Combine(bepInEx, "plugins");
        string scripts = Path.Combine(bepInEx, "scripts");
        string config = Path.Combine(bepInEx, "config");
        string managed = Path.GetDirectoryName(gameAssemblyPath);
        string deployedDll = Path.Combine(scripts, ExpectedName, ExpectedName + ".dll");

        Check.Group(
            "profile layout and deployed DLL",
            () =>
                VerifyLayout(
                    profilePath,
                    bepInEx,
                    core,
                    plugins,
                    scripts,
                    config,
                    managed,
                    deployedDll,
                    modDllPath
                )
        );
        Check.Group("plugin entry point metadata", () => VerifyEntryPoint(modDllPath, core));
        Check.Group(
            "assembly dependencies resolvable in profile",
            () => VerifyDependencies(modDllPath, deployedDll, core, plugins, scripts, managed)
        );
        Check.Group(
            "GUID uniqueness and name conflicts in profile",
            () => VerifyUniqueGuid(plugins, scripts, deployedDll)
        );
        Check.Group(
            "Script Engine scans the scripts folder",
            () => VerifyScriptEngine(bepInEx, plugins, scripts, config, deployedDll)
        );
        Check.Group("mod config in profile", () => VerifyModConfig(config));
    }

    private static void VerifyLayout(
        string profilePath,
        string bepInEx,
        string core,
        string plugins,
        string scripts,
        string config,
        string managed,
        string deployedDll,
        string modDllPath
    )
    {
        Check.True("profile directory exists", Directory.Exists(profilePath), profilePath);
        Check.True("BepInEx directory exists", Directory.Exists(bepInEx), bepInEx);
        Check.True("BepInEx core directory exists", Directory.Exists(core), core);
        Check.True("BepInEx plugins directory exists", Directory.Exists(plugins), plugins);
        Check.True("BepInEx scripts directory exists", Directory.Exists(scripts), scripts);
        Check.True("BepInEx config directory exists", Directory.Exists(config), config);
        Check.True("Valheim Managed directory exists", Directory.Exists(managed), managed);

        Check.True("deployed DLL exists", File.Exists(deployedDll), deployedDll);
        Check.True(
            "deployed PDB exists (Script Engine reads symbols)",
            File.Exists(Path.Combine(Path.GetDirectoryName(deployedDll), ExpectedName + ".pdb"))
        );
        Check.True("deployed MDB exists", File.Exists(deployedDll + ".mdb"));
        Check.Equal(
            "deployed folder name matches assembly name",
            ExpectedName,
            Path.GetFileName(Path.GetDirectoryName(deployedDll))
        );
        if (File.Exists(deployedDll) && File.Exists(modDllPath))
        {
            string builtHash = Hash(modDllPath);
            string deployedHash = Hash(deployedDll);
            Check.Equal("deployed DLL hash matches built DLL", builtHash, deployedHash);
            Check.Info($"deployed DLL SHA256: {deployedHash}");
        }

        string deployedDirectory = Path.GetDirectoryName(deployedDll);
        string manualDirectory = Path.Combine(plugins, "_manual_install", ExpectedName);
        List<string> sameName = Directory
            .EnumerateFiles(plugins, ExpectedName + ".dll", SearchOption.AllDirectories)
            .Concat(
                Directory.EnumerateFiles(
                    scripts,
                    ExpectedName + ".dll",
                    SearchOption.AllDirectories
                )
            )
            .Select(Path.GetFullPath)
            .ToList();
        Check.Equal(
            "only one WeakEnemiesIgnoreYou.dll copy exists in the profile",
            1,
            sameName.Count
        );
        Check.True(
            "the copy is the deployed script DLL",
            sameName.Count == 1
                && string.Equals(
                    sameName[0],
                    Path.GetFullPath(deployedDll),
                    StringComparison.OrdinalIgnoreCase
                )
        );

        Check.True(
            "obsolete manual install folder is removed",
            !Directory.Exists(manualDirectory),
            manualDirectory
        );
        if (Directory.Exists(deployedDirectory))
        {
            string[] expectedScriptFiles =
            {
                ExpectedName + ".dll",
                ExpectedName + ".dll.mdb",
                ExpectedName + ".pdb",
            };
            List<string> scriptFiles = Directory
                .EnumerateFiles(deployedDirectory, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Check.Equal(
                "scripts folder contains only WeakEnemiesIgnoreYou.dll, PDB and MDB",
                string.Join(
                    ", ",
                    expectedScriptFiles.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                ),
                string.Join(", ", scriptFiles)
            );
            foreach (string dependency in RuntimeDependencies)
            {
                Check.True(
                    $"runtime dependency {dependency} is not in the scripts folder",
                    !File.Exists(Path.Combine(deployedDirectory, dependency)),
                    Path.Combine(deployedDirectory, dependency)
                );
            }
        }
    }

    private static void VerifyEntryPoint(string modDllPath, string core)
    {
        using AssemblyMetadata mod = new AssemblyMetadata(modDllPath);
        IReadOnlyList<PluginAttributeData> plugins = mod.GetAllBepInPluginAttributes();
        Check.Equal("mod DLL declares exactly one BepInPlugin attribute", 1, plugins.Count);
        if (plugins.Count != 1)
            return;

        PluginAttributeData plugin = plugins[0];
        Check.Equal("plugin type", "WeakEnemiesIgnoreYou.WeakEnemiesIgnoreYou", plugin.TypeName);
        Check.Equal("plugin base type", "BepInEx.BaseUnityPlugin", plugin.BaseType);
        Check.Equal("plugin GUID", ExpectedGuid, plugin.Guid);
        Check.Equal("plugin name", ExpectedName, plugin.Name);
        Check.Equal("plugin version", ExpectedVersion, plugin.Version);
        Check.True(
            "plugin GUID format is valid",
            Regex.IsMatch(plugin.Guid ?? "", "^[A-Za-z0-9_.]+$")
        );

        TypeData type = mod.GetType(plugin.TypeName);
        Check.True(
            "plugin type is a concrete class",
            (type.Attributes & TypeAttributes.Abstract) == 0
                && (type.Attributes & TypeAttributes.Interface) == 0
        );
        MethodData awake = type.Methods.FirstOrDefault(m =>
            m.Name == "Awake" && m.Parameters.Count == 0
        );
        Check.True("plugin has Awake()", awake != null);
        if (awake != null)
        {
            Check.True(
                "Awake is an instance void method",
                awake.ReturnType == "void" && (awake.Attributes & MethodAttributes.Static) == 0
            );
        }

        var awakeIl = mod.DecodeIl(plugin.TypeName, "Awake");
        int ctorIndex = IndexOfCall(awakeIl, "HarmonyLib.Harmony", ".ctor");
        Check.True(
            "Awake creates Harmony with the plugin GUID",
            ctorIndex > 0 && awakeIl[ctorIndex - 1].StringValue == ExpectedGuid
        );
        Check.True(
            "Awake calls Harmony.PatchAll",
            HasCall(awakeIl, "HarmonyLib.Harmony", "PatchAll")
        );
        Check.True(
            "Awake initializes the EnemyFear reflection cache before patching",
            HasCall(awakeIl, "WeakEnemiesIgnoreYou.EnemyFear", "Initialize")
        );
        Check.True(
            "Awake initializes the FindEnemy BaseAI.m_character field ref before patching",
            HasCall(
                awakeIl,
                "WeakEnemiesIgnoreYou.Patches/BaseAI_FindEnemy_SkipFearedPlayers",
                "Initialize"
            )
        );
        Check.True(
            "Awake logs the loaded message",
            HasCall(awakeIl, "BepInEx.Logging.ManualLogSource", "LogInfo")
        );
        Check.True(
            "Awake subscribes to config setting changes and reloads for event-driven armor refresh",
            HasCall(awakeIl, "BepInEx.Configuration.ConfigFile", "add_SettingChanged")
                && HasCall(awakeIl, "BepInEx.Configuration.ConfigFile", "add_ConfigReloaded")
        );
        Check.True(
            "Awake requests one initial armor refresh",
            HasCall(awakeIl, "WeakEnemiesIgnoreYou.ArmorBiomeScore", "RequestLocalArmorRefresh")
        );
        var settingChangedHandler = mod.DecodeIl(plugin.TypeName, "OnConfigSettingChanged");
        var configReloadedHandler = mod.DecodeIl(plugin.TypeName, "OnConfigReloaded");
        Check.True(
            "Config setting change and reload handlers request an armor refresh and the reload handler requests an index rebuild",
            HasCall(
                settingChangedHandler,
                "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                "RequestLocalArmorRefresh"
            )
                && !HasCall(
                    settingChangedHandler,
                    "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                    "RequestIndexRebuild"
                )
                && HasCall(
                    configReloadedHandler,
                    "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                    "RequestLocalArmorRefresh"
                )
                && HasCall(
                    configReloadedHandler,
                    "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                    "RequestIndexRebuild"
                )
        );
        Check.Equal(
            "Awake binds the three General config entries directly",
            3,
            awakeIl.Count(i =>
                i.TargetType == "BepInEx.Configuration.ConfigFile" && i.TargetMember == "Bind"
            )
        );
        const string CommandConfigType = "WeakEnemiesIgnoreYou.CommandConfig";
        const string DiagnosticConfigType = "WeakEnemiesIgnoreYou.DiagnosticConfig";
        const string ScoringConfigType = "WeakEnemiesIgnoreYou.ScoringConfig";
        const string ScoringMethodType = "WeakEnemiesIgnoreYou.IScoringMethod";
        const string ScoreFormulaConfigType = "WeakEnemiesIgnoreYou.ScoreFormulaConfig";
        const string ScoreFormulaMethodType = "WeakEnemiesIgnoreYou.ScoreFormulaMethod";
        const string ArmorBiomeConfigType = "WeakEnemiesIgnoreYou.ArmorBiomeConfig";
        const string LegacyConfigMigrationType = "WeakEnemiesIgnoreYou.LegacyConfigMigration";
        const string ArmorBiomeMethodType = "WeakEnemiesIgnoreYou.ArmorBiomeMethod";
        const string ArmorBiomeNameRulesType = "WeakEnemiesIgnoreYou.ArmorBiomeNameRules";
        var bindCommandNameIl = mod.DecodeIl(CommandConfigType, "BindCommandName");
        Check.Equal(
            "CommandConfig.BindCommandName binds one config entry",
            1,
            bindCommandNameIl.Count(i =>
                i.TargetType == "BepInEx.Configuration.ConfigFile" && i.TargetMember == "Bind"
            )
        );
        var diagnosticBindIl = mod.DecodeIl(DiagnosticConfigType, "Bind");
        var scoringBindIl = mod.DecodeIl(ScoringConfigType, "Bind");
        var scoreFormulaBindIl = mod.DecodeIl(ScoreFormulaConfigType, "Bind");
        var armorBiomeBindIl = mod.DecodeIl(ArmorBiomeConfigType, "Bind");
        var armorBiomeBindDiagnosticsIl = mod.DecodeIl(ArmorBiomeConfigType, "BindDiagnostics");
        Check.True(
            "Awake delegates configuration binding to DiagnosticConfig and ScoringConfig",
            HasCall(awakeIl, DiagnosticConfigType, "Bind")
                && HasCall(awakeIl, ScoringConfigType, "Bind")
                && HasCall(awakeIl, "WeakEnemiesIgnoreYou.BiomeCatalog", "GetKnownBiomeNames")
        );
        Check.True(
            "ScoringConfig.Bind delegates config and diagnostics bindings to the registered methods",
            HasCall(scoringBindIl, ScoringMethodType, "BindConfig")
                && HasCall(scoringBindIl, ScoringMethodType, "BindDiagnostics")
        );
        Check.True(
            "ScoreFormulaMethod binds its configuration and the ArmorBiome method binds its configuration and diagnostics",
            HasCall(
                mod.DecodeIl(ScoreFormulaMethodType, "BindConfig"),
                ScoreFormulaConfigType,
                "Bind"
            )
                && HasCall(
                    mod.DecodeIl(ArmorBiomeMethodType, "BindConfig"),
                    ArmorBiomeConfigType,
                    "Bind"
                )
                && HasCall(
                    mod.DecodeIl(ArmorBiomeMethodType, "BindDiagnostics"),
                    ArmorBiomeConfigType,
                    "BindDiagnostics"
                )
        );
        Check.True(
            "DiagnosticConfig binds DetailedLogs in the Diagnostics section with default false",
            HasBindInSection(diagnosticBindIl, "DetailedLogs", "Diagnostics")
                && GetConfigDefault(diagnosticBindIl, "DetailedLogs") == 0
        );
        Check.True(
            "ArmorBiomeConfig binds ArmorIngredientLogs separately in the Diagnostics section with default false",
            HasBindInSection(armorBiomeBindDiagnosticsIl, "ArmorIngredientLogs", "Diagnostics")
                && GetConfigDefault(armorBiomeBindDiagnosticsIl, "ArmorIngredientLogs") == 0
        );
        string armorIngredientLogsDescription = string.Join(
            " ",
            armorBiomeBindDiagnosticsIl.Select(i => i.StringValue).Where(value => value != null)
        );
        Check.True(
            "ArmorIngredientLogs description documents the armor category, ingredients, retained biomes and independence",
            armorIngredientLogsDescription.Contains(
                "equipped armor pieces",
                StringComparison.Ordinal
            )
                && armorIngredientLogsDescription.Contains(
                    "recipe ingredient",
                    StringComparison.Ordinal
                )
                && armorIngredientLogsDescription.Contains(
                    "biome retained",
                    StringComparison.Ordinal
                )
                && armorIngredientLogsDescription.Contains(
                    "WeakEnemiesIgnoreYou armor:",
                    StringComparison.Ordinal
                )
                && armorIngredientLogsDescription.Contains(
                    "Independent of DetailedLogs",
                    StringComparison.Ordinal
                )
        );
        string detailedLogsDescription = string.Join(
            " ",
            diagnosticBindIl.Select(i => i.StringValue).Where(value => value != null)
        );
        Check.True(
            "DetailedLogs description documents the biome, rank, margin and decisions",
            detailedLogsDescription.Contains("armor biome", StringComparison.Ordinal)
                && detailedLogsDescription.Contains("origin biome", StringComparison.Ordinal)
                && detailedLogsDescription.Contains("ArmorBiomeMargin", StringComparison.Ordinal)
                && detailedLogsDescription.Contains("decision: fear", StringComparison.Ordinal)
                && detailedLogsDescription.Contains("retaliation", StringComparison.Ordinal)
                && detailedLogsDescription.Contains("vanilla", StringComparison.Ordinal)
        );
        Check.True(
            "ScoreFormulaConfig binds ScoreFormula and EnemyScoreFormula with their default formulas in Scoring",
            HasBindInSection(scoreFormulaBindIl, "ScoreFormula", "Scoring")
                && HasBindInSection(scoreFormulaBindIl, "EnemyScoreFormula", "Scoring")
                && scoreFormulaBindIl.Any(i => i.StringValue == "ScoreFormula")
                && scoreFormulaBindIl.Any(i => i.StringValue == "EnemyScoreFormula")
                && scoreFormulaBindIl.Any(i => i.StringValue == FormulaRules.DefaultFormula)
                && scoreFormulaBindIl.Any(i => i.StringValue == FormulaRules.DefaultEnemyFormula)
        );
        Check.True(
            "ScoreFormula and EnemyScoreFormula descriptions match the short config descriptions without the README details",
            scoreFormulaBindIl.Any(i => i.StringValue == ScoreFormulaConfig.Description)
                && scoreFormulaBindIl.Any(i => i.StringValue == ScoreFormulaConfig.EnemyDescription)
                && ScoreFormulaConfig.Description.Contains(
                    "Placeholders:",
                    StringComparison.Ordinal
                )
                && ScoreFormulaConfig.Description.Contains(
                    "{eitr} (total Eitr).",
                    StringComparison.Ordinal
                )
                && ScoreFormulaConfig.EnemyDescription.Contains(
                    "Placeholders:",
                    StringComparison.Ordinal
                )
                && ScoreFormulaConfig.EnemyDescription.Contains(
                    "{level} (star level, 1 for no stars)",
                    StringComparison.Ordinal
                )
                && !ScoreFormulaConfig.Description.Contains("Supports +", StringComparison.Ordinal)
                && !ScoreFormulaConfig.Description.Contains(
                    "clamped to 0",
                    StringComparison.Ordinal
                )
                && !ScoreFormulaConfig.Description.Contains(
                    "falls back to the default formula",
                    StringComparison.Ordinal
                )
                && !ScoreFormulaConfig.EnemyDescription.Contains(
                    "Supports +",
                    StringComparison.Ordinal
                )
                && !ScoreFormulaConfig.EnemyDescription.Contains(
                    "clamped to 0",
                    StringComparison.Ordinal
                )
                && !ScoreFormulaConfig.EnemyDescription.Contains(
                    "falls back to the default formula",
                    StringComparison.Ordinal
                )
        );
        var scoringMethodRulesCctor = mod.DecodeIl(
            "WeakEnemiesIgnoreYou.ScoringMethodRules",
            ".cctor"
        );
        Check.True(
            "ScoringConfig binds ScoreMethod in Scoring with ArmorBiome default and both choices",
            HasBindInSection(scoringBindIl, "ScoreMethod", "Scoring")
                && GetConfigStringDefault(scoringBindIl, "ScoreMethod")
                    == ScoringMethodRules.ArmorBiomeMethod
                && scoringBindIl.Any(i =>
                    i.OpCode == "ldsfld"
                    && i.TargetType == "WeakEnemiesIgnoreYou.ScoringMethodRules"
                    && i.TargetMember == "MethodNames"
                )
                && scoringMethodRulesCctor.Any(i =>
                    i.StringValue == ScoringMethodRules.ScoreFormulaMethod
                )
                && scoringMethodRulesCctor.Any(i =>
                    i.StringValue == ScoringMethodRules.ArmorBiomeMethod
                )
        );
        Check.True(
            "ScoringConfig binds ScoringCacheDuration in Scoring with default 1 second and a 0.05 to 10 second range",
            HasBindInSection(scoringBindIl, "ScoringCacheDuration", "Scoring")
                && GetConfigFloatDefault(scoringBindIl, "ScoringCacheDuration") == 1.0
                && HasConfigFloatRange(scoringBindIl, "ScoringCacheDuration", 0.05, 10.0)
        );
        string scoringCacheDescription = string.Join(
            " ",
            scoringBindIl.Select(i => i.StringValue).Where(value => value != null)
        );
        Check.True(
            "ScoringCacheDuration description documents the caches, default, range and direct equipment changes",
            scoringCacheDescription.Contains("gear scores (ScoreFormula)", StringComparison.Ordinal)
                && scoringCacheDescription.Contains(
                    "armor biome results (ArmorBiome)",
                    StringComparison.Ordinal
                )
                && scoringCacheDescription.Contains(
                    "Crown of Valheim state",
                    StringComparison.Ordinal
                )
                && scoringCacheDescription.Contains(
                    "uncrowned loaded player",
                    StringComparison.Ordinal
                )
                && scoringCacheDescription.Contains(
                    "change in the loaded players",
                    StringComparison.Ordinal
                )
                && scoringCacheDescription.Contains("Default 1", StringComparison.Ordinal)
                && scoringCacheDescription.Contains("0.05 to 10", StringComparison.Ordinal)
                && scoringCacheDescription.Contains(
                    "another mod changing equipped items directly",
                    StringComparison.Ordinal
                )
        );
        var getCacheDuration = mod.DecodeIl(ScoringConfigType, "GetCacheDuration");
        Check.True(
            "ScoringConfig.GetCacheDuration falls back to the default, rejects NaN and clamps to the range",
            HasCall(getCacheDuration, "System.Single", "IsNaN")
                && HasCall(getCacheDuration, ScoringConfigType, "get_CacheDuration")
                && getCacheDuration.Any(i =>
                    i.FloatValue.HasValue && Math.Abs(i.FloatValue.Value - 1.0) < 1e-6
                )
                && getCacheDuration.Any(i =>
                    i.FloatValue.HasValue && Math.Abs(i.FloatValue.Value - 0.05) < 1e-6
                )
                && getCacheDuration.Any(i =>
                    i.FloatValue.HasValue && Math.Abs(i.FloatValue.Value - 10.0) < 1e-6
                )
        );
        var scoringLogFields = mod.DecodeIl(ScoringConfigType, "FormatLogFields");
        Check.True(
            "ScoringConfig.FormatLogFields includes ScoringCacheDuration",
            scoringLogFields.Any(i =>
                i.StringValue != null && i.StringValue.Contains("ScoringCacheDuration=")
            ) && HasCall(scoringLogFields, ScoringConfigType, "GetCacheDuration")
        );
        const string GearScoreType = "WeakEnemiesIgnoreYou.GearScore";
        const string CrownEquipmentType = "WeakEnemiesIgnoreYou.CrownEquipment";
        const string ArmorBiomeScoreType = "WeakEnemiesIgnoreYou.ArmorBiomeScore";
        var getArmorResult = mod.DecodeIl(ArmorBiomeScoreType, "GetPlayerArmorResult");
        Check.True(
            "ArmorBiomeScore.GetPlayerArmorResult uses the configurable scoring cache duration",
            HasCall(getArmorResult, ScoringConfigType, "GetCacheDuration")
        );
        var gearScoreGet = mod.DecodeIl(GearScoreType, "Get");
        Check.True(
            "GearScore.Get uses the configurable scoring cache duration",
            HasCall(gearScoreGet, ScoringConfigType, "GetCacheDuration")
        );
        var gearScoreInvalidate = mod.DecodeIl(GearScoreType, "Invalidate");
        Check.True(
            "GearScore.Invalidate removes the character from the score cache",
            HasStaticField(gearScoreInvalidate, GearScoreType, "Cache")
                && gearScoreInvalidate.Any(i =>
                    i.OpCode == "callvirt" && i.TargetMember == "Remove"
                )
        );
        var crownIsEquipped = mod.DecodeIl(CrownEquipmentType, "IsEquipped");
        Check.True(
            "CrownEquipment.IsEquipped uses the configurable scoring cache duration",
            HasCall(crownIsEquipped, ScoringConfigType, "GetCacheDuration")
        );
        var notifyArmorChanged = mod.DecodeIl(ArmorBiomeScoreType, "NotifyLocalArmorChanged");
        Check.True(
            "NotifyLocalArmorChanged invalidates the local gear score for any equipped or unequipped item",
            HasCall(notifyArmorChanged, GearScoreType, "Invalidate")
        );
        var requestArmorRefresh = mod.DecodeIl(ArmorBiomeScoreType, "RequestLocalArmorRefresh");
        Check.True(
            "RequestLocalArmorRefresh drops only the local player armor result so new settings apply on the refresh",
            HasStaticField(requestArmorRefresh, ArmorBiomeScoreType, "Cache")
                && requestArmorRefresh.Any(i =>
                    i.OpCode == "ldsfld"
                    && i.TargetType == "Player"
                    && i.TargetMember == "m_localPlayer"
                )
                && requestArmorRefresh.Any(i =>
                    i.OpCode == "callvirt" && i.TargetMember == "Remove"
                )
                && !requestArmorRefresh.Any(i =>
                    i.OpCode == "callvirt" && i.TargetMember == "Clear"
                )
        );
        Check.Equal<int?>(
            "ArmorBiomeConfig binds ArmorBiomeMargin in the Scoring section with default 2",
            2,
            GetConfigDefault(armorBiomeBindIl, "ArmorBiomeMargin")
        );
        Check.True(
            "ArmorBiomeMargin is bound in the Scoring section",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomeMargin", "Scoring")
        );
        Check.True(
            "ArmorBiomeConfig binds ArmorBiomeMargin with a 0 to 10 acceptable range for the slider",
            HasConfigIntRange(armorBiomeBindIl, "ArmorBiomeMargin", 0, 10)
        );
        Check.True(
            "ArmorBiomeConfig binds ArmorBiomeChangeMessage in the Scoring section with default true",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomeChangeMessage", "Scoring")
                && GetConfigDefault(armorBiomeBindIl, "ArmorBiomeChangeMessage") == 1
        );
        Check.True(
            "ArmorBiomeConfig binds ArmorBiomePauseMessage in the Scoring section with default true",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomePauseMessage", "Scoring")
                && GetConfigDefault(armorBiomeBindIl, "ArmorBiomePauseMessage") == 1
        );
        string armorBiomeMessageDescription = string.Join(
            " ",
            armorBiomeBindIl.Select(i => i.StringValue).Where(value => value != null)
        );
        Check.True(
            "ArmorBiomeChangeMessage description documents the on-screen message, armor changes and biome groups",
            armorBiomeMessageDescription.Contains("on-screen message", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains(
                    "equipped armor changes",
                    StringComparison.Ordinal
                )
                && armorBiomeMessageDescription.Contains("not aggressive", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("are aggressive", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains(
                    "ScoreMethod is ArmorBiome",
                    StringComparison.Ordinal
                )
                && armorBiomeMessageDescription.Contains(
                    "disable to hide this message",
                    StringComparison.Ordinal
                )
        );
        Check.True(
            "ArmorBiomePauseMessage description documents the pause menu, coordinates and hiding",
            armorBiomeMessageDescription.Contains("pause menu is open", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains(
                    "ArmorBiomePauseMessageX and ArmorBiomePauseMessageY",
                    StringComparison.Ordinal
                )
                && armorBiomeMessageDescription.Contains(
                    "disable to hide this message",
                    StringComparison.Ordinal
                )
        );
        Check.True(
            "ArmorBiomeConfig.Bind migrates the old ArmorBiomeMessage to both message options",
            HasCall(armorBiomeBindIl, ArmorBiomeConfigType, "TakeLegacyArmorMessage")
                && armorBiomeBindIl.Any(i =>
                    i.TargetType == ArmorBiomeConfigType && i.TargetMember == "get_ChangeMessage"
                )
                && armorBiomeBindIl.Any(i =>
                    i.TargetType == ArmorBiomeConfigType && i.TargetMember == "get_PauseMessage"
                )
                && armorBiomeBindIl.Count(i => i.TargetMember == "set_Value") == 2
        );
        var legacyArmorMessageIl = mod.DecodeIl(ArmorBiomeConfigType, "TakeLegacyArmorMessage");
        Check.True(
            "TakeLegacyArmorMessage reads and removes ArmorBiomeMessage in Scoring only when the legacy key exists",
            legacyArmorMessageIl.Any(i => i.StringValue == "Scoring")
                && legacyArmorMessageIl.Any(i => i.StringValue == "ArmorBiomeMessage")
                && HasCall(legacyArmorMessageIl, LegacyConfigMigrationType, "TryTake")
                && !HasCall(legacyArmorMessageIl, "BepInEx.Configuration.ConfigFile", "Bind")
                && !HasCall(legacyArmorMessageIl, "BepInEx.Configuration.ConfigFile", "Save")
        );
        var armorBiomeNameRulesCctor = mod.DecodeIl(ArmorBiomeNameRulesType, ".cctor");
        Check.True(
            "ArmorBiomeConfig binds ArmorBiomeLocalizedNames in Scoring with Localized default and the three mode choices",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomeLocalizedNames", "Scoring")
                && GetConfigStringDefault(armorBiomeBindIl, "ArmorBiomeLocalizedNames")
                    == ArmorBiomeNameRules.LocalizedMode
                && armorBiomeBindIl.Any(i =>
                    i.OpCode == "ldsfld"
                    && i.TargetType == ArmorBiomeNameRulesType
                    && i.TargetMember == "ModeNames"
                )
                && armorBiomeBindIl.Any(i =>
                    i.OpCode == "newobj"
                    && i.TargetType != null
                    && i.TargetType.StartsWith(
                        "BepInEx.Configuration.AcceptableValueList",
                        StringComparison.Ordinal
                    )
                )
                && armorBiomeNameRulesCctor.Any(i =>
                    i.StringValue == ArmorBiomeNameRules.BiomeOrderMode
                )
                && armorBiomeNameRulesCctor.Any(i =>
                    i.StringValue == ArmorBiomeNameRules.EnglishMode
                )
                && armorBiomeNameRulesCctor.Any(i =>
                    i.StringValue == ArmorBiomeNameRules.LocalizedMode
                )
        );
        Check.True(
            "ArmorBiomeLocalizedNames description documents the three modes, game language, fallback and canonical names",
            armorBiomeMessageDescription.Contains(
                "on-screen ArmorBiome messages",
                StringComparison.Ordinal
            )
                && armorBiomeMessageDescription.Contains(
                    "current game language",
                    StringComparison.Ordinal
                )
                && armorBiomeMessageDescription.Contains("BiomeOrder", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("English", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("Localized", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("fall back", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains(
                    "console command keep the canonical biome names",
                    StringComparison.Ordinal
                )
        );
        Check.True(
            "ArmorBiomeConfig.Bind migrates legacy boolean ArmorBiomeLocalizedNames values",
            HasCall(armorBiomeBindIl, ArmorBiomeConfigType, "MigrateLocalizedNames")
        );
        var migrateLocalizedNamesIl = mod.DecodeIl(ArmorBiomeConfigType, "MigrateLocalizedNames");
        Check.True(
            "MigrateLocalizedNames maps legacy booleans to Localized or BiomeOrder and saves",
            HasCall(migrateLocalizedNamesIl, ArmorBiomeNameRulesType, "IsLegacyBoolean")
                && HasCall(migrateLocalizedNamesIl, ArmorBiomeNameRulesType, "NormalizeMode")
                && migrateLocalizedNamesIl.Any(i =>
                    i.TargetType == ArmorBiomeConfigType && i.TargetMember == "get_LocalizedNames"
                )
                && migrateLocalizedNamesIl.Any(i => i.TargetMember == "set_Value")
                && HasCall(migrateLocalizedNamesIl, "BepInEx.Configuration.ConfigFile", "Save")
        );
        Check.True(
            "ArmorBiomeConfig binds message text templates in Scoring with {biomes} defaults",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomeNonAggressiveMessage", "Scoring")
                && GetConfigStringDefault(armorBiomeBindIl, "ArmorBiomeNonAggressiveMessage")
                    == ArmorBiomeMessageRules.DefaultNonAggressiveTemplate
                && HasBindInSection(armorBiomeBindIl, "ArmorBiomeAggressiveMessage", "Scoring")
                && GetConfigStringDefault(armorBiomeBindIl, "ArmorBiomeAggressiveMessage")
                    == ArmorBiomeMessageRules.DefaultAggressiveTemplate
        );
        Check.True(
            "ArmorBiome message text descriptions document the two lines, {biomes} placeholder and defaults",
            armorBiomeMessageDescription.Contains(
                "Text template of the non-aggressive line",
                StringComparison.Ordinal
            )
                && armorBiomeMessageDescription.Contains(
                    "Text template of the aggressive line",
                    StringComparison.Ordinal
                )
                && armorBiomeMessageDescription.Contains("{biomes}", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("biome list", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains(
                    ArmorBiomeMessageRules.DefaultNonAggressiveTemplate,
                    StringComparison.Ordinal
                )
                && armorBiomeMessageDescription.Contains(
                    ArmorBiomeMessageRules.DefaultAggressiveTemplate,
                    StringComparison.Ordinal
                )
        );
        Check.True(
            "ArmorBiomeConfig binds pause message coordinates in Scoring with defaults 20 and 120",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomePauseMessageX", "Scoring")
                && GetConfigDefault(armorBiomeBindIl, "ArmorBiomePauseMessageX") == 20
                && HasBindInSection(armorBiomeBindIl, "ArmorBiomePauseMessageY", "Scoring")
                && GetConfigDefault(armorBiomeBindIl, "ArmorBiomePauseMessageY") == 120
        );
        Check.True(
            "Pause message coordinate descriptions document screen pixels and edges",
            armorBiomeMessageDescription.Contains("from the left edge", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains(
                    "from the top edge",
                    StringComparison.Ordinal
                )
                && armorBiomeMessageDescription.Contains("pause message", StringComparison.Ordinal)
        );
        Check.True(
            "ArmorBiomeConfig binds ArmorBiomePauseMessageFontSize in Scoring with default 18 and an 8 to 48 range",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomePauseMessageFontSize", "Scoring")
                && GetConfigDefault(armorBiomeBindIl, "ArmorBiomePauseMessageFontSize") == 18
                && HasConfigIntRange(armorBiomeBindIl, "ArmorBiomePauseMessageFontSize", 8, 48)
        );
        Check.True(
            "ArmorBiomePauseMessageFontSize description documents pixels, default and slider range",
            armorBiomeMessageDescription.Contains("Font size in pixels", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("Default 18", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("8 to 48 slider", StringComparison.Ordinal)
        );
        Check.True(
            "ArmorBiomeConfig binds ArmorBiomePauseMessageWidth in Scoring with default 1200 and a 100 to 4000 range",
            HasBindInSection(armorBiomeBindIl, "ArmorBiomePauseMessageWidth", "Scoring")
                && GetConfigDefault(armorBiomeBindIl, "ArmorBiomePauseMessageWidth") == 1200
                && HasConfigIntRange(armorBiomeBindIl, "ArmorBiomePauseMessageWidth", 100, 4000)
        );
        Check.True(
            "ArmorBiomePauseMessageWidth description documents width in pixels, default and slider range",
            armorBiomeMessageDescription.Contains("Width in pixels", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains("Default 1200", StringComparison.Ordinal)
                && armorBiomeMessageDescription.Contains(
                    "100 to 4000 slider",
                    StringComparison.Ordinal
                )
        );
        var removeLegacyLineLengthIl = mod.DecodeIl(
            ArmorBiomeConfigType,
            "RemoveLegacyPauseMessageLineLength"
        );
        Check.True(
            "ArmorBiomeConfig.Bind removes the old ArmorBiomePauseMessageLineLength key only when it exists",
            HasCall(armorBiomeBindIl, ArmorBiomeConfigType, "RemoveLegacyPauseMessageLineLength")
                && removeLegacyLineLengthIl.Any(i =>
                    i.StringValue == "ArmorBiomePauseMessageLineLength"
                )
                && HasCall(removeLegacyLineLengthIl, LegacyConfigMigrationType, "RemoveIfExists")
                && !HasCall(removeLegacyLineLengthIl, "BepInEx.Configuration.ConfigFile", "Bind")
                && !HasCall(removeLegacyLineLengthIl, "BepInEx.Configuration.ConfigFile", "Save")
        );
        Check.True(
            "Awake reloads the configured score formula",
            HasCall(awakeIl, "WeakEnemiesIgnoreYou.GearScore", "ReloadFormula")
        );
        var biomeBindIl = mod.DecodeIl(ArmorBiomeConfigType, "BindBiomes");
        Check.True(
            "ArmorBiomeConfig binds BiomeOrder with the default order",
            HasBindInSection(biomeBindIl, "BiomeOrder", "Biomes")
                && biomeBindIl.Any(i => i.StringValue == "BiomeOrder")
                && biomeBindIl.Any(i => i.StringValue == BiomeRules.DefaultOrder)
        );
        Check.True(
            "ArmorBiomeConfig builds the BiomeOrder description from the live accepted biome names",
            HasCall(armorBiomeBindIl, ArmorBiomeConfigType, "BindBiomes")
                && biomeBindIl.Any(i =>
                    i.StringValue != null && i.StringValue.Contains("Accepted names: ")
                )
        );
        Check.True(
            "ArmorBiomeConfig binds AcceptedBiomes with the read-only ConfigurationManager attribute",
            biomeBindIl.Any(i => i.StringValue == "AcceptedBiomes")
                && HasCall(
                    biomeBindIl,
                    "WeakEnemiesIgnoreYou.ConfigurationManagerAttributes",
                    ".ctor"
                )
        );
        Check.True(
            "ArmorBiomeConfig binds the biome settings in the Biomes section",
            HasBindInSection(biomeBindIl, "BiomeOrder", "Biomes")
                && HasBindInSection(biomeBindIl, "AcceptedBiomes", "Biomes")
        );
        Check.True(
            "Awake binds CommandName in the Commands section through CommandConfig with default WeakEnemiesIgnoreYou",
            HasCall(awakeIl, CommandConfigType, "BindCommandName")
                && HasBindInSection(bindCommandNameIl, "CommandName", "Commands")
                && GetConfigStringDefault(bindCommandNameIl, "CommandName")
                    == CommandRules.DefaultCommandName
        );
        Check.True(
            "Awake removes the old separate command entries before binding CommandName",
            HasCall(awakeIl, plugin.TypeName, "TakeLegacyCommands")
                && HasCall(
                    mod.DecodeIl(plugin.TypeName, "TakeLegacyCommands"),
                    CommandConfigType,
                    "RemoveLegacyEntries"
                )
        );
        var legacyCommandsIl = mod.DecodeIl(CommandConfigType, "RemoveLegacyEntries");
        Check.True(
            "RemoveLegacyEntries removes old command entries from Commands only when present",
            legacyCommandsIl.Any(i => i.StringValue == "Commands")
                && legacyCommandsIl.Any(i => i.StringValue == "ArmorInfoCommand")
                && legacyCommandsIl.Any(i => i.StringValue == "ArmorIngredientsCommand")
                && HasCall(legacyCommandsIl, LegacyConfigMigrationType, "RemoveEntriesIfExist")
        );
        var hasLegacyEntryIl = mod.DecodeIl(LegacyConfigMigrationType, "HasEntry");
        Check.True(
            "LegacyConfigMigration.HasEntry scans the raw config file before binding a legacy key",
            HasCall(hasLegacyEntryIl, "System.IO.File", "ReadLines")
                && !HasCall(hasLegacyEntryIl, "BepInEx.Configuration.ConfigFile", "Bind")
        );
        Check.True(
            "Awake registers the configurable console commands and OnDestroy unregisters them",
            HasCall(awakeIl, "WeakEnemiesIgnoreYou.ConsoleCommands", "Refresh")
                && HasCall(
                    mod.DecodeIl(plugin.TypeName, "OnDestroy"),
                    "WeakEnemiesIgnoreYou.ConsoleCommands",
                    "UnregisterAll"
                )
        );
        Check.True(
            "Awake keeps Enabled, ExcludeBosses and ExcludeDungeons in the General section",
            HasBindInSection(awakeIl, "Enabled", "General")
                && HasBindInSection(awakeIl, "ExcludeBosses", "General")
                && HasBindInSection(awakeIl, "ExcludeDungeons", "General")
                && !HasBindInSection(awakeIl, "ScoreFormula", "General")
        );
        Check.True(
            "ScoreFormulaConfig.Bind moves legacy ScoreFormula to the Scoring section",
            HasCall(scoreFormulaBindIl, ScoreFormulaConfigType, "TakeLegacyFormula")
        );
        var legacyScoreIl = mod.DecodeIl(ScoreFormulaConfigType, "TakeLegacyFormula");
        Check.True(
            "TakeLegacyFormula reads the old General ScoreFormula only when it exists",
            legacyScoreIl.Any(i => i.StringValue == "General")
                && legacyScoreIl.Any(i => i.StringValue == "ScoreFormula")
                && HasCall(legacyScoreIl, LegacyConfigMigrationType, "TryTake")
                && !HasCall(legacyScoreIl, "BepInEx.Configuration.ConfigFile", "Bind")
                && !HasCall(legacyScoreIl, "BepInEx.Configuration.ConfigFile", "Save")
        );
        Check.True(
            "ArmorBiomeConfig.BindBiomes moves legacy biome settings to the Biomes section",
            HasCall(biomeBindIl, ArmorBiomeConfigType, "TakeLegacyBiomeOrder")
        );
        var legacyBiomeIl = mod.DecodeIl(ArmorBiomeConfigType, "TakeLegacyBiomeOrder");
        Check.True(
            "TakeLegacyBiomeOrder reads the old order when present and delegates conditional removal",
            legacyBiomeIl.Any(i => i.StringValue == "General")
                && legacyBiomeIl.Any(i => i.StringValue == "BiomeOrder")
                && legacyBiomeIl.Any(i => i.StringValue == "AcceptedBiomes")
                && HasCall(legacyBiomeIl, LegacyConfigMigrationType, "HasEntry")
                && HasCall(legacyBiomeIl, "BepInEx.Configuration.ConfigFile", "Bind")
                && HasCall(legacyBiomeIl, LegacyConfigMigrationType, "RemoveEntriesIfExist")
                && !HasCall(legacyBiomeIl, "BepInEx.Configuration.ConfigFile", "Remove")
                && !HasCall(legacyBiomeIl, "BepInEx.Configuration.ConfigFile", "Save")
        );
        const string AttributesType = "WeakEnemiesIgnoreYou.ConfigurationManagerAttributes";
        Check.True("ConfigurationManagerAttributes type exists", mod.HasType(AttributesType));
        if (mod.HasType(AttributesType))
        {
            Check.True(
                "ConfigurationManagerAttributes declares the ReadOnly field",
                mod.GetType(AttributesType).Fields.Any(field => field.Name == "ReadOnly")
            );
        }
        Check.True(
            "Awake reloads the configured biome order through ArmorBiomeConfig",
            HasCall(awakeIl, ArmorBiomeConfigType, "ReloadBiomeOrder")
        );
        var reloadBiomeOrderIl = mod.DecodeIl(ArmorBiomeConfigType, "ReloadBiomeOrder");
        Check.True(
            "ReloadBiomeOrder parses the order against the live biome catalog",
            HasCall(reloadBiomeOrderIl, ArmorBiomeConfigType, "ApplyBiomeOrder")
        );
        var applyBiomeOrderIl = mod.DecodeIl(ArmorBiomeConfigType, "ApplyBiomeOrder");
        Check.True(
            "ApplyBiomeOrder parses the order, updates AcceptedBiomes and warns on invalid values",
            HasCall(applyBiomeOrderIl, "WeakEnemiesIgnoreYou.BiomeRules", "TryParseOrder")
                && HasCall(applyBiomeOrderIl, ArmorBiomeConfigType, "UpdateAcceptedBiomes")
                && HasCall(applyBiomeOrderIl, "BepInEx.Logging.ManualLogSource", "LogWarning")
                && applyBiomeOrderIl.Any(i =>
                    i.StringValue != null && i.StringValue.Contains("Invalid BiomeOrder:")
                )
        );
        Check.True(
            "ApplyBiomeOrder reuses the ActiveOrder array when the parsed order is unchanged",
            HasCall(applyBiomeOrderIl, ArmorBiomeConfigType, "ReuseEqualOrder")
        );
        var reuseEqualOrderIl = mod.DecodeIl(ArmorBiomeConfigType, "ReuseEqualOrder");
        Check.True(
            "ReuseEqualOrder compares the order entries before replacing the array",
            HasCall(reuseEqualOrderIl, "System.String", "Equals")
        );
        var updateAcceptedBiomesIl = mod.DecodeIl(ArmorBiomeConfigType, "UpdateAcceptedBiomes");
        Check.True(
            "UpdateAcceptedBiomes writes the read-only AcceptedBiomes entry",
            updateAcceptedBiomesIl.Any(i => i.TargetMember == "set_Value")
        );
        const string CatalogType = "WeakEnemiesIgnoreYou.BiomeCatalog";
        Check.True("BiomeCatalog type exists", mod.HasType(CatalogType));
        if (mod.HasType(CatalogType))
        {
            var catalogNamesIl = mod.DecodeIl(CatalogType, "GetKnownBiomeNames");
            Check.True(
                "BiomeCatalog reads accepted names with Enum.GetNames(Heightmap.Biome)",
                HasCall(catalogNamesIl, "System.Enum", "GetNames")
                    && catalogNamesIl.Any(i =>
                        i.OpCode == "ldtoken" && i.Operand == "Heightmap/Biome"
                    )
            );
            Check.True(
                "BiomeCatalog filters accepted names with IsSingleBiome",
                HasCall(catalogNamesIl, CatalogType, "IsSingleBiome")
            );
            var catalogFilterIl = mod.DecodeIl(CatalogType, "IsSingleBiome");
            Check.True(
                "BiomeCatalog filters composite flags with Enum.Parse and BiomeRules.IsSingleBiome",
                HasCall(catalogFilterIl, "System.Enum", "Parse")
                    && HasCall(catalogFilterIl, "WeakEnemiesIgnoreYou.BiomeRules", "IsSingleBiome")
            );
            Check.True(
                "BiomeCatalog adds BiomeManager custom biome names",
                HasCall(catalogNamesIl, CatalogType, "GetBiomeManagerCustomBiomeNames")
            );
            var catalogManagerNamesIl = mod.DecodeIl(
                CatalogType,
                "GetBiomeManagerCustomBiomeNames"
            );
            var catalogDisplayNameIl = mod.DecodeIl(CatalogType, "GetBiomeManagerDisplayName");
            var catalogResolveDisplayIl = mod.DecodeIl(
                CatalogType,
                "ResolveBiomeManagerDisplayNames"
            );
            var catalogDataFieldIl = mod.DecodeIl(CatalogType, "GetBiomeDataField");
            Check.True(
                "BiomeCatalog reads the BiomeManager shared custom biome list through the cached BiomeData field",
                HasCall(catalogManagerNamesIl, "System.AppDomain", "GetData")
                    && catalogManagerNamesIl.Any(i => i.StringValue == "BiomeManager_List_v3")
                    && HasCall(catalogManagerNamesIl, CatalogType, "GetBiomeDataField")
                    && HasCall(catalogDisplayNameIl, CatalogType, "ResolveBiomeManagerDisplayNames")
                    && HasCall(catalogResolveDisplayIl, CatalogType, "GetBiomeDataField")
                    && catalogDataFieldIl.Any(i => i.StringValue == "BiomeData")
                    && HasCall(catalogDataFieldIl, "System.Type", "GetField")
                    && HasCall(catalogDataFieldIl, CatalogType, "GetBiomeManagerType")
            );
            var catalogCustomNameIl = mod.DecodeIl(CatalogType, "GetCustomBiomeName");
            Check.True(
                "BiomeCatalog prefers CustomBiome.DisplayName and falls back to Id",
                catalogCustomNameIl.Any(i => i.StringValue == "DisplayName")
                    && catalogCustomNameIl.Any(i => i.StringValue == "Id")
                    && HasCall(catalogCustomNameIl, CatalogType, "ReadStringField")
            );
            var catalogReadFieldIl = mod.DecodeIl(CatalogType, "ReadStringField");
            Check.True(
                "BiomeCatalog reads CustomBiome fields by reflection",
                HasCall(catalogReadFieldIl, "System.Type", "GetField")
                    && HasCall(catalogReadFieldIl, "System.Reflection.FieldInfo", "GetValue")
            );
            var catalogNameIl = mod.DecodeIl(CatalogType, "GetBiomeName");
            Check.True(
                "BiomeCatalog resolves BiomeManager display names before Enum.GetName",
                HasCall(catalogNameIl, CatalogType, "GetBiomeManagerDisplayName")
                    && HasCall(catalogNameIl, "System.Enum", "GetName")
            );
        }
        Check.True(
            "BiomeRules no longer hardcodes accepted biome names",
            !mod.GetType("WeakEnemiesIgnoreYou.BiomeRules")
                .Methods.Any(m => m.Name == "BuildCanonicalNames")
                && !mod.DecodeIl("WeakEnemiesIgnoreYou.BiomeRules", "TryParseOrder")
                    .Any(i => i.StringValue == "Ocean")
        );
        var pluginCctorIl = mod.DecodeIl(plugin.TypeName, ".cctor");
        Check.True(
            "plugin static constructor installs the dependency resolver before Awake",
            HasCall(pluginCctorIl, "WeakEnemiesIgnoreYou.DependencyResolver", "Install")
        );
        const string ResolverType = "WeakEnemiesIgnoreYou.DependencyResolver";
        Check.True("DependencyResolver type exists", mod.HasType(ResolverType));
        if (mod.HasType(ResolverType))
        {
            var resolverInstallIl = mod.DecodeIl(ResolverType, "Install");
            Check.True(
                "DependencyResolver.Install registers embedded and folder AssemblyResolve handlers",
                resolverInstallIl.Count(i =>
                    i.TargetType == "System.AppDomain" && i.TargetMember == "add_AssemblyResolve"
                ) == 2
            );
            var resolverEmbeddedIl = mod.DecodeIl(ResolverType, "ResolveFromEmbeddedResources");
            Check.True(
                "DependencyResolver loads embedded resources with Assembly.Load",
                HasCall(
                    resolverEmbeddedIl,
                    "System.Reflection.Assembly",
                    "GetManifestResourceStream"
                )
                    && HasCall(resolverEmbeddedIl, "System.Reflection.Assembly", "Load")
                    && resolverEmbeddedIl.Any(i =>
                        i.StringValue == "WeakEnemiesIgnoreYou.Dependencies."
                    )
            );
            var resolverResolveIl = mod.DecodeIl(ResolverType, "ResolveFromPluginDirectory");
            Check.True(
                "DependencyResolver keeps a folder fallback for matching DLLs",
                HasCall(resolverResolveIl, "System.IO.File", "Exists")
                    && HasCall(resolverResolveIl, "System.Reflection.Assembly", "LoadFrom")
            );
        }
        Check.Equal<int?>("Enabled default is true", 1, GetConfigDefault(awakeIl, "Enabled"));
        Check.Equal<int?>(
            "ExcludeBosses default is true",
            1,
            GetConfigDefault(awakeIl, "ExcludeBosses")
        );
        Check.Equal<int?>(
            "ExcludeDungeons default is true",
            1,
            GetConfigDefault(awakeIl, "ExcludeDungeons")
        );
        string excludeDungeonsDescription =
            awakeIl
                .Select(i => i.StringValue)
                .FirstOrDefault(value =>
                    value != null
                    && value.Contains("Location.m_hasInterior", StringComparison.Ordinal)
                ) ?? "";
        Check.True(
            "ExcludeDungeons description documents the criterion, non-exclusions and both score methods",
            excludeDungeonsDescription.Contains("Character.InInterior()", StringComparison.Ordinal)
                && excludeDungeonsDescription.Contains(
                    "Location.GetLocation(position)",
                    StringComparison.Ordinal
                )
                && excludeDungeonsDescription.Contains(
                    "Player-built buildings",
                    StringComparison.Ordinal
                )
                && excludeDungeonsDescription.Contains(
                    "modded interiors without Location.m_hasInterior",
                    StringComparison.Ordinal
                )
                && excludeDungeonsDescription.Contains("ScoreFormula", StringComparison.Ordinal)
                && excludeDungeonsDescription.Contains("ArmorBiome", StringComparison.Ordinal)
        );

        MethodData update = type.Methods.FirstOrDefault(m =>
            m.Name == "Update" && m.Parameters.Count == 0
        );
        Check.True("plugin has Update()", update != null);
        if (update != null)
        {
            Check.True(
                "Update is an instance void method",
                update.ReturnType == "void" && (update.Attributes & MethodAttributes.Static) == 0
            );
            var updateIl = mod.DecodeIl(plugin.TypeName, "Update");
            Check.True(
                "Update watches the config file and reloads it when it changes",
                HasCall(updateIl, plugin.TypeName, "ReadConfigWriteTimeUtc")
                    && HasCall(updateIl, "BepInEx.Configuration.ConfigFile", "Reload")
                    && HasCall(updateIl, "WeakEnemiesIgnoreYou.GearScore", "ReloadFormula")
                    && HasCall(updateIl, ArmorBiomeConfigType, "ReloadBiomeOrder")
            );
            Check.True(
                "Update consumes config file watcher events instead of polling the file every second",
                HasCall(updateIl, plugin.TypeName, "ConsumeConfigFileChange")
            );
            Check.True(
                "Update refreshes BiomeOrder when modded biome names become available",
                HasCall(updateIl, ArmorBiomeConfigType, "RefreshBiomeOrderIfCatalogChanged")
                    && HasCall(updateIl, "UnityEngine.Time", "get_unscaledTime")
            );
            var refreshBiomeOrderIl = mod.DecodeIl(
                ArmorBiomeConfigType,
                "RefreshBiomeOrderIfCatalogChanged"
            );
            Check.True(
                "RefreshBiomeOrderIfCatalogChanged re-applies the order on catalog changes",
                HasCall(updateIl, "WeakEnemiesIgnoreYou.BiomeCatalog", "GetKnownBiomeNames")
                    && HasCall(refreshBiomeOrderIl, ArmorBiomeConfigType, "ApplyBiomeOrder")
            );
            Check.True(
                "Update refreshes console commands when the configuration is reloaded",
                HasCall(updateIl, "WeakEnemiesIgnoreYou.ConsoleCommands", "Refresh")
            );
            Check.True(
                "Update logs the reloaded configuration value",
                HasCall(updateIl, "BepInEx.Logging.ManualLogSource", "LogInfo")
            );
            Check.True(
                "Update requests an armor refresh after a config reload and when the biome order changes, and an index rebuild after a config reload or catalog change",
                HasCall(
                    updateIl,
                    "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                    "RequestLocalArmorRefresh"
                )
                    && HasCall(
                        updateIl,
                        "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                        "RequestIndexRebuild"
                    )
                    && HasCall(updateIl, ArmorBiomeConfigType, "get_ActiveOrder")
            );
            Check.True(
                "Update consumes the pending armor refresh instead of polling the message every frame",
                HasCall(
                    updateIl,
                    "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                    "ConsumeLocalArmorRefresh"
                )
                    && !HasCall(
                        updateIl,
                        "WeakEnemiesIgnoreYou.ArmorBiomeScore",
                        "GetPlayerArmorResult"
                    )
            );
        }
        var readConfigTimeIl = mod.DecodeIl(plugin.TypeName, "ReadConfigWriteTimeUtc");
        Check.True(
            "ReadConfigWriteTimeUtc reads the config file timestamp",
            HasCall(readConfigTimeIl, "System.IO.File", "Exists")
                && HasCall(readConfigTimeIl, "System.IO.File", "GetLastWriteTimeUtc")
        );
        Check.True(
            "Awake starts the config file watcher",
            HasCall(awakeIl, plugin.TypeName, "StartConfigWatcher")
        );
        var startWatcherIl = mod.DecodeIl(plugin.TypeName, "StartConfigWatcher");
        Check.True(
            "StartConfigWatcher watches the config directory with a FileSystemWatcher and handles file events, renames and errors",
            startWatcherIl.Any(i =>
                i.OpCode == "newobj" && i.TargetType == "System.IO.FileSystemWatcher"
            )
                && HasCall(startWatcherIl, "BepInEx.Configuration.ConfigFile", "get_ConfigFilePath")
                && HasCall(startWatcherIl, "System.IO.FileSystemWatcher", "set_Path")
                && HasCall(
                    startWatcherIl,
                    "System.IO.FileSystemWatcher",
                    "set_IncludeSubdirectories"
                )
                && HasCall(startWatcherIl, "System.IO.FileSystemWatcher", "set_EnableRaisingEvents")
                && HasCall(startWatcherIl, "System.IO.FileSystemWatcher", "add_Changed")
                && HasCall(startWatcherIl, "System.IO.FileSystemWatcher", "add_Created")
                && HasCall(startWatcherIl, "System.IO.FileSystemWatcher", "add_Deleted")
                && HasCall(startWatcherIl, "System.IO.FileSystemWatcher", "add_Renamed")
                && HasCall(startWatcherIl, "System.IO.FileSystemWatcher", "add_Error")
                && HasCall(startWatcherIl, "System.Threading.Interlocked", "Exchange")
                && HasCall(startWatcherIl, "BepInEx.Logging.ManualLogSource", "LogWarning")
        );
        var configEventIl = mod.DecodeIl(plugin.TypeName, "OnConfigFileEvent");
        var configRenamedIl = mod.DecodeIl(plugin.TypeName, "OnConfigFileRenamed");
        var watcherErrorIl = mod.DecodeIl(plugin.TypeName, "OnConfigWatcherError");
        Check.True(
            "Config file watcher handlers filter the file name and set the pending flag through Interlocked.Exchange",
            HasCall(configEventIl, plugin.TypeName, "IsConfigFileName")
                && HasCall(configEventIl, "System.Threading.Interlocked", "Exchange")
                && HasCall(configRenamedIl, plugin.TypeName, "IsConfigFileName")
                && HasCall(configRenamedIl, "System.Threading.Interlocked", "Exchange")
                && HasCall(watcherErrorIl, "System.Threading.Interlocked", "Exchange")
        );
        Check.True(
            "OnConfigWatcherError treats buffer overflow as non-fatal and marks any other error as a watcher failure",
            watcherErrorIl.Any(i =>
                i.OpCode == "isinst" && i.TargetType == "System.IO.InternalBufferOverflowException"
            )
                && watcherErrorIl.Any(i =>
                    i.TargetType == plugin.TypeName && i.TargetMember == "_configWatcherFailed"
                )
        );
        var consumeConfigChangeIl = mod.DecodeIl(plugin.TypeName, "ConsumeConfigFileChange");
        Check.True(
            "ConsumeConfigFileChange reads the watcher flag without disk access and keeps the polling fallback",
            HasCall(consumeConfigChangeIl, "System.Threading.Interlocked", "Exchange")
                && consumeConfigChangeIl.Any(i =>
                    i.OpCode == "ldfld"
                    && i.TargetType == plugin.TypeName
                    && i.TargetMember == "_configWatcher"
                )
                && consumeConfigChangeIl.Any(i =>
                    i.TargetType == plugin.TypeName && i.TargetMember == "_nextConfigCheckTime"
                )
                && !HasCall(consumeConfigChangeIl, "System.IO.File", "GetLastWriteTimeUtc")
                && !HasCall(consumeConfigChangeIl, "System.IO.File", "Exists")
        );
        Check.True(
            "ConsumeConfigFileChange disposes a failed watcher and logs the switch to the periodic poll",
            HasCall(consumeConfigChangeIl, plugin.TypeName, "DisposeConfigWatcher")
                && HasCall(consumeConfigChangeIl, "BepInEx.Logging.ManualLogSource", "LogWarning")
                && consumeConfigChangeIl.Any(i =>
                    i.TargetType == plugin.TypeName && i.TargetMember == "_configWatcherFailed"
                )
        );
        var disposeWatcherIl = mod.DecodeIl(plugin.TypeName, "DisposeConfigWatcher");
        Check.True(
            "DisposeConfigWatcher stops events, removes the handlers and disposes the watcher",
            HasCall(disposeWatcherIl, "System.IO.FileSystemWatcher", "set_EnableRaisingEvents")
                && HasCall(disposeWatcherIl, "System.IO.FileSystemWatcher", "remove_Changed")
                && HasCall(disposeWatcherIl, "System.IO.FileSystemWatcher", "remove_Created")
                && HasCall(disposeWatcherIl, "System.IO.FileSystemWatcher", "remove_Deleted")
                && HasCall(disposeWatcherIl, "System.IO.FileSystemWatcher", "remove_Renamed")
                && HasCall(disposeWatcherIl, "System.IO.FileSystemWatcher", "remove_Error")
                && disposeWatcherIl.Any(i =>
                    (i.OpCode == "call" || i.OpCode == "callvirt") && i.TargetMember == "Dispose"
                )
        );

        MethodData onDestroy = type.Methods.FirstOrDefault(m =>
            m.Name == "OnDestroy" && m.Parameters.Count == 0
        );
        Check.True("plugin has OnDestroy()", onDestroy != null);
        if (onDestroy != null)
        {
            var destroyIl = mod.DecodeIl(plugin.TypeName, "OnDestroy");
            Check.True(
                "OnDestroy unsubscribes the config events and calls Harmony.UnpatchSelf",
                HasCall(destroyIl, "BepInEx.Configuration.ConfigFile", "remove_SettingChanged")
                    && HasCall(
                        destroyIl,
                        "BepInEx.Configuration.ConfigFile",
                        "remove_ConfigReloaded"
                    )
                    && HasCall(destroyIl, "HarmonyLib.Harmony", "UnpatchSelf")
            );
            Check.True(
                "OnDestroy disposes the config file watcher",
                HasCall(destroyIl, plugin.TypeName, "DisposeConfigWatcher")
            );
        }

        string bepInExDll = Path.Combine(core, "BepInEx.dll");
        string harmonyDll = Path.Combine(core, "0Harmony.dll");
        Check.True("BepInEx core DLL exists", File.Exists(bepInExDll), bepInExDll);
        Check.True("0Harmony core DLL exists", File.Exists(harmonyDll), harmonyDll);
        if (File.Exists(bepInExDll))
        {
            using AssemblyMetadata bep = new AssemblyMetadata(bepInExDll);
            Check.True("BepInEx.BaseUnityPlugin exists", bep.HasType("BepInEx.BaseUnityPlugin"));
            Check.Equal(
                "BaseUnityPlugin derives from MonoBehaviour",
                "UnityEngine.MonoBehaviour",
                bep.GetType("BepInEx.BaseUnityPlugin").BaseType
            );
            Check.True("BepInEx.BepInPlugin attribute exists", bep.HasType("BepInEx.BepInPlugin"));
            Check.True(
                "BaseUnityPlugin exposes Config and Logger",
                bep.GetType("BepInEx.BaseUnityPlugin")
                    .Methods.Any(m => m.Name == "get_Config" && m.Parameters.Count == 0)
                    && bep.GetType("BepInEx.BaseUnityPlugin")
                        .Methods.Any(m => m.Name == "get_Logger" && m.Parameters.Count == 0)
            );
            Check.True(
                "MetadataHelper.GetMetadata(Type) exists",
                bep.GetType("BepInEx.MetadataHelper")
                    .Methods.Any(m =>
                        m.Name == "GetMetadata"
                        && m.Parameters.Count == 1
                        && m.Parameters[0].Type == "System.Type"
                    )
            );
            TypeData chainloader = bep.GetType("BepInEx.Bootstrap.Chainloader");
            Check.True(
                "Chainloader.ToPluginInfo(TypeDefinition) exists",
                chainloader.Methods.Any(m => m.Name == "ToPluginInfo" && m.Parameters.Count == 1)
            );
            Check.True(
                "Chainloader.PluginInfos exists",
                chainloader.Methods.Any(m => m.Name == "get_PluginInfos")
            );
        }
        if (File.Exists(harmonyDll))
        {
            using AssemblyMetadata harmony = new AssemblyMetadata(harmonyDll);
            Check.True("HarmonyLib.Harmony exists", harmony.HasType("HarmonyLib.Harmony"));
            TypeData harmonyType = harmony.GetType("HarmonyLib.Harmony");
            Check.True(
                "Harmony(string) constructor exists",
                harmonyType.Methods.Any(m =>
                    m.Name == ".ctor" && m.Parameters.Count == 1 && m.Parameters[0].Type == "string"
                )
            );
            Check.True(
                "Harmony.PatchAll() exists",
                harmonyType.Methods.Any(m => m.Name == "PatchAll" && m.Parameters.Count == 0)
            );
            Check.True(
                "Harmony.UnpatchSelf() exists",
                harmonyType.Methods.Any(m => m.Name == "UnpatchSelf" && m.Parameters.Count == 0)
            );
            TypeData accessTools = harmony.GetType("HarmonyLib.AccessTools");
            Check.True(
                "AccessTools.Method exists",
                accessTools.Methods.Any(m => m.Name == "Method")
            );
            Check.True(
                "AccessTools.FieldRefAccess exists",
                accessTools.Methods.Any(m => m.Name == "FieldRefAccess")
            );
        }
    }

    private static void VerifyDependencies(
        string modDllPath,
        string deployedDll,
        string core,
        string plugins,
        string scripts,
        string managed
    )
    {
        using AssemblyMetadata mod = new AssemblyMetadata(modDllPath);
        IReadOnlyList<string> resourceNames = mod.GetManifestResourceNames();
        string deployedDirectory = Path.GetDirectoryName(Path.GetFullPath(deployedDll));
        foreach (string dependency in RuntimeDependencies)
        {
            string resourceName = "WeakEnemiesIgnoreYou.Dependencies." + dependency;
            Check.True(
                $"runtime dependency {dependency} is embedded in the mod DLL",
                resourceNames.Contains(resourceName),
                resourceName
            );
            Check.True(
                $"runtime dependency {dependency} is not deployed in the scripts folder",
                !File.Exists(Path.Combine(deployedDirectory, dependency)),
                Path.Combine(deployedDirectory, dependency)
            );
        }
        Check.True(
            "obsolete manual install dependency folder is removed",
            !Directory.Exists(Path.Combine(plugins, "_manual_install", ExpectedName)),
            Path.Combine(plugins, "_manual_install", ExpectedName)
        );

        IReadOnlyList<AssemblyReferenceData> references = mod.GetAssemblyReferences();
        Check.True("mod DLL declares assembly references", references.Count > 0);
        string[] searchDirectories = { core, plugins, scripts, managed };
        foreach (AssemblyReferenceData reference in references)
        {
            string embeddedResourceName =
                "WeakEnemiesIgnoreYou.Dependencies." + reference.Name + ".dll";
            if (resourceNames.Contains(embeddedResourceName))
            {
                Check.Info(
                    $"{reference.Name} {reference.Version} -> embedded resource {embeddedResourceName}"
                );
                continue;
            }
            string resolved = FindAssemblyFile(reference.Name, searchDirectories);
            Check.True(
                $"reference {reference.Name} resolves in profile/game folders",
                resolved != null,
                $"searched {string.Join("; ", searchDirectories)}"
            );
            if (resolved == null)
                continue;
            using AssemblyMetadata resolvedMetadata = new AssemblyMetadata(resolved);
            AssemblyIdentityData identity = resolvedMetadata.GetAssemblyIdentity();
            Check.Equal(
                $"reference {reference.Name} simple name matches resolved assembly",
                reference.Name,
                identity.Name
            );
            Check.Equal(
                $"reference {reference.Name} version {reference.Version} matches resolved {identity.Version}",
                reference.Version,
                identity.Version
            );
            Check.Info($"{reference.Name} {reference.Version} -> {resolved}");
        }
    }

    private static void VerifyUniqueGuid(string plugins, string scripts, string deployedDll)
    {
        List<(string Path, PluginAttributeData Plugin)> found =
            new List<(string, PluginAttributeData)>();
        int scanned = 0;
        foreach (string directory in new[] { plugins, scripts })
        {
            if (!Directory.Exists(directory))
                continue;
            foreach (
                string file in Directory.EnumerateFiles(
                    directory,
                    "*.dll",
                    SearchOption.AllDirectories
                )
            )
            {
                scanned++;
                try
                {
                    using AssemblyMetadata assembly = new AssemblyMetadata(file);
                    foreach (PluginAttributeData plugin in assembly.GetAllBepInPluginAttributes())
                        found.Add((Path.GetFullPath(file), plugin));
                }
                catch (BadImageFormatException) { }
                catch (IOException) { }
            }
        }
        Check.Info(
            $"scanned {scanned} DLL(s) in profile plugins/scripts, found {found.Count} BepInPlugin declaration(s)"
        );

        List<(string Path, PluginAttributeData Plugin)> ours = found
            .Where(item =>
                string.Equals(item.Plugin.Guid, ExpectedGuid, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        Check.Equal($"GUID {ExpectedGuid} is declared exactly once in the profile", 1, ours.Count);
        Check.True(
            "the GUID declaration is the deployed script DLL",
            ours.Count == 1
                && string.Equals(
                    ours[0].Path,
                    Path.GetFullPath(deployedDll),
                    StringComparison.OrdinalIgnoreCase
                )
        );
        List<(string Path, PluginAttributeData Plugin)> sameName = found
            .Where(item =>
                string.Equals(item.Plugin.Name, ExpectedName, StringComparison.OrdinalIgnoreCase)
            )
            .ToList();
        Check.Equal(
            $"plugin name {ExpectedName} is declared exactly once in the profile",
            1,
            sameName.Count
        );
        Check.True(
            "the name declaration is the deployed script DLL",
            sameName.Count == 1
                && string.Equals(
                    sameName[0].Path,
                    Path.GetFullPath(deployedDll),
                    StringComparison.OrdinalIgnoreCase
                )
        );
        List<(string Path, PluginAttributeData Plugin)> scriptEngine = found
            .Where(item =>
                string.Equals(
                    item.Plugin.Guid,
                    ScriptEngineGuid,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            .ToList();
        Check.Equal("Script Engine plugin is present once in the profile", 1, scriptEngine.Count);
    }

    private static void VerifyScriptEngine(
        string bepInEx,
        string plugins,
        string scripts,
        string config,
        string deployedDll
    )
    {
        string scriptEngineDll = null;
        foreach (
            string file in Directory.EnumerateFiles(plugins, "*.dll", SearchOption.AllDirectories)
        )
        {
            try
            {
                using AssemblyMetadata assembly = new AssemblyMetadata(file);
                if (
                    assembly
                        .GetAllBepInPluginAttributes()
                        .Any(plugin =>
                            string.Equals(
                                plugin.Guid,
                                ScriptEngineGuid,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                )
                {
                    scriptEngineDll = Path.GetFullPath(file);
                    break;
                }
            }
            catch (BadImageFormatException) { }
            catch (IOException) { }
        }
        Check.True("Script Engine DLL found in profile plugins", scriptEngineDll != null);
        if (scriptEngineDll == null)
            return;

        using AssemblyMetadata scriptEngine = new AssemblyMetadata(scriptEngineDll);
        PluginAttributeData plugin = scriptEngine
            .GetAllBepInPluginAttributes()
            .First(p =>
                string.Equals(p.Guid, ScriptEngineGuid, StringComparison.OrdinalIgnoreCase)
            );
        Check.Equal("Script Engine base type", "BepInEx.BaseUnityPlugin", plugin.BaseType);
        Check.Equal("Script Engine name", "Script Engine", plugin.Name);
        Check.Equal("Script Engine version", "11.1", plugin.Version);
        Check.Info($"Script Engine DLL: {scriptEngineDll}");

        string configPath = Path.Combine(config, ScriptEngineGuid + ".cfg");
        Check.True("Script Engine config exists", File.Exists(configPath), configPath);
        if (File.Exists(configPath))
        {
            Dictionary<string, string> values = ReadConfig(configPath);
            Check.Equal(
                "Script Engine LoadOnStart is true",
                "true",
                GetConfigValue(values, "LoadOnStart")
            );
            Check.Equal(
                "Script Engine IncludeSubdirectories is true",
                "true",
                GetConfigValue(values, "IncludeSubdirectories")
            );
            Check.Info(
                $"Script Engine EnableFileSystemWatcher = {GetConfigValue(values, "EnableFileSystemWatcher")}"
            );
        }

        var scriptDirectoryIl = scriptEngine.DecodeIl(
            "ScriptEngine.ScriptEngine",
            "get_ScriptDirectory"
        );
        Check.True(
            "Script Engine script directory is BepInExRootPath/scripts",
            HasCall(scriptDirectoryIl, "BepInEx.Paths", "get_BepInExRootPath")
                && HasCall(scriptDirectoryIl, "System.IO.Path", "Combine")
                && scriptDirectoryIl.Any(i => i.StringValue == "scripts")
        );
        var awakeIl = scriptEngine.DecodeIl("ScriptEngine.ScriptEngine", "Awake");
        Check.True(
            "Script Engine Awake calls ReloadPlugins when LoadOnStart is true",
            HasCall(awakeIl, "ScriptEngine.ScriptEngine", "get_LoadOnStart")
                && HasCall(awakeIl, "ScriptEngine.ScriptEngine", "ReloadPlugins")
        );
        var reloadIl = scriptEngine.DecodeIl("ScriptEngine.ScriptEngine", "ReloadPlugins");
        Check.True(
            "Script Engine ReloadPlugins enumerates *.dll with IncludeSubdirectories",
            HasCall(reloadIl, "System.IO.Directory", "GetFiles")
                && reloadIl.Any(i => i.StringValue == "*.dll")
                && HasCall(reloadIl, "ScriptEngine.ScriptEngine", "get_IncludeSubdirectories")
                && HasCall(reloadIl, "ScriptEngine.ScriptEngine", "LoadDLL")
        );
        var loadIl = scriptEngine.DecodeIl("ScriptEngine.ScriptEngine", "LoadDLL");
        Check.True(
            "Script Engine LoadDLL checks BaseUnityPlugin assignability",
            loadIl.Any(i => i.OpCode == "ldtoken" && i.TargetType == "BepInEx.BaseUnityPlugin")
                && HasCall(loadIl, "System.Type", "IsAssignableFrom")
        );
        Check.True(
            "Script Engine LoadDLL reads BepInPlugin metadata",
            HasCall(loadIl, "BepInEx.MetadataHelper", "GetMetadata")
        );
        Check.True(
            "Script Engine LoadDLL checks duplicate GUID against Chainloader.PluginInfos",
            HasCall(loadIl, "BepInEx.Bootstrap.Chainloader", "get_PluginInfos")
        );
        Check.True(
            "Script Engine LoadDLL builds PluginInfo via Chainloader.ToPluginInfo",
            HasCall(loadIl, "BepInEx.Bootstrap.Chainloader", "ToPluginInfo")
        );
        Check.True(
            "Script Engine LoadDLL resolves dependencies from scripts, Managed and BepInEx folders",
            HasCall(loadIl, "Mono.Cecil.BaseAssemblyResolver", "AddSearchDirectory")
                && HasCall(loadIl, "ScriptEngine.ScriptEngine", "get_ScriptDirectory")
                && HasCall(loadIl, "BepInEx.Paths", "get_ManagedPath")
                && HasCall(loadIl, "BepInEx.Paths", "get_BepInExAssemblyDirectory")
        );
        var addComponentIl = scriptEngine.DecodeIl(
            "ScriptEngine.ScriptEngine/<>c__DisplayClass40_2",
            "<LoadDLL>b__1"
        );
        Check.True(
            "Script Engine instantiates the plugin with GameObject.AddComponent",
            HasCall(addComponentIl, "UnityEngine.GameObject", "AddComponent")
        );

        string logPath = Path.Combine(bepInEx, "LogOutput.log");
        Check.True("BepInEx log exists", File.Exists(logPath), logPath);
        if (!File.Exists(logPath))
            return;
        string log;
        using (
            FileStream stream = new FileStream(
                logPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            )
        )
        using (StreamReader reader = new StreamReader(stream))
        {
            log = reader.ReadToEnd();
        }
        Check.True("log shows BepInEx 5.4.23.6", log.Contains("BepInEx 5.4.23.6"));
        Check.True(
            "log shows Script Engine 11.1 loaded by BepInEx",
            log.Contains("Loading [Script Engine 11.1] (com.bepis.bepinex.scriptengine)")
        );
        List<string> loadedPaths = Regex
            .Matches(log, @"Loading plugins from (.+?\.dll)")
            .Cast<Match>()
            .Select(match => match.Groups[1].Value.Trim())
            .ToList();
        Check.True("log lists script DLLs loaded from the scripts folder", loadedPaths.Count > 0);
        string scriptsPrefix =
            Path.GetFullPath(scripts).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        Check.True(
            "every script DLL path in the log is under BepInEx/scripts",
            loadedPaths.Count > 0
                && loadedPaths.All(path =>
                    Path.GetFullPath(path)
                        .StartsWith(scriptsPrefix, StringComparison.OrdinalIgnoreCase)
                )
        );
        Check.True(
            "log shows scripts loaded from scripts/<name>/<name>.dll",
            loadedPaths.Any(path =>
                string.Equals(
                    Path.GetFileNameWithoutExtension(path),
                    Path.GetFileName(Path.GetDirectoryName(path)),
                    StringComparison.OrdinalIgnoreCase
                )
            )
        );
        Check.True(
            "log shows a script plugin GUID loaded from scripts (orax.AreaHarvest)",
            log.Contains("Loading orax.AreaHarvest")
        );
        string latestLoadLog = log;
        int reloadIndex = log.LastIndexOf(
            "File WeakEnemiesIgnoreYou.dll changed.",
            StringComparison.Ordinal
        );
        if (reloadIndex >= 0)
            latestLoadLog = log.Substring(reloadIndex);
        Check.True(
            "log has no script plugin load failure",
            !latestLoadLog.Contains("Failed to load plugin")
                && !latestLoadLog.Contains("is already loaded!")
        );
        Check.True(
            "deployed DLL follows the same scripts/<name>/<name>.dll layout",
            string.Equals(
                Path.GetFileNameWithoutExtension(deployedDll),
                Path.GetFileName(Path.GetDirectoryName(deployedDll)),
                StringComparison.OrdinalIgnoreCase
            )
        );
        bool logPredatesDeployment =
            !File.Exists(deployedDll)
            || File.GetLastWriteTimeUtc(logPath) < File.GetLastWriteTimeUtc(deployedDll);
        if (logPredatesDeployment)
        {
            Check.Info(
                "LogOutput.log predates the deployed plugin DLL; the Script Engine plugin load lines can only appear after the next game launch."
            );
        }
        else
        {
            Check.True(
                "log shows WeakEnemiesIgnoreYou loaded by Script Engine from the scripts folder",
                loadedPaths.Any(path =>
                    string.Equals(
                        Path.GetFullPath(path),
                        Path.GetFullPath(deployedDll),
                        StringComparison.OrdinalIgnoreCase
                    )
                ) && log.Contains($"Loading {ExpectedGuid}")
            );
            Check.True(
                "log shows WeakEnemiesIgnoreYou loaded with no patch exception",
                latestLoadLog.Contains($"{ExpectedName} {ExpectedVersion} loaded.")
            );
            Check.True(
                "log shows the loaded plugin read Enabled, ExcludeBosses, ExcludeDungeons, DetailedLogs, ScoreMethod, ScoringCacheDuration, ArmorIngredientLogs and CommandName",
                Regex.IsMatch(
                    latestLoadLog,
                    @"Enabled=(True|False), ExcludeBosses=(True|False), ExcludeDungeons=(True|False), DetailedLogs=(True|False), ScoreMethod=(ScoreFormula|ArmorBiome),"
                )
                    && Regex.IsMatch(
                        latestLoadLog,
                        @"ScoreMethod=(ScoreFormula|ArmorBiome), ScoringCacheDuration=[0-9]+(\.[0-9]+)?,"
                    )
                    && Regex.IsMatch(latestLoadLog, @", ArmorIngredientLogs=(True|False)")
                    && Regex.IsMatch(latestLoadLog, @", CommandName=[^\r\n]*")
            );
        }
    }

    private static void VerifyModConfig(string config)
    {
        string configPath = Path.Combine(config, ExpectedGuid + ".cfg");
        Check.True("mod config file exists in profile", File.Exists(configPath), configPath);
        if (!File.Exists(configPath))
            return;
        Dictionary<string, string> values = ReadConfig(configPath);
        Check.True(
            "profile Enabled is a boolean",
            Regex.IsMatch(GetConfigValue(values, "Enabled"), "^(true|false)$")
        );
        Check.Equal(
            "profile ExcludeBosses is true",
            "true",
            GetConfigValue(values, "ExcludeBosses")
        );
        Check.Equal(
            "profile ExcludeDungeons is true",
            "true",
            GetConfigValue(values, "ExcludeDungeons")
        );
        Check.True(
            "profile DetailedLogs is a boolean",
            Regex.IsMatch(GetConfigValue(values, "DetailedLogs"), "^(true|false)$")
        );
        Check.True(
            "profile ArmorIngredientLogs is a boolean",
            Regex.IsMatch(GetConfigValue(values, "ArmorIngredientLogs"), "^(true|false)$")
        );
        Check.Equal(
            "profile ScoreFormula is the default formula",
            FormulaRules.DefaultFormula,
            GetConfigValue(values, "ScoreFormula")
        );
        Check.Equal(
            "profile EnemyScoreFormula is the default enemy formula",
            FormulaRules.DefaultEnemyFormula,
            GetConfigValue(values, "EnemyScoreFormula")
        );
        string scoreMethod = GetConfigValue(values, "ScoreMethod");
        Check.True(
            "profile ScoreMethod is ScoreFormula or ArmorBiome",
            scoreMethod == ScoringMethodRules.ScoreFormulaMethod
                || scoreMethod == ScoringMethodRules.ArmorBiomeMethod
        );
        Check.True(
            "profile ArmorBiomeMargin is an integer from 0 to 10",
            int.TryParse(GetConfigValue(values, "ArmorBiomeMargin"), out int margin)
                && margin >= 0
                && margin <= 10
        );
        string[] lines = File.ReadAllLines(configPath);
        if (!IsConfigKeyInSection(lines, "Scoring", "ScoringCacheDuration"))
        {
            Check.Info(
                "Profile config predates ScoringCacheDuration; the next plugin load adds the default 1 second entry."
            );
        }
        else
        {
            Check.True(
                "profile ScoringCacheDuration is a number from 0.05 to 10 seconds",
                float.TryParse(
                    GetConfigValue(values, "ScoringCacheDuration"),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float cacheDuration
                )
                    && cacheDuration >= 0.05f
                    && cacheDuration <= 10f
            );
        }
        Check.True(
            "profile puts BiomeOrder and AcceptedBiomes in the Biomes section",
            IsConfigKeyInSection(lines, "Biomes", "BiomeOrder")
                && IsConfigKeyInSection(lines, "Biomes", "AcceptedBiomes")
        );
        Check.True(
            "profile puts DetailedLogs and ArmorIngredientLogs in the Diagnostics section",
            IsConfigKeyInSection(lines, "Diagnostics", "DetailedLogs")
                && IsConfigKeyInSection(lines, "Diagnostics", "ArmorIngredientLogs")
        );
        bool hasCommandName = IsConfigKeyInSection(lines, "Commands", "CommandName");
        bool hasLegacyArmorInfo = IsConfigKeyInSection(lines, "Commands", "ArmorInfoCommand");
        bool hasLegacyArmorIngredients = IsConfigKeyInSection(
            lines,
            "Commands",
            "ArmorIngredientsCommand"
        );
        if (!hasCommandName && (hasLegacyArmorInfo || hasLegacyArmorIngredients))
        {
            Check.Info(
                "Profile config Commands section predates CommandName; the next plugin load removes the old command entries and adds CommandName."
            );
        }
        Check.True(
            "profile Commands section has CommandName or legacy command entries pending migration",
            hasCommandName
                ? !hasLegacyArmorInfo && !hasLegacyArmorIngredients
                : hasLegacyArmorInfo && hasLegacyArmorIngredients
        );
        VerifyProfileConfigMigration(
            configPath,
            hasCommandName ? GetConfigValue(values, "CommandName") : CommandRules.DefaultCommandName
        );
        Check.True(
            "profile puts ScoreFormula, EnemyScoreFormula, ScoreMethod and ArmorBiomeMargin in the Scoring section",
            IsConfigKeyInSection(lines, "Scoring", "ScoreFormula")
                && IsConfigKeyInSection(lines, "Scoring", "EnemyScoreFormula")
                && IsConfigKeyInSection(lines, "Scoring", "ScoreMethod")
                && IsConfigKeyInSection(lines, "Scoring", "ArmorBiomeMargin")
        );
        Check.True(
            "profile has no legacy entries in the General section",
            !IsConfigKeyInSection(lines, "General", "BiomeOrder")
                && !IsConfigKeyInSection(lines, "General", "AcceptedBiomes")
                && !IsConfigKeyInSection(lines, "General", "ScoreFormula")
        );
        string acceptedBiomes = GetConfigValue(values, "AcceptedBiomes");
        string[] acceptedBiomeNames = acceptedBiomes
            .Split(',')
            .Select(part => part.Trim())
            .Where(part => part.Length > 0)
            .ToArray();
        Check.True(
            "profile BiomeOrder is a valid order against AcceptedBiomes",
            BiomeRules.TryParseOrder(
                GetConfigValue(values, "BiomeOrder"),
                acceptedBiomeNames,
                out string[] profileOrder,
                out string profileOrderError
            )
                && profileOrder.Length > 0,
            profileOrderError
        );
        string[] vanillaBiomes =
        {
            "AshLands",
            "BlackForest",
            "DeepNorth",
            "Meadows",
            "Mistlands",
            "Mountain",
            "Ocean",
            "Plains",
            "Swamp",
        };
        foreach (string biome in vanillaBiomes)
        {
            Check.True(
                $"profile AcceptedBiomes contains {biome}",
                acceptedBiomes
                    .Split(',')
                    .Select(part => part.Trim())
                    .Any(part => string.Equals(part, biome, StringComparison.OrdinalIgnoreCase)),
                acceptedBiomes
            );
        }
        int biomeOrderLine = Array.FindIndex(
            lines,
            line => line.TrimStart().StartsWith("BiomeOrder =", StringComparison.Ordinal)
        );
        string biomeOrderDescription = "";
        for (int i = biomeOrderLine - 1; i >= 0; i--)
        {
            if (lines[i].StartsWith("## ", StringComparison.Ordinal))
            {
                biomeOrderDescription = lines[i];
                break;
            }
            if (lines[i].StartsWith("[", StringComparison.Ordinal))
                break;
        }
        Check.True(
            "profile BiomeOrder description lists accepted biomes",
            biomeOrderDescription.Contains("Accepted names: ", StringComparison.Ordinal)
        );
        foreach (string biome in vanillaBiomes)
        {
            Check.True(
                $"profile BiomeOrder description lists {biome}",
                biomeOrderDescription.Contains(biome, StringComparison.Ordinal)
            );
        }
    }

    private static string FindAssemblyFile(string simpleName, IEnumerable<string> directories)
    {
        string fileName = simpleName + ".dll";
        foreach (string directory in directories)
        {
            if (!Directory.Exists(directory))
                continue;
            string direct = Path.Combine(directory, fileName);
            if (File.Exists(direct))
                return Path.GetFullPath(direct);
            foreach (
                string file in Directory.EnumerateFiles(
                    directory,
                    fileName,
                    SearchOption.AllDirectories
                )
            )
                return Path.GetFullPath(file);
        }
        return null;
    }

    private static void VerifyProfileConfigMigration(string configPath, string expectedCommandName)
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            "WeakEnemiesIgnoreYou-profile-migration-" + Guid.NewGuid().ToString("N")
        );
        Directory.CreateDirectory(directory);
        string copyPath = Path.Combine(directory, "profile.cfg");
        try
        {
            File.Copy(configPath, copyPath);
            var config = new ConfigFile(copyPath, true);
            CommandConfig.RemoveLegacyEntries(config);
            ConfigEntry<string> commandName = CommandConfig.BindCommandName(config);
            string[] migratedLines = File.ReadAllLines(copyPath);
            Check.True(
                "profile config copy migration removes ArmorInfoCommand and ArmorIngredientsCommand",
                !IsConfigKeyInSection(migratedLines, "Commands", "ArmorInfoCommand")
                    && !IsConfigKeyInSection(migratedLines, "Commands", "ArmorIngredientsCommand")
            );
            Check.True(
                "profile config copy migration keeps CommandName or uses the default",
                IsConfigKeyInSection(migratedLines, "Commands", "CommandName")
                    && commandName.Value == expectedCommandName,
                $"expected <{expectedCommandName}>, got <{commandName.Value}>"
            );
            var reloaded = new ConfigFile(copyPath, false);
            ConfigEntry<string> reloadedName = reloaded.Bind(
                CommandConfig.Section,
                CommandConfig.CommandNameKey,
                "Fallback"
            );
            Check.Equal(
                "profile config copy migration persists CommandName on reload",
                expectedCommandName,
                reloadedName.Value
            );
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    private static Dictionary<string, string> ReadConfig(string path)
    {
        Dictionary<string, string> values = new Dictionary<string, string>(
            StringComparer.OrdinalIgnoreCase
        );
        foreach (string rawLine in File.ReadAllLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("["))
                continue;
            int equals = line.IndexOf('=');
            if (equals <= 0)
                continue;
            values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
        }
        return values;
    }

    private static string GetConfigValue(Dictionary<string, string> values, string key)
    {
        return values.TryGetValue(key, out string value) ? value : "<missing>";
    }

    private static bool IsConfigKeyInSection(string[] lines, string section, string key)
    {
        string currentSection = "";
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.StartsWith("[") && line.EndsWith("]"))
            {
                currentSection = line.Substring(1, line.Length - 2);
                continue;
            }
            if (!string.Equals(currentSection, section, StringComparison.OrdinalIgnoreCase))
                continue;
            if (
                !line.StartsWith("#", StringComparison.Ordinal)
                && line.StartsWith(key + " =", StringComparison.Ordinal)
            )
                return true;
        }
        return false;
    }

    private static bool HasBindInSection(
        IReadOnlyList<IlInstruction> il,
        string key,
        string section
    )
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].StringValue != key)
                continue;
            for (int j = Math.Max(0, i - 3); j < i; j++)
            {
                if (il[j].StringValue == section)
                    return true;
            }
        }
        return false;
    }

    private static int? GetConfigDefault(IReadOnlyList<IlInstruction> il, string key)
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].StringValue != key)
                continue;
            for (int j = i + 1; j < Math.Min(il.Count, i + 5); j++)
            {
                if (il[j].IntValue.HasValue && il[j].OpCode.StartsWith("ldc.i4"))
                    return il[j].IntValue;
                if (il[j].OpCode == "call" || il[j].OpCode == "callvirt")
                    break;
            }
        }
        return null;
    }

    private static bool HasConfigIntRange(
        IReadOnlyList<IlInstruction> il,
        string key,
        int min,
        int max
    )
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].StringValue != key)
                continue;
            List<int> ints = new List<int>();
            for (int j = i + 1; j < Math.Min(il.Count, i + 12); j++)
            {
                if (il[j].OpCode == "call" || il[j].OpCode == "callvirt")
                    break;
                if (il[j].IntValue.HasValue)
                    ints.Add(il[j].IntValue.Value);
                if (
                    il[j].OpCode == "newobj"
                    && il[j].TargetType != null
                    && il[j]
                        .TargetType.StartsWith(
                            "BepInEx.Configuration.AcceptableValueRange",
                            StringComparison.Ordinal
                        )
                )
                    return ints.Contains(min) && ints.Contains(max);
            }
        }
        return false;
    }

    private static double? GetConfigFloatDefault(IReadOnlyList<IlInstruction> il, string key)
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].StringValue != key)
                continue;
            for (int j = i + 1; j < Math.Min(il.Count, i + 7); j++)
            {
                if (
                    il[j].FloatValue.HasValue
                    && (
                        il[j].OpCode.StartsWith("ldc.r4", StringComparison.Ordinal)
                        || il[j].OpCode.StartsWith("ldc.r8", StringComparison.Ordinal)
                    )
                )
                    return il[j].FloatValue;
                if (il[j].OpCode == "call" || il[j].OpCode == "callvirt")
                    break;
            }
        }
        return null;
    }

    private static bool HasConfigFloatRange(
        IReadOnlyList<IlInstruction> il,
        string key,
        double min,
        double max
    )
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].StringValue != key)
                continue;
            List<double> floats = new List<double>();
            for (int j = i + 1; j < Math.Min(il.Count, i + 16); j++)
            {
                if (il[j].OpCode == "call" || il[j].OpCode == "callvirt")
                    break;
                if (il[j].FloatValue.HasValue)
                    floats.Add(il[j].FloatValue.Value);
                if (
                    il[j].OpCode == "newobj"
                    && il[j].TargetType != null
                    && il[j]
                        .TargetType.StartsWith(
                            "BepInEx.Configuration.AcceptableValueRange",
                            StringComparison.Ordinal
                        )
                )
                    return floats.Any(value => Math.Abs(value - min) < 1e-6)
                        && floats.Any(value => Math.Abs(value - max) < 1e-6);
            }
        }
        return false;
    }

    private static bool HasStaticField(
        IReadOnlyList<IlInstruction> il,
        string declaringType,
        string member
    )
    {
        return il.Any(i =>
            (i.OpCode == "ldsfld" || i.OpCode == "stsfld")
            && i.TargetType == declaringType
            && i.TargetMember == member
        );
    }

    private static string GetConfigStringDefault(IReadOnlyList<IlInstruction> il, string key)
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].StringValue != key)
                continue;
            for (int j = i + 1; j < Math.Min(il.Count, i + 5); j++)
            {
                if (il[j].StringValue != null)
                    return il[j].StringValue;
                if (il[j].OpCode == "call" || il[j].OpCode == "callvirt")
                    break;
            }
        }
        return null;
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

    private static int IndexOfCall(
        IReadOnlyList<IlInstruction> il,
        string declaringType,
        string member
    )
    {
        for (int i = 0; i < il.Count; i++)
        {
            if (
                (il[i].OpCode == "call" || il[i].OpCode == "callvirt" || il[i].OpCode == "newobj")
                && il[i].TargetType == declaringType
                && il[i].TargetMember == member
            )
                return i;
        }
        return -1;
    }

    private static string Hash(string path)
    {
        using SHA256 sha = SHA256.Create();
        using FileStream stream = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    private static string HashIfExists(string path)
    {
        return File.Exists(path) ? Hash(path) : "<missing>";
    }
}
