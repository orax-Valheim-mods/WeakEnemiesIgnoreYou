using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace WeakEnemiesIgnoreYou;

/// <summary>
/// Valheim adapter for the ArmorBiome scoring method: collects the ingredient
/// prefab names of each equipped armor recipe, resolves each ingredient to the
/// lowest biome where it is obtained through the dynamic ingredient index,
/// and keeps the highest biome in the configured BiomeOrder. Only equipped
/// armor counts: the equipped items of the local player, and the replicated
/// helmet/chest/legs/shoulder item hashes of a remote player.
/// </summary>
internal static class ArmorBiomeScore
{
    private static readonly Dictionary<Character, CachedBiome> Cache =
        new Dictionary<Character, CachedBiome>();

    private static readonly ConditionalWeakTable<MonsterAI, EnemyBiomeCache> EnemyCache =
        new ConditionalWeakTable<MonsterAI, EnemyBiomeCache>();

    private static readonly ConditionalWeakTable<Player, ArmorLogState> ArmorLogStates =
        new ConditionalWeakTable<Player, ArmorLogState>();

    private static readonly ConditionalWeakTable<Player, ArmorMessageState> ArmorMessageStates =
        new ConditionalWeakTable<Player, ArmorMessageState>();

    private static IngredientBiomeIndex _index;
    private static ObjectDB _indexDatabase;
    private static ZNetScene _indexScene;
    private static ZoneSystem _indexZone;
    private static int _indexRecipeCount;
    private static int _indexPrefabCount;
    private static int _indexVegetationCount;
    private static ulong _indexSourceSignature;
    private static Smelter[] _indexSmelters = Array.Empty<Smelter>();
    private static Fermenter[] _indexFermenters = Array.Empty<Fermenter>();
    private static CookingStation[] _indexStations = Array.Empty<CookingStation>();
    private static SpawnSystemList[] _indexSpawnLists = Array.Empty<SpawnSystemList>();
    private static Plant[] _indexPlants = Array.Empty<Plant>();
    private static Beehive[] _indexBeehives = Array.Empty<Beehive>();
    private static bool _indexRebuildRequested;
    private static bool _armorLogsWereEnabled;
    private static int _armorLogsGeneration;
    private static bool _armorMessageWasActive;
    private static int _armorMessageGeneration;
    private static int _localArmorVersion;
    private static bool _localArmorRefreshPending;
    private static string _pauseBiomeMessage;

    private struct CachedBiome : CharacterCache.IEntry
    {
        public float Time;
        public string Biome;
        public PlayerArmorResult Result;
        public long EquipmentSignature;
        public string[] Order;
        public IngredientBiomeIndex Index;

        float CharacterCache.IEntry.Time
        {
            get => Time;
            set => Time = value;
        }
    }

    private sealed class EnemyBiomeCache
    {
        public string Biome;
        public string[] Order;
        public int Rank = -1;
    }

    internal sealed class PlayerArmorResult
    {
        public string Biome;
        public ArmorBiomeDiagnosticRules.ArmorPieceEntry[] Pieces;
        public int Rank = -1;
    }

    private sealed class ArmorLogState
    {
        public string Signature;
        public int Generation;
        public int ArmorVersion;
        public string[] Order;
    }

    private sealed class ArmorMessageState
    {
        public string Signature;
        public int Generation;
        public int ArmorVersion;
        public string SettingsSignature;
    }

    /// <summary>
    /// Returns the rank in ArmorBiomeConfig.ActiveOrder of the highest biome found in the
    /// equipped armor recipes of the character, or -1 when there is none.
    /// </summary>
    public static int GetPlayerRank(Character character)
    {
        if (character is not Player player)
            return -1;
        PlayerArmorResult result = GetLoggedPlayerArmorResult(player);
        return result != null ? result.Rank : -1;
    }

    /// <summary>
    /// Returns the rank in ArmorBiomeConfig.ActiveOrder of the origin biome of the enemy,
    /// or -1 when the origin biome is unknown or not part of the order. The rank is
    /// cached with the origin biome for fixed-spawn enemies and recomputed only
    /// when the biome order array changes.
    /// </summary>
    public static int GetEnemyRank(MonsterAI ai)
    {
        if (ai == null)
            return -1;
        string[] order = ArmorBiomeConfig.ActiveOrder;
        if (EnemyCache.TryGetValue(ai, out EnemyBiomeCache cached))
        {
            if (cached.Order != null && ReferenceEquals(cached.Order, order))
                return cached.Rank;
            cached.Order = order;
            cached.Rank = BiomeRules.GetRank(order, cached.Biome);
            return cached.Rank;
        }
        string biome = GetEnemyBiome(ai);
        int rank = BiomeRules.GetRank(order, biome);
        if (EnemyCache.TryGetValue(ai, out cached))
        {
            cached.Order = order;
            cached.Rank = rank;
        }
        return rank;
    }

    /// <summary>
    /// Returns the origin biome of the enemy, or null when no enemy is
    /// provided. The replicated spawn point is fixed for the enemy lifetime,
    /// so the resolved biome is cached once per enemy until the enemy object
    /// is collected. Unknown biomes and position-based fallbacks are not
    /// cached and are resolved again on a later call.
    /// </summary>
    public static string GetEnemyBiome(MonsterAI ai)
    {
        if (ai == null)
            return null;
        if (EnemyCache.TryGetValue(ai, out EnemyBiomeCache cached))
            return cached.Biome;
        string biome = EnemyFear.GetOriginBiome(ai);
        if (string.Equals(biome, EnemyFear.UnknownBiome, StringComparison.Ordinal))
            return biome;
        if (EnemyFear.HasFixedSpawnPoint(ai))
            EnemyCache.Add(ai, new EnemyBiomeCache { Biome = biome });
        return biome;
    }

    /// <summary>
    /// Returns the highest biome found in the equipped armor recipes of the
    /// character, or null when no armor biome is known. Used by the scoring
    /// and diagnostic paths.
    /// </summary>
    public static string GetPlayerBiome(Character character)
    {
        if (character is not Player player)
            return null;
        PlayerArmorResult result = GetLoggedPlayerArmorResult(player);
        return result != null ? result.Biome : null;
    }

    /// <summary>
    /// Returns the cached armor result of the player and triggers the
    /// optional armor detail log. Shared by the biome and rank getters so
    /// both read the result and the log state the same way.
    /// </summary>
    private static PlayerArmorResult GetLoggedPlayerArmorResult(Player player)
    {
        PlayerArmorResult result = GetPlayerArmorResult(player);
        LogArmorDetailsIfEnabled(player, result);
        return result;
    }

    /// <summary>
    /// Logs the equipped armor ingredients and their retained biomes when the
    /// ArmorIngredientLogs option is enabled. The method is called by the
    /// pending refresh in Update after an armor change, a config reload or
    /// setting change, a local player spawn, a biome order change or plugin
    /// startup, and by GetPlayerBiome for calculated players. The armor
    /// result is read only after the armor changed, the option was enabled
    /// again or the biome order changed.
    /// </summary>
    public static void LogArmorDetailsIfEnabled(Character character)
    {
        if (character is not Player player)
            return;
        if (!ArmorBiomeConfig.IsArmorLogsEnabled())
        {
            _armorLogsWereEnabled = false;
            return;
        }
        if (!_armorLogsWereEnabled)
        {
            _armorLogsWereEnabled = true;
            _armorLogsGeneration++;
        }
        ArmorLogState state = ArmorLogStates.GetOrCreateValue(player);
        if (
            state.Generation == _armorLogsGeneration
            && state.ArmorVersion == _localArmorVersion
            && ReferenceEquals(state.Order, ArmorBiomeConfig.ActiveOrder)
        )
            return;
        LogArmorDetailsIfEnabled(player, GetPlayerArmorResult(player));
        state.ArmorVersion = _localArmorVersion;
        state.Order = ArmorBiomeConfig.ActiveOrder;
    }

    /// <summary>
    /// Shows the on-screen message with the biomes where enemies are not
    /// aggressive and the biomes where enemies are aggressive when
    /// ArmorBiomeChangeMessage is enabled, ScoreMethod is ArmorBiome, the mod
    /// is active for the local player and the equipped armor changes. Called
    /// by the pending refresh in Update on armor changes, config reloads and
    /// setting changes, local player spawns, biome order changes and plugin
    /// startup, so it is not checked every frame.
    /// </summary>
    public static void ShowArmorMessageIfEnabled(Character character)
    {
        if (character is not Player player || player != Player.m_localPlayer)
            return;
        if (!IsChangeMessageActive(player))
        {
            _armorMessageWasActive = false;
            return;
        }
        MessageHud hud = MessageHud.instance;
        if (hud == null)
        {
            RequestLocalArmorRefresh();
            return;
        }
        if (!_armorMessageWasActive)
        {
            _armorMessageWasActive = true;
            _armorMessageGeneration++;
        }
        ArmorMessageState state = ArmorMessageStates.GetOrCreateValue(player);
        string settingsSignature = ArmorBiomeConfig.GetChangeMessageSignature();
        if (
            state.Generation == _armorMessageGeneration
            && state.ArmorVersion == _localArmorVersion
            && ReferenceEquals(state.SettingsSignature, settingsSignature)
        )
            return;
        PlayerArmorResult result = GetPlayerArmorResult(player);
        string signature = GetArmorSignature(result);
        bool unchanged =
            state.Generation == _armorMessageGeneration
            && string.Equals(state.Signature, signature, StringComparison.Ordinal);
        state.Generation = _armorMessageGeneration;
        state.Signature = signature;
        state.SettingsSignature = settingsSignature;
        state.ArmorVersion = _localArmorVersion;
        if (unchanged)
            return;
        hud.ShowMessage(
            MessageHud.MessageType.TopLeft,
            FormatBiomeMessage(result),
            0,
            null,
            false,
            false
        );
    }

    /// <summary>
    /// Returns the on-screen ArmorBiome message for the local player when
    /// ArmorBiomePauseMessage is enabled, ScoreMethod is ArmorBiome, the mod is
    /// active for the player and the equipped armor is available; returns null
    /// otherwise. Called by RefreshPauseMessage on armor, config, mod-state,
    /// player-spawn and biome-order events so the pause overlay does not
    /// recompute the message on every OnGUI repaint.
    /// </summary>
    public static string GetActiveBiomeMessage(Character character)
    {
        if (character is not Player player || player != Player.m_localPlayer)
            return null;
        if (!IsPauseMessageActive(player))
            return null;
        return FormatBiomeMessage(GetPlayerArmorResult(player));
    }

    /// <summary>
    /// Recomputes and stores the pause-menu biome message for the local player.
    /// Called by the pending refresh in Update only after an event, so OnGUI
    /// draws the cached text without checking the pause activation or reading
    /// the armor result on each repaint.
    /// </summary>
    public static void RefreshPauseMessage(Character character)
    {
        _pauseBiomeMessage = GetActiveBiomeMessage(character);
    }

    /// <summary>
    /// Returns the pause-menu biome message computed by the last event-driven
    /// refresh for the local player, or null when there is none or the
    /// character is not the local player. OnGUI reads this cached string.
    /// </summary>
    public static string GetCachedBiomeMessage(Character character)
    {
        if (character is not Player player || player != Player.m_localPlayer)
            return null;
        return _pauseBiomeMessage;
    }

    /// <summary>
    /// Invalidates the cached gear score of the local player whenever any
    /// item is equipped or unequipped. For armor items it also invalidates
    /// the cached armor result and the cached crown state, and marks the
    /// armor message and the armor log for one refresh on the next Update.
    /// Called by the Humanoid equip and unequip patches. Never changes
    /// targeting. Only armor items advance `_localArmorVersion`, which the
    /// armor message and the armor log use to detect the change; the
    /// ingredient index does not depend on the equipped armor and is never
    /// scanned or rebuilt by an armor change.
    /// </summary>
    public static void NotifyLocalArmorChanged(Character character, ItemDrop.ItemData item)
    {
        if (character is not Player player || player != Player.m_localPlayer)
            return;
        GearScore.Invalidate(player);
        if (
            item == null
            || item.m_shared == null
            || ItemCategoryAdapter.GetCategory(item.m_shared.m_itemType)
                != GearRules.ItemCategory.Armor
        )
            return;
        _localArmorVersion++;
        Cache.Remove(player);
        CrownEquipment.Invalidate(player);
        RequestLocalArmorRefresh();
    }

    /// <summary>
    /// Marks the ingredient index for a full rebuild with a new source
    /// discovery on the next index calculation. Called by explicit events:
    /// the config reload handler and reload block, the biome catalog refresh
    /// and the console command report. Armor changes never call it. Cached
    /// armor results pick up the new index through their index reference.
    /// </summary>
    public static void RequestIndexRebuild()
    {
        _indexRebuildRequested = true;
    }

    /// <summary>
    /// Drops the cached armor result of the local player and marks the local
    /// armor message and the armor log for one refresh checked by the next
    /// Update. Called by the armor change and local player spawn hooks, the
    /// config reload and setting change events, the biome catalog refresh and
    /// plugin startup. Remote player entries stay in the cache and refresh
    /// through their normal delay. This is the only way the message is
    /// scheduled, so no activation or settings check runs every frame, and new
    /// settings or orders are read on the refresh instead of waiting for the
    /// scoring cache delay.
    /// </summary>
    public static void RequestLocalArmorRefresh()
    {
        Player local = Player.m_localPlayer;
        if (local != null)
            Cache.Remove(local);
        _localArmorRefreshPending = true;
    }

    /// <summary>
    /// Returns true once after RequestLocalArmorRefresh and clears the pending
    /// flag. Update then runs the armor message and the armor log check once
    /// for all events received since the previous frame.
    /// </summary>
    public static bool ConsumeLocalArmorRefresh()
    {
        if (!_localArmorRefreshPending)
            return false;
        _localArmorRefreshPending = false;
        return true;
    }

    private static bool IsChangeMessageActive(Player player)
    {
        if (!ArmorBiomeConfig.IsChangeMessageEnabled())
            return false;
        return IsArmorMethodActive(player);
    }

    private static bool IsPauseMessageActive(Player player)
    {
        if (!ArmorBiomeConfig.IsPauseMessageEnabled())
            return false;
        return IsArmorMethodActive(player);
    }

    private static bool IsArmorMethodActive(Player player)
    {
        string scoreMethod = ScoringConfig.Method != null ? ScoringConfig.Method.Value : null;
        return ScoringMethodRules.NameMatches(scoreMethod, ScoringMethodRules.ArmorBiomeMethod)
            && EnemyFear.IsActiveFor(player);
    }

    private static string FormatBiomeMessage(PlayerArmorResult result)
    {
        string[] order = ArmorBiomeConfig.ActiveOrder ?? Array.Empty<string>();
        string armorBiome = result != null ? result.Biome : null;
        int playerRank = BiomeRules.GetRank(order, armorBiome);
        Func<string, string> localizeBiome;
        switch (ArmorBiomeConfig.GetBiomeNamesMode())
        {
            case ArmorBiomeNameRules.EnglishMode:
                localizeBiome = BiomeCatalog.GetEnglishBiomeName;
                break;
            case ArmorBiomeNameRules.BiomeOrderMode:
                localizeBiome = null;
                break;
            default:
                localizeBiome = BiomeCatalog.GetLocalizedBiomeName;
                break;
        }
        return ArmorBiomeMessageRules.FormatBiomeMessage(
            playerRank,
            ArmorBiomeConfig.GetMargin(),
            order,
            localizeBiome,
            ArmorBiomeConfig.GetNonAggressiveMessage(),
            ArmorBiomeConfig.GetAggressiveMessage()
        );
    }

    private static string GetArmorSignature(PlayerArmorResult result)
    {
        return ArmorBiomeMessageRules.GetArmorMessageSignature(
            result != null ? result.Biome : null,
            result != null ? result.Pieces : null,
            ArmorBiomeConfig.GetChangeMessageSignature()
        );
    }

    private static PlayerArmorResult GetPlayerArmorResult(Player player)
    {
        float now = Time.time;
        if (Cache.TryGetValue(player, out CachedBiome cached))
        {
            if (now - cached.Time < ScoringConfig.GetCacheDuration())
                return cached.Result;
            if (player == Player.m_localPlayer && CanReuseLocalResult(player, cached))
            {
                cached.Time = now;
                Cache[player] = cached;
                return cached.Result;
            }
        }

        PlayerArmorResult result = ComputePlayerBiome(player);
        CharacterCache.Trim(Cache, now, ScoringConfig.GetCacheDuration());
        Cache[player] = new CachedBiome
        {
            Time = now,
            Biome = result != null ? result.Biome : null,
            Result = result,
            EquipmentSignature =
                player == Player.m_localPlayer ? GetEquipmentSignature(player) : 0L,
            Order = ArmorBiomeConfig.ActiveOrder,
            Index = GetIngredientIndex(),
        };
        return result;
    }

    /// <summary>
    /// True when the cached local player result is still valid: the equipped
    /// armor, the biome order and the ingredient index are unchanged. Avoids
    /// rebuilding recipes, sets and piece entries when nothing changed.
    /// </summary>
    private static bool CanReuseLocalResult(Player player, CachedBiome cached)
    {
        if (!ReferenceEquals(cached.Order, ArmorBiomeConfig.ActiveOrder))
            return false;
        if (!ReferenceEquals(cached.Index, GetIngredientIndex()))
            return false;
        return cached.EquipmentSignature == GetEquipmentSignature(player);
    }

    /// <summary>
    /// Allocation-free hash of the equipped armor item data read by
    /// ComputePlayerBiome and GetPieceName: item type, piece prefab name and
    /// shared name (recipe lookup key). Keep this in sync when the armor
    /// calculation starts reading another item field.
    /// </summary>
    private static long GetEquipmentSignature(Player player)
    {
        Inventory inventory = player != null ? player.GetInventory() : null;
        if (inventory == null)
            return 0L;
        List<ItemDrop.ItemData> items = inventory.GetAllItems();
        if (items == null)
            return 0L;
        unchecked
        {
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < items.Count; i++)
            {
                ItemDrop.ItemData item = items[i];
                if (
                    item == null
                    || !item.m_equipped
                    || item.m_shared == null
                    || ItemCategoryAdapter.GetCategory(item.m_shared.m_itemType)
                        != GearRules.ItemCategory.Armor
                )
                    continue;
                string pieceName = GetPieceName(item);
                for (int c = 0; c < pieceName.Length; c++)
                {
                    hash ^= pieceName[c];
                    hash *= 1099511628211UL;
                }
                hash ^= (ulong)'=';
                hash *= 1099511628211UL;
                string sharedName = item.m_shared.m_name;
                if (sharedName != null)
                {
                    for (int c = 0; c < sharedName.Length; c++)
                    {
                        hash ^= sharedName[c];
                        hash *= 1099511628211UL;
                    }
                }
                hash ^= (ulong)';';
                hash *= 1099511628211UL;
                hash ^= (ulong)(int)item.m_shared.m_itemType;
                hash *= 1099511628211UL;
                hash ^= (ulong)':';
                hash *= 1099511628211UL;
            }
            return (long)hash;
        }
    }

    /// <summary>
    /// Returns the detailed equipped armor result for the console commands.
    /// When forceRefresh is true, the ingredient index is rebuilt with a new
    /// source discovery and the cached result is recomputed immediately, so
    /// the command shows the current equipment and sources.
    /// </summary>
    internal static PlayerArmorResult GetPlayerArmorReport(Player player, bool forceRefresh)
    {
        if (player == null)
            return new PlayerArmorResult
            {
                Pieces = Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>(),
            };
        if (!forceRefresh)
            return GetPlayerArmorResult(player);
        RequestIndexRebuild();
        PlayerArmorResult result = ComputePlayerBiome(player);
        if (result == null)
            result = new PlayerArmorResult
            {
                Pieces = Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>(),
            };
        float now = Time.time;
        CharacterCache.Trim(Cache, now, ScoringConfig.GetCacheDuration());
        Cache[player] = new CachedBiome
        {
            Time = now,
            Biome = result.Biome,
            Result = result,
            EquipmentSignature =
                player == Player.m_localPlayer ? GetEquipmentSignature(player) : 0L,
            Order = ArmorBiomeConfig.ActiveOrder,
            Index = GetIngredientIndex(),
        };
        return result;
    }

    private static void LogArmorDetailsIfEnabled(Player player, PlayerArmorResult result)
    {
        if (!ArmorBiomeConfig.IsArmorLogsEnabled())
        {
            _armorLogsWereEnabled = false;
            return;
        }
        if (!_armorLogsWereEnabled)
        {
            _armorLogsWereEnabled = true;
            _armorLogsGeneration++;
        }
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] pieces =
            result != null && result.Pieces != null
                ? result.Pieces
                : Array.Empty<ArmorBiomeDiagnosticRules.ArmorPieceEntry>();
        string armorBiome = result != null ? result.Biome : null;
        List<string> lines = new List<string>(pieces.Length + 1);
        foreach (ArmorBiomeDiagnosticRules.ArmorPieceEntry piece in pieces)
            lines.Add(ArmorBiomeDiagnosticRules.FormatArmorPiece(player.name, piece));
        int rank = BiomeRules.GetRank(ArmorBiomeConfig.ActiveOrder, armorBiome);
        lines.Add(
            ArmorBiomeDiagnosticRules.FormatArmorSummary(player.name, armorBiome, rank, pieces)
        );
        string signature = string.Join("\n", lines);
        ArmorLogState state = ArmorLogStates.GetOrCreateValue(player);
        if (
            state.Generation == _armorLogsGeneration
            && string.Equals(state.Signature, signature, StringComparison.Ordinal)
        )
            return;
        state.Generation = _armorLogsGeneration;
        state.Signature = signature;
        if (WeakEnemiesIgnoreYou.Log == null)
            return;
        foreach (string line in lines)
            WeakEnemiesIgnoreYou.Log.LogInfo(line);
    }

    private static PlayerArmorResult ComputePlayerBiome(Player player)
    {
        if (player != Player.m_localPlayer)
            return ComputeFromZdo(player);

        List<ArmorBiomeEquippedItem> equipped = new List<ArmorBiomeEquippedItem>();
        Inventory inventory = player.GetInventory();
        if (inventory == null)
            return BuildArmorResult(equipped);
        HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ItemDrop.ItemData item in inventory.GetEquippedItems())
        {
            if (item == null || item.m_shared == null)
                continue;
            GearRules.ItemCategory category = ItemCategoryAdapter.GetCategory(
                item.m_shared.m_itemType
            );
            if (category != GearRules.ItemCategory.Armor)
                continue;
            HashSet<string> ingredients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectRecipeIngredients(item, ingredients, visited);
            equipped.Add(
                new ArmorBiomeEquippedItem
                {
                    PieceName = GetPieceName(item),
                    Category = category,
                    Ingredients = new List<string>(ingredients).ToArray(),
                }
            );
        }
        return BuildArmorResult(equipped);
    }

    private static PlayerArmorResult ComputeFromZdo(Player player)
    {
        List<ArmorBiomeEquippedItem> equipped = new List<ArmorBiomeEquippedItem>();
        ZNetView nview = player.GetComponent<ZNetView>();
        ZDO zdo = nview != null ? nview.GetZDO() : null;
        ObjectDB db = ObjectDB.instance;
        if (zdo == null || !zdo.IsValid() || db == null)
            return BuildArmorResult(equipped);

        HashSet<string> visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        AddZdoArmorIngredients(db, zdo.GetInt(ZDOVars.s_helmetItem), equipped, visited);
        AddZdoArmorIngredients(db, zdo.GetInt(ZDOVars.s_chestItem), equipped, visited);
        AddZdoArmorIngredients(db, zdo.GetInt(ZDOVars.s_legItem), equipped, visited);
        AddZdoArmorIngredients(db, zdo.GetInt(ZDOVars.s_shoulderItem), equipped, visited);
        return BuildArmorResult(equipped);
    }

    private static void AddZdoArmorIngredients(
        ObjectDB db,
        int hash,
        List<ArmorBiomeEquippedItem> equipped,
        HashSet<string> visited
    )
    {
        if (hash == 0)
            return;
        GameObject prefab = db.GetItemPrefab(hash);
        ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
        ItemDrop.ItemData item = drop != null ? drop.m_itemData : null;
        if (item == null || item.m_shared == null)
            return;
        GearRules.ItemCategory category = ItemCategoryAdapter.GetCategory(item.m_shared.m_itemType);
        if (category != GearRules.ItemCategory.Armor)
            return;
        HashSet<string> ingredients = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectRecipeIngredients(item, ingredients, visited);
        string pieceName = ArmorBiomeRules.NormalizePrefabName(prefab.name) ?? "Unknown";
        equipped.Add(
            new ArmorBiomeEquippedItem
            {
                PieceName = pieceName,
                Category = category,
                Ingredients = new List<string>(ingredients).ToArray(),
            }
        );
    }

    private static string GetPieceName(ItemDrop.ItemData item)
    {
        string name = item.m_dropPrefab != null ? item.m_dropPrefab.name : null;
        if (string.IsNullOrWhiteSpace(name))
            name = item.m_shared != null ? item.m_shared.m_name : null;
        return ArmorBiomeRules.NormalizePrefabName(name) ?? "Unknown";
    }

    private static void CollectRecipeIngredients(
        ItemDrop.ItemData item,
        HashSet<string> ingredients,
        HashSet<string> visited
    )
    {
        if (item == null || item.m_shared == null)
            return;
        string key = item.m_shared.m_name;
        if (!string.IsNullOrEmpty(key) && !visited.Add(key))
            return;

        ObjectDB db = ObjectDB.instance;
        if (db == null)
            return;
        Recipe recipe = db.GetRecipe(item);
        if (recipe == null || recipe.m_resources == null)
            return;
        ArmorBiomeRules.AddRecipeIngredients(
            ingredients,
            GetRecipeRequirements(recipe.m_resources)
        );
    }

    private static List<ArmorBiomeRecipeRequirement> GetRecipeRequirements(
        Piece.Requirement[] resources
    )
    {
        List<ArmorBiomeRecipeRequirement> requirements = new List<ArmorBiomeRecipeRequirement>();
        if (resources == null)
            return requirements;
        foreach (Piece.Requirement requirement in resources)
        {
            if (requirement == null || requirement.m_resItem == null)
                continue;
            string prefabName = ArmorBiomeRules.NormalizePrefabName(requirement.m_resItem.name);
            requirements.Add(
                new ArmorBiomeRecipeRequirement(prefabName, requirement.m_upgraderResource)
            );
        }
        return requirements;
    }

    private static PlayerArmorResult BuildArmorResult(List<ArmorBiomeEquippedItem> equipped)
    {
        string[] order = ArmorBiomeConfig.ActiveOrder;
        ArmorBiomeDiagnosticRules.ArmorPieceEntry[] pieces = ArmorBiomeRules.BuildArmorPieces(
            equipped,
            GetIngredientIndex(),
            order,
            out string biome
        );
        return new PlayerArmorResult
        {
            Biome = biome,
            Pieces = pieces,
            Rank = BiomeRules.GetRank(order, biome),
        };
    }

    /// <summary>
    /// Returns the ingredient biome index. The full source discovery
    /// (FindIndexSources) runs only when the index does not exist yet, when
    /// the ObjectDB, ZNetScene or ZoneSystem instance or its recipe, prefab
    /// or vegetation count changes, or when RequestIndexRebuild was called.
    /// Otherwise the signature is recomputed from the source components kept
    /// from the last discovery; the index is rebuilt from those cached
    /// components only when the signature differs, so in-place source edits
    /// are detected without a new FindObjectsOfTypeAll pass. Armor changes
    /// never scan or rebuild the index. Components created after the last
    /// discovery are not in the cache, but placed instances copy prefab data,
    /// and a new prefab changes m_prefabs.Count and triggers a new discovery.
    /// </summary>
    private static IngredientBiomeIndex GetIngredientIndex()
    {
        ObjectDB db = ObjectDB.instance;
        ZNetScene scene = ZNetScene.instance;
        ZoneSystem zone = ZoneSystem.instance;
        if (db == null || scene == null || zone == null)
            return null;
        int recipeCount = db.m_recipes != null ? db.m_recipes.Count : 0;
        int prefabCount = scene.m_prefabs != null ? scene.m_prefabs.Count : 0;
        int vegetationCount = zone.m_vegetation != null ? zone.m_vegetation.Count : 0;
        bool sameSources =
            _index != null
            && ReferenceEquals(_indexDatabase, db)
            && ReferenceEquals(_indexScene, scene)
            && ReferenceEquals(_indexZone, zone)
            && _indexRecipeCount == recipeCount
            && _indexPrefabCount == prefabCount
            && _indexVegetationCount == vegetationCount;
        if (!sameSources || _indexRebuildRequested)
        {
            FindIndexSources(
                out Smelter[] smelters,
                out Fermenter[] fermenters,
                out CookingStation[] stations,
                out SpawnSystemList[] spawnLists,
                out Plant[] plants,
                out Beehive[] beehives
            );
            _indexSmelters = smelters;
            _indexFermenters = fermenters;
            _indexStations = stations;
            _indexSpawnLists = spawnLists;
            _indexPlants = plants;
            _indexBeehives = beehives;
            _index = BuildIngredientIndex(
                db,
                zone,
                smelters,
                fermenters,
                stations,
                spawnLists,
                plants,
                beehives
            );
            _indexSourceSignature = GetCachedSourceSignature();
            _indexDatabase = db;
            _indexScene = scene;
            _indexZone = zone;
            _indexRecipeCount = recipeCount;
            _indexPrefabCount = prefabCount;
            _indexVegetationCount = vegetationCount;
            // The request is cleared only after a successful rebuild, so a
            // failed discovery or build is retried on the next call.
            _indexRebuildRequested = false;
            return _index;
        }
        ulong cachedSignature = GetCachedSourceSignature();
        if (_indexSourceSignature != cachedSignature)
        {
            _indexSourceSignature = cachedSignature;
            _index = BuildIngredientIndex(
                db,
                zone,
                _indexSmelters,
                _indexFermenters,
                _indexStations,
                _indexSpawnLists,
                _indexPlants,
                _indexBeehives
            );
        }
        return _index;
    }

    /// <summary>
    /// Builds the source signature hash from the component arrays kept from
    /// the last full discovery. No Unity scan, no new component arrays and no
    /// temporary strings: only the hash is computed from the cached
    /// components. Destroyed components compare null and are skipped.
    /// </summary>
    private static ulong GetCachedSourceSignature()
    {
        return GetIndexSourceSignature(
            _indexSmelters,
            _indexFermenters,
            _indexStations,
            _indexSpawnLists,
            _indexPlants,
            _indexBeehives
        );
    }

    /// <summary>
    /// Collects every loaded source object with one FindObjectsOfTypeAll pass over
    /// MonoBehaviour instead of six separate type scans. Each per-type scan walks
    /// every loaded object, so the six calls cost about six times the native scan.
    /// The six source types all derive from MonoBehaviour, so filtering the one
    /// result returns the same objects, including assets, prefabs and inactive
    /// objects. The arrays keep the scan order. Called by GetIngredientIndex only
    /// for the first build, a source instance or count change and explicit
    /// rebuild requests; its result is cached for the signature checks.
    /// </summary>
    private static void FindIndexSources(
        out Smelter[] smelters,
        out Fermenter[] fermenters,
        out CookingStation[] stations,
        out SpawnSystemList[] spawnLists,
        out Plant[] plants,
        out Beehive[] beehives
    )
    {
        MonoBehaviour[] behaviours = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
        List<Smelter> smelterList = new List<Smelter>();
        List<Fermenter> fermenterList = new List<Fermenter>();
        List<CookingStation> stationList = new List<CookingStation>();
        List<SpawnSystemList> spawnList = new List<SpawnSystemList>();
        List<Plant> plantList = new List<Plant>();
        List<Beehive> beehiveList = new List<Beehive>();
        foreach (MonoBehaviour behaviour in behaviours)
        {
            if (behaviour is Smelter smelter)
                smelterList.Add(smelter);
            else if (behaviour is Fermenter fermenter)
                fermenterList.Add(fermenter);
            else if (behaviour is CookingStation station)
                stationList.Add(station);
            else if (behaviour is SpawnSystemList list)
                spawnList.Add(list);
            else if (behaviour is Plant plant)
                plantList.Add(plant);
            else if (behaviour is Beehive beehive)
                beehiveList.Add(beehive);
        }
        smelters = smelterList.ToArray();
        fermenters = fermenterList.ToArray();
        stations = stationList.ToArray();
        spawnLists = spawnList.ToArray();
        plants = plantList.ToArray();
        beehives = beehiveList.ToArray();
    }

    /// <summary>
    /// Builds one allocation-free FNV-1a hash from the source component
    /// arrays, in the same style as GetEquipmentSignature. It covers the same
    /// content as the former signature string: conversions, spawners, plants
    /// and beehives, with the same normalization of prefab names. The method
    /// only reads the given components, so it serves both the full discovery
    /// and the cached signature check.
    /// </summary>
    private static ulong GetIndexSourceSignature(
        Smelter[] smelters,
        Fermenter[] fermenters,
        CookingStation[] stations,
        SpawnSystemList[] spawnLists,
        Plant[] plants,
        Beehive[] beehives
    )
    {
        unchecked
        {
            ulong hash = 14695981039346656037UL;
            foreach (Smelter smelter in smelters)
            {
                if (smelter == null)
                    continue;
                hash = HashChar(hash, 'S');
                if (smelter.m_conversion == null)
                    continue;
                foreach (Smelter.ItemConversion conversion in smelter.m_conversion)
                {
                    if (conversion == null)
                        continue;
                    hash = HashPrefabName(hash, conversion.m_from);
                    hash = HashChar(hash, '>');
                    hash = HashPrefabName(hash, conversion.m_to);
                    hash = HashChar(hash, ';');
                }
            }
            foreach (Fermenter fermenter in fermenters)
            {
                if (fermenter == null)
                    continue;
                hash = HashChar(hash, 'F');
                if (fermenter.m_conversion == null)
                    continue;
                foreach (Fermenter.ItemConversion conversion in fermenter.m_conversion)
                {
                    if (conversion == null)
                        continue;
                    hash = HashPrefabName(hash, conversion.m_from);
                    hash = HashChar(hash, '>');
                    hash = HashPrefabName(hash, conversion.m_to);
                    hash = HashChar(hash, ';');
                }
            }
            foreach (CookingStation station in stations)
            {
                if (station == null)
                    continue;
                hash = HashChar(hash, 'C');
                if (station.m_conversion == null)
                    continue;
                foreach (CookingStation.ItemConversion conversion in station.m_conversion)
                {
                    if (conversion == null)
                        continue;
                    hash = HashPrefabName(hash, conversion.m_from);
                    hash = HashChar(hash, '>');
                    hash = HashPrefabName(hash, conversion.m_to);
                    hash = HashChar(hash, ';');
                }
            }
            foreach (SpawnSystemList list in spawnLists)
            {
                if (list == null)
                    continue;
                hash = HashChar(hash, 'L');
                if (list.m_spawners == null)
                    continue;
                foreach (SpawnSystem.SpawnData spawner in list.m_spawners)
                {
                    if (spawner == null)
                        continue;
                    hash = HashChar(hash, spawner.m_enabled ? '1' : '0');
                    hash = HashChar(hash, spawner.m_devDisabled ? '1' : '0');
                    hash = HashInt(hash, (int)spawner.m_biome);
                    hash = HashChar(hash, ':');
                    hash = HashGameObjectName(hash, spawner.m_prefab);
                    hash = HashChar(hash, ':');
                    hash = HashString(hash, spawner.m_requiredGlobalKey ?? "");
                    hash = HashChar(hash, ':');
                    hash = HashString(hash, spawner.m_requiredPersistentEvent ?? "");
                    hash = HashChar(hash, ';');
                }
            }
            foreach (Plant plant in plants)
            {
                if (plant == null)
                    continue;
                hash = HashChar(hash, 'P');
                hash = HashInt(hash, (int)plant.m_biome);
                hash = HashChar(hash, ':');
                if (plant.m_grownPrefabs == null)
                    continue;
                foreach (GameObject grown in plant.m_grownPrefabs)
                {
                    hash = HashGameObjectName(hash, grown);
                    hash = HashChar(hash, ',');
                }
                hash = HashChar(hash, ';');
            }
            foreach (Beehive hive in beehives)
            {
                if (hive == null)
                    continue;
                hash = HashChar(hash, 'H');
                hash = HashInt(hash, (int)hive.m_biome);
                hash = HashChar(hash, ':');
                hash = HashPrefabName(hash, hive.m_honeyItem);
                hash = HashChar(hash, ';');
            }
            return hash;
        }
    }

    /// <summary>
    /// Hashes an item prefab name with the same normalization as
    /// ArmorBiomeRules.NormalizePrefabName, without allocating the trimmed
    /// string.
    /// </summary>
    private static ulong HashPrefabName(ulong hash, ItemDrop drop)
    {
        return HashNormalizedPrefabName(hash, drop != null ? drop.name : null);
    }

    private static ulong HashGameObjectName(ulong hash, GameObject prefab)
    {
        return HashNormalizedPrefabName(hash, prefab != null ? prefab.name : null);
    }

    private static ulong HashNormalizedPrefabName(ulong hash, string prefabName)
    {
        if (string.IsNullOrWhiteSpace(prefabName))
            return HashString(hash, null);
        int start = 0;
        int end = prefabName.Length;
        while (start < end && char.IsWhiteSpace(prefabName[start]))
            start++;
        while (end > start && char.IsWhiteSpace(prefabName[end - 1]))
            end--;
        if (end - start >= 7 && EndsWithCloneSuffix(prefabName, end))
        {
            end -= 7;
            while (end > start && char.IsWhiteSpace(prefabName[end - 1]))
                end--;
        }
        if (end == start)
            return HashString(hash, null);
        return HashSpan(hash, prefabName, start, end - start);
    }

    private static bool EndsWithCloneSuffix(string value, int end)
    {
        const string suffix = "(Clone)";
        int offset = end - suffix.Length;
        for (int i = 0; i < suffix.Length; i++)
        {
            if (value[offset + i] != suffix[i])
                return false;
        }
        return true;
    }

    private static ulong HashString(ulong hash, string value)
    {
        if (value == null)
            return HashInt(hash, -1);
        return HashSpan(hash, value, 0, value.Length);
    }

    private static ulong HashSpan(ulong hash, string value, int start, int length)
    {
        hash = HashInt(hash, length);
        int end = start + length;
        for (int i = start; i < end; i++)
            hash = HashChar(hash, value[i]);
        return hash;
    }

    private static ulong HashChar(ulong hash, char value)
    {
        unchecked
        {
            hash ^= (byte)value;
            hash *= 1099511628211UL;
            hash ^= (byte)(value >> 8);
            hash *= 1099511628211UL;
            return hash;
        }
    }

    private static ulong HashInt(ulong hash, int value)
    {
        unchecked
        {
            hash ^= (byte)value;
            hash *= 1099511628211UL;
            hash ^= (byte)(value >> 8);
            hash *= 1099511628211UL;
            hash ^= (byte)(value >> 16);
            hash *= 1099511628211UL;
            hash ^= (byte)(value >> 24);
            hash *= 1099511628211UL;
            return hash;
        }
    }

    private static IngredientBiomeIndex BuildIngredientIndex(
        ObjectDB db,
        ZoneSystem zone,
        Smelter[] smelters,
        Fermenter[] fermenters,
        CookingStation[] stations,
        SpawnSystemList[] spawnLists,
        Plant[] plants,
        Beehive[] beehives
    )
    {
        IngredientBiomeIndex index = new IngredientBiomeIndex();
        AddRecipes(index, db);
        AddConversions(index, smelters, fermenters, stations);
        AddVegetation(index, zone);
        AddSpawners(index, spawnLists);
        AddPlants(index, plants);
        AddBeehives(index, beehives);
        return index;
    }

    private static void AddRecipes(IngredientBiomeIndex index, ObjectDB db)
    {
        if (db.m_recipes == null)
            return;
        foreach (Recipe recipe in db.m_recipes)
        {
            if (recipe == null || recipe.m_item == null || recipe.m_resources == null)
                continue;
            string product = PrefabName(recipe.m_item);
            if (product == null)
                continue;
            ArmorBiomeRules.AddRecipeToIndex(
                index,
                product,
                GetRecipeRequirements(recipe.m_resources)
            );
        }
    }

    private static void AddConversions(
        IngredientBiomeIndex index,
        Smelter[] smelters,
        Fermenter[] fermenters,
        CookingStation[] stations
    )
    {
        foreach (Smelter smelter in smelters)
        {
            if (smelter == null || smelter.m_conversion == null)
                continue;
            foreach (Smelter.ItemConversion conversion in smelter.m_conversion)
            {
                if (conversion == null)
                    continue;
                index.AddConversionSource(
                    PrefabName(conversion.m_to),
                    PrefabName(conversion.m_from)
                );
            }
        }
        foreach (Fermenter fermenter in fermenters)
        {
            if (fermenter == null || fermenter.m_conversion == null)
                continue;
            foreach (Fermenter.ItemConversion conversion in fermenter.m_conversion)
            {
                if (conversion == null)
                    continue;
                index.AddConversionSource(
                    PrefabName(conversion.m_to),
                    PrefabName(conversion.m_from)
                );
            }
        }
        foreach (CookingStation station in stations)
        {
            if (station == null || station.m_conversion == null)
                continue;
            foreach (CookingStation.ItemConversion conversion in station.m_conversion)
            {
                if (conversion == null)
                    continue;
                index.AddConversionSource(
                    PrefabName(conversion.m_to),
                    PrefabName(conversion.m_from)
                );
            }
        }
    }

    private static void AddVegetation(IngredientBiomeIndex index, ZoneSystem zone)
    {
        if (zone.m_vegetation == null)
            return;
        foreach (ZoneSystem.ZoneVegetation vegetation in zone.m_vegetation)
        {
            if (
                vegetation == null
                || !vegetation.m_enable
                || vegetation.m_prefab == null
                || vegetation.m_biome == Heightmap.Biome.None
            )
                continue;
            AddPrefabSources(index, vegetation.m_prefab, GetBiomeNames(vegetation.m_biome));
        }
    }

    private static void AddSpawners(IngredientBiomeIndex index, SpawnSystemList[] spawnLists)
    {
        foreach (SpawnSystemList list in spawnLists)
        {
            if (list == null || list.m_spawners == null)
                continue;
            foreach (SpawnSystem.SpawnData spawner in list.m_spawners)
            {
                if (
                    spawner == null
                    || !spawner.m_enabled
                    || spawner.m_devDisabled
                    || spawner.m_prefab == null
                    || spawner.m_biome == Heightmap.Biome.None
                )
                    continue;
                bool conditional =
                    !string.IsNullOrEmpty(spawner.m_requiredGlobalKey)
                    || !string.IsNullOrEmpty(spawner.m_requiredPersistentEvent);
                if (conditional && !BiomeRules.IsSingleBiome(unchecked((uint)spawner.m_biome)))
                    continue;
                string[] biomeNames = GetBiomeNames(spawner.m_biome);
                AddPrefabSources(index, spawner.m_prefab, biomeNames);
                if (spawner.m_prefab.GetComponent<ItemDrop>() != null)
                    index.AddDirectSources(spawner.m_prefab.name, biomeNames);
            }
        }
    }

    private static void AddPlants(IngredientBiomeIndex index, Plant[] plants)
    {
        foreach (Plant plant in plants)
        {
            if (
                plant == null
                || plant.m_biome == Heightmap.Biome.None
                || plant.m_grownPrefabs == null
            )
                continue;
            string[] biomeNames = GetBiomeNames(plant.m_biome);
            foreach (GameObject grown in plant.m_grownPrefabs)
                AddPrefabSources(index, grown, biomeNames);
        }
    }

    private static void AddBeehives(IngredientBiomeIndex index, Beehive[] beehives)
    {
        foreach (Beehive hive in beehives)
        {
            if (hive == null || hive.m_biome == Heightmap.Biome.None || hive.m_honeyItem == null)
                continue;
            index.AddDirectSources(PrefabName(hive.m_honeyItem), GetBiomeNames(hive.m_biome));
        }
    }

    private static void AddPrefabSources(
        IngredientBiomeIndex index,
        GameObject prefab,
        string[] biomeNames
    )
    {
        if (prefab == null || biomeNames == null || biomeNames.Length == 0)
            return;
        HashSet<string> items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectPrefabSources(prefab, items, new HashSet<int>(), 0);
        foreach (string item in items)
            index.AddDirectSources(item, biomeNames);
    }

    private static void CollectPrefabSources(
        GameObject prefab,
        HashSet<string> items,
        HashSet<int> visited,
        int depth
    )
    {
        if (prefab == null || depth > 4 || !visited.Add(prefab.GetInstanceID()))
            return;
        foreach (MonoBehaviour behaviour in prefab.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null)
                continue;
            if (behaviour is CharacterDrop characterDrop)
            {
                AddCharacterDrops(characterDrop, items);
                continue;
            }
            if (behaviour is Pickable pickable)
            {
                AddGameObjectItem(pickable.m_itemPrefab, items);
                AddDropTableItems(pickable.m_extraDrops, items);
                continue;
            }
            if (behaviour is Fish fish)
            {
                AddGameObjectItem(fish.m_pickupItem, items);
                AddDropTableItems(fish.m_extraDrops, items);
                continue;
            }
            if (behaviour is TreeBase treeBase)
            {
                AddDropTableItems(treeBase.m_dropWhenDestroyed, items);
                if (treeBase.m_logPrefab != null)
                    CollectPrefabSources(treeBase.m_logPrefab, items, visited, depth + 1);
                continue;
            }
            if (behaviour is TreeLog treeLog)
            {
                AddDropTableItems(treeLog.m_dropWhenDestroyed, items);
                continue;
            }
            if (behaviour is MineRock mineRock)
            {
                AddDropTableItems(mineRock.m_dropItems, items);
                continue;
            }
            if (behaviour is MineRock5 mineRock5)
            {
                AddDropTableItems(mineRock5.m_dropItems, items);
                continue;
            }
            if (behaviour is Destructible destructible)
            {
                if (destructible.m_spawnWhenDestroyed != null)
                    CollectPrefabSources(
                        destructible.m_spawnWhenDestroyed,
                        items,
                        visited,
                        depth + 1
                    );
                continue;
            }
            if (behaviour is DropOnDestroyed dropOnDestroyed)
            {
                AddDropTableItems(dropOnDestroyed.m_dropWhenDestroyed, items);
                continue;
            }
            if (behaviour is Container container)
                AddDropTableItems(container.m_defaultItems, items);
        }
    }

    private static void AddCharacterDrops(CharacterDrop characterDrop, HashSet<string> items)
    {
        if (characterDrop.m_drops == null)
            return;
        foreach (CharacterDrop.Drop drop in characterDrop.m_drops)
        {
            if (drop != null)
                AddGameObjectItem(drop.m_prefab, items);
        }
    }

    private static void AddDropTableItems(DropTable table, HashSet<string> items)
    {
        if (table == null || table.m_drops == null)
            return;
        foreach (DropTable.DropData drop in table.m_drops)
            AddGameObjectItem(drop.m_item, items);
    }

    private static void AddGameObjectItem(GameObject prefab, HashSet<string> items)
    {
        if (prefab == null)
            return;
        string name = ArmorBiomeRules.NormalizePrefabName(prefab.name);
        if (name != null)
            items.Add(name);
    }

    private static string[] GetBiomeNames(Heightmap.Biome biome)
    {
        int raw = unchecked((int)biome);
        if (raw <= 0)
            return Array.Empty<string>();
        uint mask = unchecked((uint)raw);
        List<string> names = new List<string>();
        while (mask != 0)
        {
            uint bit = mask & ~(mask - 1);
            mask &= mask - 1;
            string name = BiomeCatalog.GetBiomeName((Heightmap.Biome)unchecked((int)bit));
            if (!string.IsNullOrWhiteSpace(name))
                names.Add(name.Trim());
        }
        return names.ToArray();
    }

    private static string PrefabName(ItemDrop drop)
    {
        return drop != null ? ArmorBiomeRules.NormalizePrefabName(drop.name) : null;
    }
}
