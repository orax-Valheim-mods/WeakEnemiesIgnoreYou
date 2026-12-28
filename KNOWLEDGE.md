# Knowledge

Working notes for `WeakEnemiesIgnoreYou`, from inspecting the Valheim 1.0 game code and live runs on
the Gale `dev` profile.

## Current behavior

- Scoring method: `ScoreMethod` selects `ArmorBiome` (default) or `ScoreFormula`. `ScoreFormula`
  computes a gear score (see below) and the player is stronger only with a strictly greater score
  (`playerScore > enemyScore`). `ArmorBiome` ignores gear scores and compares the highest biome
  among the equipped armor recipes with the enemy origin biome via `BiomeOrder` and
  `ArmorBiomeMargin`; see "Armor biome scoring method". Retaliation, bosses, dungeon enemies, tamed
  creatures and the other fear gates are shared by both methods.
- Gear score: player armor of equipped armor pieces plus best equipped weapon damage (the equipped
  weapon, or the best hotbar weapon when none is equipped); enemy armor of every armor piece in its
  inventory plus best weapon damage in its inventory (plus natural attack when it is not an
  inventory item); by default armor, weapon damage, total health, total stamina and total Eitr are
  added and multiplied by the star-level factor (1 + 0.5 \* max(0, level - 1)). The `ScoreFormula`
  setting replaces this calculation.
- A feared enemy (enabled, living, wild, non-excluded boss, hostile, player stronger) ignores the
  player: `BaseAI.FindEnemy` skips feared players, `MonsterAI.UpdateTarget` drops a feared target
  and calms the enemy. A feared enemy stays passive while it is not attacked.
- Retaliation: when any player damages a living wild non-tamed hostile `MonsterAI`, the `OnDamaged`
  prefix calls `RecordRetaliation` for that player, with no level, gear score or boss exclusion
  check. The same `OnDamaged` prefix calls `EnsureTarget` once through `MonsterAI.SetTarget`
  (clearing any other target first) so the attacker becomes the current target before the vanilla
  handler runs; vanilla `SetTarget` then sees an existing target and does nothing. From then on the
  mod does not touch the vanilla aggro timers (`m_timeSinceAttacking`,
  `m_timeSinceSensedTargetCreature`, `m_unableToAttackTargetTimer`, `m_pauseTimer`) and does not
  re-alert the enemy every frame. `IsRetaliating` is true only while the enemy's current target
  (`m_targetCreature`) is the recorded attacker. `IsFeared` returns false while `IsRetaliating`, so
  the `UpdateTarget` prefix keeps the attacker and `FindEnemy` does not skip them. When the vanilla
  AI clears or replaces the target (loss of sight or hearing, attacking or sensed timers, maximum
  chase distance from the spawn point, dead target, or another target), `IsRetaliating` becomes
  false, the attacker is feared again and the next `FindEnemy` skips them. No fixed duration is
  coded in the mod. Each new hit updates `Retaliation.LastHitTime`, makes the latest attacker the
  target, and starts a new retaliation log and attack count if the enemy was not targeting that
  attacker anymore. `RecordRetaliation`, `LogRetaliationAttack` and `CalmDown` only log, check
  `IsRetaliating`/`IsActiveFor`, and call `SetAlerted(false)` when calming. The `DoAttack` postfix
  logs successful attacks while the enemy still targets the attacker.
- Logs: `<enemy> [<biome>] will retaliate against <player>.` when retaliation starts, and
  `<enemy> [<biome>] attacked <player> during retaliation (attack <n>, <seconds> s after hit).` for
  each successful attack, where `<seconds>` is measured from the latest player hit
  (`Retaliation.LastHitTime`). There is no passive-hit log. `<biome>` is the enemy origin biome
  described below. Optional diagnostic logs under `Diagnostics/DetailedLogs` are described in
  "Detailed log diagnostics".
- Crown of Valheim exception: a player with `HelmetCrownofValheim` equipped makes the mod behave as
  if `Enabled=false` for that player on every behavior path, locally and for remote players.
  `CrownRules.IsCrownPrefabName` matches the prefab name (case, outer spaces and `(Clone)` suffix
  ignored). `CrownEquipment.IsEquipped(character)` checks only equipped items: `GetEquippedItems()`
  and `ItemDrop.ItemData.m_dropPrefab.name` for the local player, the `ZDOVars.s_helmetItem` hash
  through `ObjectDB.GetItemPrefab` for a remote player, cached for
  `ScoringConfig.GetCacheDuration()` seconds per character (default 1 s). Inventory-only
  crowns do nothing and vanilla Crown protection is unchanged. Enabled gate audit (all behavior
  reads):
  - `Patches.BaseAI_FindEnemy_SkipFearedPlayers.Prefix`: reads `Enabled` and returns vanilla
    behavior when `EnemyFear.HasUncrownedPlayer()` is false (every loaded player wears the Crown,
    local or remote). An enemy that can never fear anyone (dead, tamed, excluded boss, or dungeon
    enemy while `ExcludeDungeons` is on) gets the vanilla `BaseAI.FindEnemy` back through
    `EnemyFear.CanEverFear`. The filtered `FindEnemy` computes the per-enemy
    `EnemyFear.BeginSearch` context once, runs the cheap sleeping and sensing checks first, then
    calls `EnemyFear.IsFeared(ai, self, candidate, in context)`, which routes to
    `FearRules.Input.TargetWearsCrown`. The prefix reads the enemy `Character` through the cached
    `AccessTools.FieldRefAccess<BaseAI, Character>("m_character")` (`CharacterRef`) and calls
    `GetComponent<Character>()` only when that field is null. The nested patch type exposes
    `Initialize()`, called by `Awake` before `PatchAll()`, so the field ref is built at plugin load
    and a missing field fails visibly at startup.
  - `Patches.MonsterAI_UpdateTarget_DropFearedTarget.Prefix`: reads `Enabled` once, then calls
    `EnemyFear.IsActiveFor(player, enabled, out TargetGate)` so the crown state is read once, and
    passes the gate to `EnemyFear.IsFeared(ai, self, player, in gate)`. A crowned target is never
    dropped or calmed by the mod.
  - `Patches.MonsterAI_OnDamaged_Retaliation.Prefix`: reads `Enabled`, then returns when
    `EnemyFear.IsActiveFor(player)` is false before recording retaliation and setting the target (no
    retaliation state, target or log starts for a crowned attacker).
  - `Patches.MonsterAI_DoAttack_RetaliationLog.Postfix`: reads `Enabled`, then returns when
    `EnemyFear.IsActiveFor(player)` is false before `LogRetaliationAttack` (no attack log for a
    crowned target).
  - `EnemyFear` reads `Enabled` and the crown state through `ReadGate(player)`, which returns a
    `TargetGate` (readonly struct with `Enabled` and `Crown`). `ReadInput(ai, self, player)` calls
    `ReadGate` and `BeginSearch` and passes the result to
    `EnemyFear.BuildInput(ai, self, player, in TargetGate, selfInDungeon)`; `ShouldFear` and
    `IsFeared` call `ReadInput`, while `IsActiveFor(player, enabled, out TargetGate)` and the
    `FindEnemy` loop pass their own gate. `BuildInput` sets `FearRules.Input.TargetWearsCrown` from
    `gate.Crown` without reading it again; `FearRules.ShouldFear` returns false when either gate is
    false.
  - `EnemyFear.RecordRetaliation` and `IsRetaliating`: both check `IsActiveFor(attacker)` instead of
    a crown-only guard, so they also respect `Enabled` directly. The six behavioral `Enabled`
    reads (the IL audit decodes each overload by its parameter count) are in the four fear and
    retaliation patch entry points, `EnemyFear.ReadGate` and `EnemyFear.IsActiveFor(Character)`;
    `OnDamaged` and `UpdateTarget` have prefixes only.
  - `EnemyFear.IsActiveFor(character)` = character non-null && `Enabled.Value` &&
    !`CrownEquipment.IsEquipped(character)`. The overload
    `IsActiveFor(character, enabled, out TargetGate)` uses the caller's `Enabled` read and returns
    the gate with the crown state. `EnemyFear.HasUncrownedPlayer()` scans `Player.GetAllPlayers()`
    and returns true when a player has no crown; the result is cached for
    `ScoringConfig.GetCacheDuration()` seconds (`_hasUncrownedPlayerCacheTime`, initial
    `float.NegativeInfinity`) together with a reference snapshot of the player list
    (`_hasUncrownedPlayers`, `_hasUncrownedPlayerCount`, compared by reference in order in
    `SameUncrownedPlayers`), so a player joining, leaving, being replaced or moving drops the
    cache on the next call without a new Harmony patch. `CrownEquipment.Invalidate` drops the
    cache through `EnemyFear.InvalidateUncrownedPlayerCache()` so a local crown equip or unequip
    is immediate; a remote crown change can still be seen up to the cache delay later.
  - `WeakEnemiesIgnoreYou.Awake`/`Update` read `Enabled.Value` only to print config load/reload
    logs; that output is identical to `Enabled=false` and does not change behavior. The mod declares
    seven Harmony patches: the four fear and retaliation patches plus the `Humanoid.EquipItem` and
    `Humanoid.UnequipItem` postfixes that only notify armor changes and the `Player.SetLocalPlayer`
    postfix that only requests one armor refresh.
- Equal or stronger enemies are not feared and keep the vanilla attack behavior.
- Excluded bosses and excluded dungeon enemies stay aggressive: when `ExcludeBosses` is true, a boss
  never fears a player; when `ExcludeDungeons` is true (default), an enemy inside a loaded Valheim
  dungeon interior never fears a player. `EnemyFear.IsInDungeon(self)` requires both
  `self.InInterior()` (`position.y > 3000`, the interior layer where dungeon `Interior` prefabs are
  placed at +5000) and `Location.GetLocation(self.transform.position)` returning a non-null
  `Location` whose `m_hasInterior` is true. That excludes surface player-built buildings, which are
  not `Location` instances with an interior; a point near a dungeon entrance on the surface also
  fails the `InInterior()` check. It also does not exclude enemies in modded dungeons that do not
  use a `Location` with `m_hasInterior`; both cases keep the normal comparison.
  `Location.m_generator` is not used because it is null in vanilla location prefabs such as
  `Crypt2`, `Crypt3` and `Crypt4`; the `DungeonGenerator` is a child of their `Interior` prefab (for
  example `DG_ForestCrypt`). `FearRules.ShouldFear` applies this gate before choosing the scoring
  method, so both `ScoreFormula` and `ArmorBiome` respect `ExcludeDungeons`. With
  `ExcludeDungeons = false`, the normal scoring comparison applies inside dungeons.
  `EnemyFear.BeginSearch(ai, self)` checks `ExcludeDungeons` first and returns a `SearchContext`
  with the dungeon state computed once per `FindEnemy` call, so the lookup never runs when the
  setting is off and runs once per search instead of once per candidate.
  `EnemyFear.IsInDungeonCached` caches the result per `MonsterAI` in `DungeonCaches`
  (`ConditionalWeakTable<MonsterAI, DungeonCache>`) for 1 s (`Time.time`), so the 20 Hz
  `UpdateTarget` path no longer rescans loaded locations every tick; an enemy moved between the
  surface and a dungeon interior can keep its previous classification for at most 1 s.
  Retaliation is
  unchanged. Valheim stores no dungeon-instance ID on creatures or their ZDO, so detection is
  position-based and requires the dungeon `Location` instance to be loaded.
- Config: `General` has `Enabled` (default true), `ExcludeBosses` (default true) and
  `ExcludeDungeons` (default true, all score methods). The `ExcludeDungeons` description documents
  the exact `Character.InInterior()` plus `Location.m_hasInterior` criterion, the player-building
  and modded-interior non-exclusions, and both score methods. `Scoring` has `ScoreMethod` (default
  `ArmorBiome`, choices `ArmorBiome` and `ScoreFormula`), `ScoreFormula` (default
  `{armor} + {weapon} + {health} + {stamina} + {eitr}`), `EnemyScoreFormula` (default
  `({armor} + {health}) * 7`, cannot be empty) and `ArmorBiomeMargin` (default 2,
  `AcceptableValueRange<int>(0, 10)` so ConfigurationManager shows a 0 to 10 slider and BepInEx
  clamps out-of-range values). `ArmorBiomeChangeMessage` (default true, armor-change message),
  `ArmorBiomePauseMessage` (default true, pause menu message), `ArmorBiomeLocalizedNames` (string
  mode, default `Localized`, choices `BiomeOrder`, `English`, `Localized` for the on-screen messages
  only), `ArmorBiomeNonAggressiveMessage` (default `Non-aggressive biomes: {biomes}`) and
  `ArmorBiomeAggressiveMessage` (default `Aggressive biomes: {biomes}`), `ArmorBiomePauseMessageX`
  (default 20), `ArmorBiomePauseMessageY` (default 120), `ArmorBiomePauseMessageFontSize` (default
  18, `AcceptableValueRange<int>(8, 48)`) and `ArmorBiomePauseMessageWidth` (default 1200,
  `AcceptableValueRange<int>(100, 4000)`) are also in `Scoring`. A legacy boolean
  `ArmorBiomeLocalizedNames` value is migrated on load: true becomes `Localized` and false becomes
  `BiomeOrder`. The old single `ArmorBiomeMessage` option is replaced on load by the two message
  options, both keeping its value, and removed by `TakeLegacyArmorMessage`. `Diagnostics` has
  `DetailedLogs` (default false, optional decision diagnostic lines; does not change targeting) and
  `ArmorIngredientLogs` (default false, independent of `DetailedLogs`, logs equipped armor pieces,
  each ingredient with its retained biome, each piece biome and the final armor biome on calculation
  changes; does not change targeting). `Biomes` has `BiomeOrder` (default
  `Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth`) and
  `AcceptedBiomes` (read-only informational entry generated from the live biome list). `Commands`
  has `CommandName` (default `WeakEnemiesIgnoreYou`), the configurable console command name (empty
  disables the command; one word without spaces; registered in lowercase). The old separate
  `ArmorInfoCommand` and `ArmorIngredientsCommand` entries are removed on load by
  `TakeLegacyCommands` (`CommandConfig.RemoveLegacyEntries`). There is no retaliation setting:
  retaliation is active whenever the mod is enabled. The log shows
  `Enabled=..., ExcludeBosses=..., ExcludeDungeons=..., DetailedLogs=..., ScoreMethod=..., ScoreFormula=..., ArmorBiomeMargin=..., BiomeOrder=..., ArmorBiomeChangeMessage=..., ArmorBiomePauseMessage=..., ArmorBiomeLocalizedNames=..., ArmorIngredientLogs=..., CommandName=...`
  on load and reload.

## Enemy origin biome

- Vanilla stores no biome on characters or in their ZDO. It stores the spawn position:
  `BaseAI.Awake` reads `ZDO.GetVec3(ZDOVars.s_spawnPoint, transform.position)`, writes it back when
  the ZDO owner creates the creature, and keeps it fixed for idle roaming and chase distance. The
  key is `spawnpoint` (`ZDOVars.s_spawnPoint`) and is replicated and saved.
- `EnemyFear.GetOriginBiome(MonsterAI ai)` reads that ZDO key with `ZNetView.GetZDO().GetVec3`,
  falling back to the current position when the ZDO is missing or invalid, then calls
  `WorldGenerator.instance.GetBiome(spawnPoint)` (`Heightmap.Biome`) and returns the enum name:
  `Meadows`, `BlackForest`, `Swamp`, `Mountain`, `Plains`, `Mistlands`, `AshLands`, `DeepNorth`,
  `Ocean`. It returns `Unknown` when the world generator is null or the biome is `None`.
- Both enemy logs (`will retaliate` and `attacked ... during retaliation`) include the biome after
  the enemy name: `<enemy> [<biome>] ...`.
- Using the spawn position instead of the current position keeps the origin biome when the enemy
  follows the player across a biome edge. Faction is not an origin biome: for example Greydwarfs
  (`ForestMonsters`) spawn in Meadows and Black Forest, and raids bring enemies into other biomes.
  Dungeon interiors sit at the dungeon zone x/z with y + 5000, so the x/z lookup returns the
  dungeon's world biome.

## Biome order

- Valheim defines no biome difficulty or progression order: `Heightmap.Biome` is a flags enum,
  `BiomeIndex` is only a save index, and `Recipe`, `ItemDrop` and `ObjectDB` have no biome field.
  The mod therefore keeps its own ordered list, modifiable by the user through `BiomeOrder`.
- Accepted names are not hardcoded: mods can add new biomes. Expand World Data adds up to 23 custom
  biomes on top of the 9 default ones (custom flags starting at 1024 / 0x400, doubled for each new
  biome, plus 0x80) and Harmony-patches `Enum.GetNames`, `Enum.GetValues`, `Enum.TryParse` and
  `Enum.GetName` for `Heightmap.Biome` to expose custom biome names (identifiers such as `desert` or
  `AbyssalShelf`). Its custom names load in plugin `Start`, on world load/config sync and on data
  reload, so the list can change after our `Awake`. Marlthon-BiomeJungle (`BiomesJungle.dll`,
  registered id `marlthon.BiomesJungle`) uses the shared BiomeManager registry instead: it registers
  one `CustomBiome("SagaLand").SetDisplayName("Jungle")` (the constructor lowercases the id to
  `sagaland`; its enum value is 1024 / 0x400). BiomeManager does not patch `Enum.GetNames` or
  `Enum.GetValues` for `Heightmap.Biome`; it patches `Enum.TryParse<Heightmap.Biome>` (returns false
  for vanilla names and only resolves custom ids), `Enum.Parse(Type, string)` (tries custom ids then
  falls back to the vanilla parser) and `Enum.GetName` (returns ids from `EnumToName`). This is why
  `BiomeCatalog` uses `Enum.Parse` instead of generic `Enum.TryParse` and also reads the
  BiomeManager registry directly.
- Pure rules in `BiomeRules`: `IsSingleBiome(uint)` accepts only non-zero single-bit flags (so
  `None`, `All` and `Land` are excluded and custom bits are kept).
  `TryParseOrder(text, acceptedBiomes, out order, out error)` builds the accepted map from the
  passed names on every call; matching ignores case, spaces, hyphens and underscores (`Black Forest`
  -> `BlackForest`, `Ashlands` -> `AshLands`, `Abyssal Shelf` -> `AbyssalShelf`). Partial lists are
  allowed; empty input, empty entries, unknown names and duplicates (including two spellings of the
  same biome) are rejected. `GetRank(order, biomeName)` matches normalized names and returns the
  zero-based position or -1.
- Runtime adapter `BiomeCatalog`: `GetKnownBiomeNames()` calls
  `Enum.GetNames(typeof(Heightmap.Biome))`, filters every name with `IsSingleBiome`, then adds
  custom biome names from BiomeManager, removes duplicates and sorts the names. BiomeManager stores
  its registered `CustomBiome` objects in the `AppDomain` data key `BiomeManager_List_v3` (a
  `List<CustomBiome>`) and fills `BiomeManager.BiomeManager.BiomeData` (a
  `Dictionary<Heightmap.Biome, CustomBiome>`) in `Build()` during `WorldGenerator.VersionSetup`.
  `GetBiomeManagerCustomBiomeNames` reads the shared list and every loaded
  `BiomeManager.BiomeManager.BiomeData` by reflection through `GetBiomeDataField()`, which
  resolves and caches the static `BiomeData` `FieldInfo` once per manager type (the display-name
  lookup uses the same cached field); `GetCustomBiomeName` reads the instance field
  `DisplayName` (for example `Jungle`) and falls back to `Id` (`sagaland`).
  `GetBiomeName(Heightmap.Biome)` checks `BiomeData` for a custom display name first, then calls
  `Enum.GetName` so Expand World Data names appear in logs, and falls back to `biome.ToString()`
  (including when a mod patch returns "None" for an unknown non-zero flag). `IsSingleBiome(name)`
  calls `Enum.Parse(typeof(Heightmap.Biome), name, false)` and `BiomeRules.IsSingleBiome`, so
  composite flags (`All`, `Land`) and `None` are rejected; if `Enum.Parse` throws
  `ArgumentException`, the name is kept because a mod exposed it through `Enum.GetNames`.
  `Enum.Parse` is used instead of generic `Enum.TryParse<Heightmap.Biome>` because BiomesJungle
  prefixes `Enum.TryParse` for `Heightmap.Biome` and returns false for vanilla names such as `All`
  and `Land`, which made `AcceptedBiomes` include them; BiomesJungle's `Enum.Parse` patch tries
  custom ids and falls back to the original parser, so vanilla names resolve.
- `BiomeOrder` (section `Biomes`) defaults to
  `Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth`, from weakest to
  strongest. `Ocean` is accepted because it is in the live list, but is not in the default list
  because it is not a progression biome. Its config description lists the accepted biome names found
  at startup and points to `AcceptedBiomes` for the live list.
- `AcceptedBiomes` (section `Biomes`) is a read-only informational entry filled with the live biome
  names joined by `, ` and tagged with a local `ConfigurationManagerAttributes` tag whose `ReadOnly`
  field is true. BepInEx has no native readonly flag; shudnal ConfigurationManager recognizes the
  tag and shows the value without allowing edits, and the mod overwrites manual config edits on
  load/reload. `UpdateAcceptedBiomes` assigns `AcceptedBiomes.Value` when it differs from the live
  list; BepInEx saves on set (`SaveOnConfigSet` is true by default). `ApplyBiomeOrder` calls it and
  returns whether the value changed; `Update` refreshes `_configWriteTimeUtc` when
  `ArmorBiomeConfig.ReloadBiomeOrder` or `ArmorBiomeConfig.RefreshBiomeOrderIfCatalogChanged` saved
  the config so the mod's own write does not trigger a reload log.
- `ArmorBiomeConfig` owns the `ArmorBiome` options: `ArmorBiomeMargin` in `Scoring`, `BiomeOrder`
  and `AcceptedBiomes` in `Biomes`, and `ArmorIngredientLogs` in `Diagnostics`. `ScoringConfig.Bind`
  calls `ArmorBiomeMethod.BindConfig`, which binds `ArmorBiomeMargin` and the biome entries through
  `ArmorBiomeConfig.Bind`, and `ArmorBiomeMethod.BindDiagnostics`, which binds `ArmorIngredientLogs`
  through `ArmorBiomeConfig.BindDiagnostics`. `TakeLegacyBiomeOrder` runs in
  `ArmorBiomeConfig.BindBiomes`: it binds temporary `General` entries to read any old `BiomeOrder`
  value, removes both old `General` biome entries with `Config.Remove` and saves the file, so the
  moved settings keep their value and the config file has no duplicate biome keys.
  `WeakEnemiesIgnoreYou.Awake` reads `BiomeCatalog.GetKnownBiomeNames()` once, passes the live names
  to `ScoringConfig.Bind`, and calls `ArmorBiomeConfig.ReloadBiomeOrder`. `ApplyBiomeOrder` parses
  `BiomeOrder.Value` with the live names, updates `AcceptedBiomes`, keeps the effective order in
  `ArmorBiomeConfig.ActiveOrder` and stores the catalog signature. `Update` calls
  `ArmorBiomeConfig.ReloadBiomeOrder` after `Config.Reload()` and polls
  `ArmorBiomeConfig.RefreshBiomeOrderIfCatalogChanged` every 60 seconds (`BiomeRefreshInterval`,
  `Time.unscaledTime`; raised from 15 s, so a biome registered by another mod is picked up at most
  one minute later). `GetKnownBiomeNames()` also resets the BiomeManager display-name cache
  (`_biomeManagerDisplayNames`, `_biomeManagerDisplayNamesResolved`); `ResolveBiomeManagerDisplayNames`
  builds it once as a `Dictionary<Heightmap.Biome, string>` that `GetBiomeManagerDisplayName` reads
  instead of walking `BiomeData` through reflection on every `GetBiomeName` call. An empty
  `BiomeData` (world not built yet) is not cached and is retried on the next call; an absent
  manager is remembered until the next catalog refresh. When
  the catalog signature changes, it re-applies `BiomeOrder` and logs
  `Biome list changed. BiomeOrder=<order>` if the effective order changed. An invalid value logs
  `Invalid BiomeOrder: <error> Falling back to the default order.` and falls back to the default
  order. The load and reload log lines include `BiomeOrder=<effective order>`. The profile dev
  config has the updated `BiomeOrder` description and
  `AcceptedBiomes = AshLands, BlackForest, DeepNorth, Jungle, Meadows, Mistlands, Mountain, Ocean, Plains, Swamp`
  (the live hot reload added `Jungle` after BiomeManager registration); the profile `BiomeOrder` is
  user-edited (it included `Jungle` at one point and currently uses the default progression order)
  and the profile test validates it against `AcceptedBiomes` instead of requiring the default order.
- `EnemyFear.GetOriginBiome` returns `BiomeCatalog.GetBiomeName(biome)` so enemy logs use modded
  biome names (or the numeric flag when no mod name lookup exists).
- The `ArmorBiome` scoring method consumes the biome order (see "Armor biome scoring method").

## Armor biome scoring method

- `ScoreMethod` in `Scoring` selects the method. Pure `ScoringMethodRules` holds the method names
  `ScoreFormula` and `ArmorBiome`, the default `ArmorBiome`, the `MethodNames` choice list ordered
  `ArmorBiome`, `ScoreFormula` and `NameMatches`. `ScoringConfig` binds the selector;
  `ScoringMethods.Resolve` matches names ignoring case and outer spaces and falls back to
  `ArmorBiome` for any unknown or empty value. The config bind uses `AcceptableValueList<string>`
  for ConfigurationManager. `ScoringConfig` also binds `ScoringCacheDuration` in `Scoring` (default
  `1f`, `AcceptableValueRange<float>(0.05f, 10f)` for the slider) and exposes
  `GetCacheDuration()`, which falls back to the default when the entry is absent, rejects NaN and
  clamps manual values to the range. `ScoringConfig.FormatLogFields` starts with
  `ScoringCacheDuration=<value>` formatted with the invariant culture.
- Method separation: `IScoringMethod` is implemented by `ScoreFormulaMethod` and `ArmorBiomeMethod`
  and registered in `ScoringMethods.All`. Each method owns its configuration bindings, its
  `Evaluate` comparison (`ScoringEvaluation` with `PlayerStronger` and `FailureReason`) and its
  diagnostic formatter (`FormatDiagnostic`, `FormatLogFields`). `ScoreFormulaMethod` uses
  `ScoreFormulaConfig` and `GearScore`; `ArmorBiomeMethod` uses `ArmorBiomeConfig` and
  `ArmorBiomeScore`. `ScoreFormulaConfig` owns `ScoreFormula` and `TakeLegacyFormula`;
  `ArmorBiomeConfig` owns `ArmorBiomeMargin`, `ArmorBiomeChangeMessage`, `ArmorBiomePauseMessage`,
  `ArmorBiomeLocalizedNames`, `ArmorBiomeNonAggressiveMessage`, `ArmorBiomeAggressiveMessage`,
  `ArmorBiomePauseMessageX`/`Y`, `ArmorBiomePauseMessageFontSize`, `ArmorBiomePauseMessageWidth`,
  `BiomeOrder` (with `ArmorBiomeNameRules` holding the name mode names and normalization and
  `ArmorBiomeMessageRules` holding the text templates), `AcceptedBiomes`, `ArmorIngredientLogs`,
  `TakeLegacyArmorMessage` and `TakeLegacyBiomeOrder`; `DiagnosticConfig` owns `DetailedLogs`;
  `ScoringConfig` delegates to the registered methods and builds the load/reload log fields in
  method order. `ItemCategoryAdapter.GetCategory` is shared by `GearScore` and `ArmorBiomeScore`.
- `ArmorBiomeRules` has no Unity/Valheim types so it is linked into the test project. The old static
  `IngredientBiomes` table and `GetIngredientBiome` were removed. `NormalizePrefabName` trims and
  strips a trailing `(Clone)`. `GetLowestBiome(biomes, order)` and `GetHighestBiome(biomes, order)`
  call `BiomeRules.GetRank` for each biome and return the canonical name from `order` with the
  lowest or highest rank, or null when none has a rank (empty input, null order or all biomes absent
  from the order). `IsStronger(playerRank, enemyRank, margin)` returns false when either rank is -1
  (unknown biome, no equipped armor with a known recipe, or biome absent from `BiomeOrder`), clamps
  a negative margin to 0, and returns `playerRank - enemyRank >= margin`. Margin 0 includes the same
  biome; margin 1 ignores every strictly lower biome; margin 2 (default) ignores biomes at least two
  ranks lower. This matches the requested Swamp example: Swamp rank 2 vs BlackForest rank 1 is
  stronger with margin 1 and 2, while Meadows rank 0 is stronger only with margin 2.
  `PartitionBiomes(order, playerRank, margin, out nonAggressive, out aggressive)` splits the biomes
  in `order` by `IsStronger(playerRank, rank, margin)` for each rank `0..order.Length-1`, returning
  empty arrays for a null/empty order. The right-hand `biomes` subcommand and the on-screen armor
  message both use it so their groups stay identical. `GetLocationFallbackBiome` maps only the six
  vanilla ingredients whose sole sources are on-demand dungeon or location prefabs (not
  always-loaded open-world data): `BoneFragments` -> Meadows, `CrownJewel` -> DeepNorth,
  `Fish4_cave` -> Ocean, `GoldOre` -> DeepNorth, `TrophyCultist` -> Mountain, `WolfHairBundle` ->
  Mountain.
- `IngredientBiomeIndex` (new pure file, linked into the test project) stores direct source biomes,
  conversion sources (station output -> inputs) and recipe ingredients (product -> requirements).
  `ResolveBiomes(ingredientName)` normalizes the name, walks conversions and recipes recursively
  with a visited set (cycle safe) and arbitrary depth, unions direct source biomes and
  `GetLocationFallbackBiome` values, and caches the result until a new source link is added.
  `ResolveBiomes` always returns a new `HashSet<string>` copy so callers cannot modify the cached
  set. `ResolvePrimaryBiome(ingredientName, order)` returns `GetLowestBiome` of the resolved biomes
  and reads the cached set directly through `ResolveCached` without copying it (read-only use).
  This replaces the static table: open-world data resolves Iron -> Swamp, Bronze -> BlackForest
  (Copper/Tin -> ores, Ocean ignored by the order), Silver -> Mountain, LinenThread -> Plains,
  Carapace/Mandible/ScaleHide -> Mistlands, FlametalNew/AskHide -> AshLands, MooseHide/
  MoldArmor\*/NornThread/Leatherstraps -> DeepNorth (Jotun spawns in DeepNorth), BoneFragments ->
  Meadows (fallback plus Swamp/DeepNorth sources), fish -> their spawn biome (Fish12 -> Mistlands,
  Ocean ignored when absent from the order), and Gold -> DeepNorth through its GoldOre conversion
  and fallback.
- `ArmorBiomeScore` is the Valheim adapter. Player armor: the local player (`Player.m_localPlayer`)
  uses `GetInventory().GetEquippedItems()`, filters items with
  `ItemCategoryAdapter.GetCategory(...) == GearRules.ItemCategory.Armor` (Helmet, Chest, Legs,
  Shoulder), and collects the ingredients of each piece's recipe. Remote players
  (`player != Player.m_localPlayer`) read the character `ZNetView.GetZDO()` (valid ZDO and
  `ObjectDB.instance` required) and the four replicated equipment hashes `ZDOVars.s_helmetItem`,
  `s_chestItem`, `s_legItem`, `s_shoulderItem`; `ObjectDB.GetItemPrefab(hash)` gives the prefab
  `ItemDrop.m_itemData`, which is filtered to armor and resolved the same way. Quality is irrelevant
  because only the recipe matters. Non-player characters return null (enemy armor is not used by
  this method).
- `CollectRecipeIngredients(item, ingredients, visited)` calls `ObjectDB.instance.GetRecipe(item)`
  (which matches `Recipe.m_item.m_itemData.m_shared.m_name` against the item shared name), iterates
  `Recipe.m_resources` (`Piece.Requirement[]`), skips null requirements and null `m_resItem`,
  normalizes `requirement.m_resItem.name`, and passes `ArmorBiomeRecipeRequirement` values to pure
  `ArmorBiomeRules.AddRecipeIngredients`, which skips `m_upgraderResource` entries and adds the
  names to the ingredient set. A `visited` set of shared item names avoids repeated recipes across
  armor pieces. `GetPieceName` reads `ItemDrop.ItemData.m_dropPrefab.name` (falling back to
  `m_shared.m_name` and `Unknown`). The adapter builds `ArmorBiomeEquippedItem` values (piece name,
  category, ingredient names) and `ArmorBiomeScore.BuildArmorResult` delegates to pure
  `ArmorBiomeRules.BuildArmorPieces`: it keeps only `GearRules.ItemCategory.Armor` items, resolves
  each piece through `ArmorBiomeRules.ResolveArmorPiece` (sorted ingredients, `ResolvePrimaryBiome`
  with the order, `ArmorIngredientEntry` and `ArmorPieceEntry` with the highest piece biome), sorts
  pieces by name and keeps `GetHighestBiome` as the final armor biome; an empty or unavailable
  player returns an empty piece list and a null biome. Pure tests drive fake recipes (including
  upgrader entries), conversions, a Swamp armor piece with two BlackForest pieces, and non-armor
  equipped items through these same helpers.
- `GetIngredientIndex` builds the index lazily. The full source discovery (`FindIndexSources`, one
  `Resources.FindObjectsOfTypeAll<MonoBehaviour>()` pass that filters the result into the six
  source arrays `Smelter`, `Fermenter`, `CookingStation`, `SpawnSystemList`, `Plant` and `Beehive`,
  keeping scan order) runs only when the index does not exist yet, when the `ObjectDB`, `ZNetScene`
  or `ZoneSystem` instance changes, when recipe, prefab or vegetation counts change, or when
  `RequestIndexRebuild()` requested a rebuild. `RequestIndexRebuild()` is called by explicit
  events only: the `ConfigReloaded` handler, the config reload block in `Update` (a mod or the
  player can edit conversions, spawners, plants or beehives and reload the config), the biome
  catalog refresh when `RefreshBiomeOrderIfCatalogChanged` returns true, and
  `GetPlayerArmorReport(player, true)` used by the `armorinfo`, `armoringredients` and `biomes`
  console commands. Armor changes never scan or rebuild the index: `_indexArmorVersion` is
  removed and `_localArmorVersion` now only marks the armor message and the armor log for one
  refresh. Each typed `Resources.FindObjectsOfTypeAll<T>()` call walked every loaded object, so the
  six former calls cost about six native scans (5.7-8.3 ms each, 39-43 ms per refresh in the live
  profile); the single `MonoBehaviour` scan and filter cost about 10.6 ms in a live benchmark and
  returned the same source counts (S=9 F=1 C=4 L=4 P=22 H=2) and signature string. In
  ValheimProfiler on a live Plains session the `GetIndexSourceSignature` max went from 41.7 ms
  (1 sample per 60 s window) to 11.5-14.0 ms (2 samples per window, one method instrumented; with
  all 327 methods instrumented the extra hook overhead raised it to about 15-16 ms), below the
  16.7 ms frame budget at 60 FPS; `weakenemiesignoreyou armorinfo` still reported Mountain rank 3
  for the four equipped wolf and drake pieces. That profile session ran the older armor-triggered
  scan. The arrays found by the last full discovery stay cached in `_indexSmelters`,
  `_indexFermenters`, `_indexStations`, `_indexSpawnLists`, `_indexPlants` and `_indexBeehives`.
  `GetIndexSourceSignature` only reads the component arrays passed to it and builds one
  allocation-free 64-bit FNV-1a hash (same style as `GetEquipmentSignature`) from conversions,
  spawners, plants and beehives; `HashNormalizedPrefabName` applies the same trim and `(Clone)`
  suffix rules as `NormalizePrefabName` without allocating, and length prefixes keep joined names
  unambiguous. After discovery, every `GetIngredientIndex` call with unchanged instances and
  counts recomputes the hash from the cached components (`GetCachedSourceSignature`: a few dozen
  components, no Unity scan, no temporary string) and rebuilds the index from those same cached
  arrays only when the hash differs (`_indexSourceSignature` is a `ulong`). The character lengths
  quoted in the older live-check notes below describe the former string signature. In-place edits of conversions, spawners, plant grown prefabs or beehive honey items on
  the components found at the last discovery are therefore detected on the next
  `GetIngredientIndex` call and rebuild the index without a new `FindObjectsOfTypeAll` pass.
  Components created after the last discovery (a newly placed smelter or plant) are not in the
  cache; placed instances copy prefab data, so the index content is unchanged, and a new prefab
  changes `m_prefabs.Count` and triggers a new discovery. Destroyed cached components compare null
  and are skipped, so destroying an instance changes the signature once and rebuilds from the
  cache without a scan. Live checks in Valheim 1.0.32 on the Gale `dev` profile (Plains,
  25 Dec 2026, temporary probe logs removed after the test) were made with the older
  armor-triggered scan: weapon and shield actions logged 8 `NotifyLocalArmorChanged` events (2 with
  a null item) and 85 `GetIngredientIndex` checks with 0 signature scans and 0 rebuilds; each
  armor item event gave exactly 1 scan on the next index check and 0 rebuilds; the index was built
  once at plugin reload, and `armorinfo` still reported Mountain rank 3 with the original four
  pieces after the equipment was restored. The same profile showed that the reload build (22
  `Plant` prefab assets) already resolved Barley=[Plains], Flax=[Plains],
  Carrot=[Meadows,BlackForest,Plains,AshLands],
  Turnip=[Meadows,Swamp,BlackForest,Plains,AshLands,Mistlands],
  Onion=[Meadows,BlackForest,Plains,AshLands] and LinenThread=[Plains]. Two deaths in the base
  fire dropped the inventory into tombstones; both were recovered and the four armor pieces
  re-equipped, which gave 4 scans and 1 rebuild (the first post-reload scan had a different
  signature from the reload one, 6918 to 5756 chars, with the same 22 plants). Console-spawning a
  `sapling_carrot` piece with its active placement ghost added 2 plants (22 to 24, 5756 to 5798
  chars) and the next armor event rebuilt the index with the same crop biomes; harvesting a
  console-spawned `Pickable_Carrot` did not change the signature, because a grown pickable is not
  a scanned source and `Resources.FindObjectsOfTypeAll` always finds every `Plant` prefab asset,
  which already supplies all crop sources. An existing or removed `Plant` instance (or its
  placement ghost) changes the signature but not the index content. The new cached-signature
  behavior is covered by the IL checks and the Debug build; it was not yet exercised in a live
  game session.
  `BuildIngredientIndex` reads
  `ObjectDB.m_recipes` (skipping `m_upgraderResource`), conversions from every loaded `Smelter`,
  `Fermenter` and `CookingStation` collected by `FindIndexSources`, enabled
  `ZoneSystem.m_vegetation` prefabs, `SpawnSystemList.m_spawners` (skipping disabled spawners and
  conditional multi-biome spawners; single-biome conditional spawners such as Jotun in DeepNorth
  count), `Plant.m_grownPrefabs`, and `Beehive.m_honeyItem`. `CollectPrefabSources` walks
  `GetComponentsInChildren<MonoBehaviour>(true)` and collects drops from `CharacterDrop`,
  `Pickable`, `Fish`, `TreeBase` (including its log prefab), `TreeLog`, `MineRock`, `MineRock5`,
  `Destructible` (its spawned prefab), `DropOnDestroyed` and `Container`. `GetBiomeNames` splits
  each biome flag mask bit and resolves the name through `BiomeCatalog.GetBiomeName`, preserving
  modded biome display names; negative biome masks are ignored. Offline UnityPy simulation on bundle
  `c4210710` and the base location list covered 63 of the 69 armor ingredients directly; the six
  location-only ingredients use the fallback, and all 69 are covered. The Debug build hot-reloaded
  cleanly in the live Gale `dev` session (`WeakEnemiesIgnoreYou 0.1.0 loaded.` and the load line,
  without patch exception); in-game dynamic biome behavior was not exercised from the assistant
  session.
- Caching uses the shared scoring cache delay: `ArmorBiomeScore` caches the detailed
  `PlayerArmorResult` (final biome and sorted piece entries) per `Character` for
  `ScoringConfig.GetCacheDuration()` seconds (default 1 s, `Time.time`). `GearScore.Cache`,
  `CrownEquipment.Cache` and `ArmorBiomeScore.Cache` are bounded by `MaxCacheEntries` (256) through
  `TrimCache(now, maxAge)`, called before inserting the new entry: when the cache has reached 256
  entries it drops keys whose Unity object is destroyed (`entry.Key == null`, Unity null-equals
  overload) and entries whose delay expired, rebuilds the dictionary with the survivors and evicts
  the oldest entries only when too many live, fresh entries remain. A busy world with more than 256
  evaluated characters no longer clears the whole cache on every insert. `RequestLocalArmorRefresh`
  no longer clears the whole cache: it removes only the `Player.m_localPlayer` entry and marks the
  local armor message and log for a refresh. `GearScore.Get` and
  `CrownEquipment.IsEquipped` use the same configurable delay for their per-character caches. When the entry of the local player
  expires, `GetPlayerArmorResult` calls `CanReuseLocalResult`: it recomputes only when the equipped
  armor signature (`GetEquipmentSignature`, an allocation-free FNV hash over equipped armor item
  type, piece prefab name and shared name read from `Inventory.GetAllItems()`), the `ActiveOrder`
  array reference or the `IngredientBiomeIndex` reference changed; otherwise it only refreshes the
  entry time and returns the same `PlayerArmorResult` object. `NotifyLocalArmorChanged(character,
  item)` invalidates that entry immediately and increments `_localArmorVersion` when the local
  player equips or unequips an armor item (`ItemCategoryAdapter.GetCategory` is `Armor`); it is
  called by Harmony postfixes on `Humanoid.EquipItem` and `Humanoid.UnequipItem`, the game methods
  that change the equipped items. For any local equipped or unequipped item, including weapons, it
  drops the local player entry from `GearScore` (`GearScore.Invalidate(player)`) so ScoreFormula
  gear changes apply immediately. Non-armor items then stop there. For armor items, the same method
  drops the local player entry from `CrownEquipment` (`CrownEquipment.Invalidate(character)`) so a
  Crown of Valheim equip or unequip changes the active mod state immediately, and calls
  `ArmorBiomeScore.RequestLocalArmorRefresh()` to drop the local player armor result and mark the
  armor message and the armor log for one refresh on the next `Update`.
- The enemy origin biome and its biome-order rank are cached once per `MonsterAI` in `EnemyCache`
  (`ConditionalWeakTable<MonsterAI, EnemyBiomeCache>`, with `Biome`, `Order` and `Rank`) with no
  time limit, because the replicated ZDO `spawnpoint` key and its biome are fixed for the enemy
  lifetime and the entry disappears with the enemy object. `GetEnemyBiome` calls
  `EnemyFear.GetOriginBiome(ai)`; it does not cache `Unknown` biomes (`EnemyFear.UnknownBiome`) and
  does not cache the result when `EnemyFear.HasFixedSpawnPoint(ai)` is false (the ZDO has no stored
  spawn point and the lookup falls back to the moving current position).
  `EnemyFear.HasFixedSpawnPoint` checks the ZDO `spawnpoint` key with `ZDO.GetVec3(hash, out value)`.
  `GetEnemyRank` returns the cached rank while the `ActiveOrder` array reference stored in `Order`
  is unchanged; a new order array (a changed `BiomeOrder`; equal parsed orders keep the old array)
  recomputes `BiomeRules.GetRank(order, biome)` once and stores it with the new reference.
- A mod that writes `ItemDrop.ItemData.m_equipped` directly instead of calling
  `Humanoid.EquipItem`/`UnequipItem` bypasses `NotifyLocalArmorChanged`: the armor message and log
  stay unchanged until the next event (armor change, config reload or setting change, local player
  spawn, biome order change or plugin startup), while the scoring path still detects the change on
  its next cache check, at most `ScoringCacheDuration` seconds later (default 1 s) through
  `CanReuseLocalResult`, `GearScore.Get` and `CrownEquipment.IsEquipped`. The same bypass also
  delays a Crown of Valheim active-state change until the next event; the scoring path's
  `CrownEquipment` cache refreshes on its own after the same delay. The bypass also leaves
  `_localArmorVersion` unchanged, so the armor log and the armor message wait for the next event;
  the ingredient index does not depend on the equipped armor, so it is unaffected.
- `GetPlayerBiome` (Character) returns its biome and triggers the optional armor detail log, and
  `GetEnemyBiome(MonsterAI)` is public so the diagnostic log can show the same cached names.
  `BuildArmorResult` stores the biome rank (`BiomeRules.GetRank(order, biome)`) in
  `PlayerArmorResult.Rank`; `GetPlayerBiome` and `GetPlayerRank` share
  `GetLoggedPlayerArmorResult(player)` (cached `GetPlayerArmorResult` plus
  `LogArmorDetailsIfEnabled(player, result)`), and `GetPlayerRank` returns `result.Rank` (-1 for
  non-players or empty results) without re-running `GetRank`. `GetEnemyRank` reuses the cached `EnemyBiomeCache.Rank`
  when the `ActiveOrder` reference is unchanged. Changing `BiomeOrder` or the equipped armor
  therefore takes effect after at most `ScoringCacheDuration` seconds (default 1 s); equipped armor
  changes are detected immediately for the message and the log through `_localArmorVersion`, and
  `RequestLocalArmorRefresh` drops only the local player armor result on armor, config,
  player-spawn and biome-order events so new settings apply to the local player on the refresh;
  remote player results stay cached until their delay expires.
- `FearRules.Input` is method-agnostic: the adapters fill `PlayerStronger` and
  `ScoringFailureReason`. `FearRules.PassesCheapGates` keeps the shared gates (enabled, living
  non-tamed non-boss hostile player target, player not wearing `HelmetCrownofValheim`, dungeon
  exclusion) and `FearRules.ShouldFear` returns `PassesCheapGates(in input) && input.PlayerStronger`.
  `FearRules.GetReason` reports `ScoringFailureReason` when the player is
  not stronger (falling back to `player is not stronger`). `GearRules.GetFailureReason` returns
  `player score not higher`; `ArmorBiomeRules.GetFailureReason` returns `unknown armor biome`,
  `unknown enemy origin biome` or `armor margin not reached`.
  `EnemyFear.BuildInput(ai, self, player, in TargetGate, selfInDungeon)` fills the cheap fields
  first and calls `ShouldEvaluateScores`: when `Diagnostics/DetailedLogs` is off and a cheap gate
  fails, it returns without resolving the method or calling `Evaluate`, leaving `PlayerStronger`
  false; otherwise it resolves the current method with `ScoringConfig.ResolveCurrentMethod()` and
  calls `Evaluate`. With `DetailedLogs` on the full evaluation always runs because the diagnostic
  line shows the scores. Each method calls the same `GearScore`/`GearRules` or
  `ArmorBiomeScore`/`ArmorBiomeRules` helpers as before.
  Retaliation is unchanged and automatically applies to the chosen method; the Crown of Valheim
  exception disables both methods and retaliation for that player.
- Config: `Awake` binds `Enabled`, `ExcludeBosses` and `ExcludeDungeons` directly in `General`, then
  delegates to `DiagnosticConfig.Bind`, `ScoringConfig.Bind` and `CommandConfig`.
  `ScoreFormulaConfig` binds `ScoreFormula` (moved from `General` to `Scoring`) and
  `TakeLegacyFormula` reads and removes the old `General/ScoreFormula` only when the raw config file
  contains it, through `LegacyConfigMigration.TryTake`. `ScoreFormulaConfig.Description` is short
  for ConfigurationManager: an intro line, `Placeholders:` and one placeholder per line (`{armor}`,
  `{weapon}`, `{health}`, `{stamina}`, `{eitr}` for `ScoreFormula`; `{armor}`, `{weapon}`,
  `{level}`, `{health}` for `EnemyScoreFormula`). `EnemyScoreFormula` is bound in `Scoring` with its
  default formula and its description states that it cannot be empty. The operator/function support,
  decimal point rule, result clamping and invalid-formula fallback are documented in README instead
  of the config description. `ScoringConfig` binds `ScoreMethod` in `Scoring` and delegates the
  method options; `ArmorBiomeConfig` binds `ArmorBiomeMargin` (default 2) with `ConfigDescription`
  and `AcceptableValueRange<int>(0, 10)` for the slider. The profile dev config migrated on hot
  reload: `[General]` has `Enabled`, `ExcludeBosses` and `ExcludeDungeons`; `[Scoring]` has
  `ScoreFormula = ({armor} + {weapon}) * (1 + 0.5 * ({level} - 1))`, `ScoreMethod = ArmorBiome` and
  `ArmorBiomeMargin` within 0 to 10; `[Biomes]` keeps `BiomeOrder` and `AcceptedBiomes`. The
  load/reload log lines include `ScoreMethod`, `ScoreFormula` and `ArmorBiomeMargin` between
  `ExcludeBosses` and `BiomeOrder`.

## Detailed log diagnostics

- Log categories use distinct prefixes: `WeakEnemiesIgnoreYou diagnostic: ` for decision diagnostics
  (`Diagnostics/DetailedLogs`) and `WeakEnemiesIgnoreYou armor: ` for equipped armor ingredient
  details (`Diagnostics/ArmorIngredientLogs`). Future log families should use their own
  `WeakEnemiesIgnoreYou <category>: ` prefix, with a separate `Diagnostics` option when the family
  is optional.
- `Diagnostics/DetailedLogs` (false by default) is an optional in-game diagnostic for tuning
  `BiomeOrder` and `ArmorBiomeMargin`. It is bound by `DiagnosticConfig.Bind` in its own
  `Diagnostics` section and included as `DetailedLogs=<value>` in the load and reload log lines.
- `Diagnostics/ArmorIngredientLogs` (false by default, independent of `DetailedLogs`) is an optional
  diagnostic to verify dynamic ingredient resolution. `ArmorBiomeConfig.BindDiagnostics` binds it
  and `ArmorBiomeConfig.IsArmorLogsEnabled` reads it.
  `ArmorBiomeScore.LogArmorDetailsIfEnabled(Character)` is called for `Player.m_localPlayer` by the
  pending refresh in plugin `Update` after an armor change, a config reload or setting change, the
  local player spawn, a biome order change or plugin startup, and by `GetPlayerBiome` for
  calculated players. `Update` only reads the pending flag each frame
  (`ConsumeLocalArmorRefresh`); it does not check the log option or the armor state while the flag
  is false. The one-argument entry point returns at once when the option is false/absent. When it
  is enabled, it returns without reading the armor result while the `ArmorLogState` generation, the
  local `_localArmorVersion` and the `ActiveOrder` array reference are unchanged; an armor change,
  a biome order change, a config reload or enabling the option triggers the log check. Otherwise it uses the cached `PlayerArmorResult` and
  formats one line per equipped piece with `ArmorBiomeDiagnosticRules.FormatArmorPiece` and one
  summary line with `ArmorBiomeDiagnosticRules.FormatArmorSummary`, both using the
  `WeakEnemiesIgnoreYou armor: ` prefix (`ArmorBiomeDiagnosticRules.Prefix`). The piece line is
  `<player> piece=<piece> biome=<biome> ingredients=[<ingredient>=<biome>, ...].`; the summary line
  is `<player> armor biome=<biome> rank=<rank> pieces=[<piece>=<biome>, ...].`; missing names or
  biomes print `none`. It keeps per-`Player` `Signature`, `Generation`, `ArmorVersion` and `Order` in
  `ArmorLogStates` (`ConditionalWeakTable<Player, ArmorLogState>`); a line set is written only when
  its signature differs from the last one for that player, and enabling the option increments the
  generation so the current state is logged again after a disable/enable cycle. The helper only
  reads cached state, formats lines and calls `Log.LogInfo`; it never changes targeting or the
  decision.
- `ArmorBiomeChangeMessage` (bool, default true), `ArmorBiomePauseMessage` (bool, default true),
  `ArmorBiomeLocalizedNames` (string, default `Localized`, choices `BiomeOrder`, `English` and
  `Localized` through `AcceptableValueList<string>(ArmorBiomeNameRules.ModeNames)`),
  `ArmorBiomeNonAggressiveMessage` (default `Non-aggressive biomes: {biomes}`) and
  `ArmorBiomeAggressiveMessage` (default `Aggressive biomes: {biomes}`) are bound as string
  templates; `GetNonAggressiveMessage`/`GetAggressiveMessage` return the configured values with
  those defaults when absent. `ArmorBiomePauseMessageX` (default 20), `ArmorBiomePauseMessageY`
  (default 120) and `ArmorBiomePauseMessageFontSize` (default 18, with
  `AcceptableValueRange<int>(8, 48)` so ConfigurationManager shows an 8 to 48 slider and BepInEx
  clamps out-of-range values) and `ArmorBiomePauseMessageWidth` (default 1200, with
  `AcceptableValueRange<int>(100, 4000)` so ConfigurationManager shows a 100 to 4000 slider and
  BepInEx clamps out-of-range values) are bound by `ArmorBiomeConfig.Bind` in `[Scoring]`.
  `RemoveLegacyPauseMessageLineLength` runs before those bindings and calls
  `LegacyConfigMigration.RemoveIfExists`, which scans the raw config file, binds and removes the
  short-lived `ArmorBiomePauseMessageLineLength` key in `[Scoring]` only when it exists, and saves
  only then. `TakeLegacyBiomeOrder` reads the legacy `General/BiomeOrder` only when present and
  delegates all conditional removals and the single save to
  `LegacyConfigMigration.RemoveEntriesIfExist`. `TakeLegacyArmorMessage(ConfigFile)` runs before
  those bindings and calls `LegacyConfigMigration.TryTake`: it scans the raw config file, binds the
  old `ArmorBiomeMessage` key in `[Scoring]` with default true only when it exists, reads its value,
  removes it and saves the config. A missing legacy key is never bound and the file is left
  untouched. `Bind` binds both new message options with default true and, when the legacy value
  differs from true, assigns that value to both new entries and saves, so a user who hid the old
  message keeps both new messages hidden after the upgrade. Both new entries are echoed in the
  load/reload log fields. `IsChangeMessageEnabled` reads `ArmorBiomeChangeMessage`,
  `IsPauseMessageEnabled` reads `ArmorBiomePauseMessage`, `GetBiomeNamesMode` reads
  `ArmorBiomeLocalizedNames` and normalizes it through `ArmorBiomeNameRules.NormalizeMode`
  (case-insensitive modes, legacy boolean true -> `Localized` and false -> `BiomeOrder`, missing or
  unknown values -> `Localized`), and `GetPauseMessageX`/`GetPauseMessageY` return the coordinates
  with the defaults when absent; `GetPauseMessageFontSize` returns the font size with the default 18
  when absent and `GetPauseMessageWidth` returns the width with the default 1200 when absent.
  `MigrateLocalizedNames` runs after the binding, detects legacy booleans with
  `ArmorBiomeNameRules.IsLegacyBoolean`, replaces them by `Localized` or `BiomeOrder` and calls
  `ConfigFile.Save`. The descriptions document the on-screen messages, equipped armor changes, pause
  menu, coordinates, font size pixels and slider range, width in pixels and its slider range, the
  three biome name modes (`BiomeOrder`, `English`, `Localized`), current game language, biome
  groups, ArmorBiome/active condition, screen pixels, the left/top edges and the game-language biome
  names (with canonical fallback and canonical names kept for `BiomeOrder`, scoring, logs and the
  `biomes` command). The pure `ArmorBiomeMessageRules.FormatBiomeMessage(playerRank, margin, order)`
  calls `ArmorBiomeRules.PartitionBiomes` and returns two lines joined by `\n`:
  `Non-aggressive biomes: <list>` and `Aggressive biomes: <list>`, with `none` for empty lists, null
  entries or a null order. Its four-argument overload accepts `Func<string, string> localizeBiome`:
  the partition still uses the canonical `order` names, then each displayed biome name is mapped
  through `localizeBiome`; a null delegate, null result, empty result or blank result falls back to
  the canonical name. The six-argument overload also takes non-aggressive and aggressive text
  templates; `FormatMessageLine` replaces every `{biomes}` placeholder with the formatted list, uses
  the default template when the configured template is null, empty or blank, and shows a template
  without the placeholder as configured. The default templates are `Non-aggressive biomes: {biomes}`
  and `Aggressive biomes: {biomes}`; the descriptions document the two lines, `{biomes}` and the
  defaults. `BiomeCatalog` (loaded from `assembly_guiutils.dll`) adds
  `GetLocalizedBiomeName(string)`: it returns the trimmed name unchanged when blank, reads
  `Localization.instance`, builds `$biome_<lowercase name>` (for example `$biome_blackforest`,
  matching the key built by `Minimap.OnLanguageChange`), calls `Localization.Localize(string)` and
  returns the original name when the localization instance is null, the call throws, the result is
  blank, the result equals the key, or the result is the missing-key form `[biome_<name>]` from
  `Localization.Translate`. `ArmorBiomeNameRules` exposes the mode constants (`BiomeOrder`,
  `English`, `Localized`, default `Localized`), `ModeNames`, `NormalizeMode` and `IsLegacyBoolean`.
  `BiomeCatalog` also adds `GetEnglishBiomeName(string)`: it builds `biome_<lowercase name>`, reads
  a cached dictionary built once by `GetEnglishBiomeNames` from
  `Resources.Load<TextAsset>("localization")` (the English column of `biome_` rows parsed by
  `ParseEnglishBiomeNames`, `FindEnglishColumn` and `AddEnglishBiomeName`) and returns the original
  name when the asset is unavailable or the biome has no English row.
  `ArmorBiomeScore.IsArmorMethodActive(Player)` returns true only when `ScoringConfig.Method`
  matches `ArmorBiome` via `ScoringMethodRules.NameMatches` and `EnemyFear.IsActiveFor(player)` is
  true (`Enabled=true` and no Crown). `IsChangeMessageActive(Player)` requires
  `IsChangeMessageEnabled` and `IsArmorMethodActive`; `IsPauseMessageActive(Player)` requires
  `IsPauseMessageEnabled` and `IsArmorMethodActive`. `FormatBiomeMessage(PlayerArmorResult)` reads
  `ArmorBiomeConfig.ActiveOrder`, `BiomeRules.GetRank` and `GetMargin`, selects
  `BiomeCatalog.GetEnglishBiomeName` for mode `English`, null for mode `BiomeOrder` and
  `BiomeCatalog.GetLocalizedBiomeName` for mode `Localized` (from
  `ArmorBiomeConfig.GetBiomeNamesMode()`), reads the two message text templates through
  `GetNonAggressiveMessage`/`GetAggressiveMessage`, and calls the six-argument
  `ArmorBiomeMessageRules.FormatBiomeMessage`. `ShowArmorMessageIfEnabled(Character)` is called by
  the pending refresh in `Plugin.Update` only after `ArmorBiomeScore.RequestLocalArmorRefresh()`
  marked an event: an armor equip or unequip (`NotifyLocalArmorChanged`), a config reload or
  setting change (`Config.ConfigReloaded`, `Config.SettingChanged` and the reload block in
  `Update`),   a local player spawn (`Player.SetLocalPlayer` postfix), a biome order change after the
  15 s biome catalog poll or plugin startup (`Awake`). `Update` only reads
  `ConsumeLocalArmorRefresh()` each frame and does not check activation or settings while it is
  false. It returns unless the character is the local player, resets and returns when
  `IsChangeMessageActive(player)` is false, requests the pending refresh again and returns when
  `MessageHud.instance` is null (so the event retries on the next Update instead of being dropped),
  and increments a generation when becoming active so the current state is shown once after
  enabling. It keeps per-player `Signature`, `Generation`, `ArmorVersion` and `SettingsSignature` in
  `ArmorMessageStates`
  (`ConditionalWeakTable<Player, ArmorMessageState>`). On an event, the check compares the
  generation, the local `_localArmorVersion` (incremented by `NotifyLocalArmorChanged` after an
  armor equip or unequip) and the cached `ArmorBiomeConfig.GetChangeMessageSignature()` reference,
  and returns before calling `GetPlayerArmorResult` when all three are unchanged. Only an armor
  change, an activation transition or a message setting change reads the cached
  `GetPlayerArmorResult`, builds
  a signature from the final biome, sorted piece names and biomes, and `GetChangeMessageSignature()`
  (margin, biome name mode, both templates and active `BiomeOrder`) through pure
  `ArmorBiomeMessageRules.GetArmorMessageSignature` (`GetArmorSignature`), skips equal
  generation/signature states, formats via `FormatBiomeMessage` and shows it again when an armor or
  message setting changes through
  `MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft, message, 0, null, false, false)`.
  `GetActiveBiomeMessage(Character)` returns null unless the character is the local player and
  `IsPauseMessageActive(player)` is true, otherwise returns
  `FormatBiomeMessage(GetPlayerArmorResult(player))`. `RefreshPauseMessage(Character)` calls it during
  the pending refresh and stores the result in `_pauseBiomeMessage`; `GetCachedBiomeMessage(Character)`
  returns that cached string for the local player only. `Plugin.OnGUI()` reads the cached string and
  draws it with `GUI.Label` on `EventType.Repaint` while `Player.m_localPlayer` exists and static
  `Menu.IsActive()` is true, without checking pause activation, reading the armor result or
  formatting the message on each repaint. It places it at `GetPauseMessageX()`/`GetPauseMessageY()` with width
  `GetPauseMessageWidth()` (default 1200 pixels, `AcceptableValueRange<int>(100, 4000)`) and height
  extending to the bottom screen edge, using a white `wordWrap = true` style whose font size comes
  from `GetPauseMessageFontSize()` (default 18) and is assigned on every repaint so live font size
  and width changes apply; because it is immediate-mode IMGUI, nothing is drawn after the pause menu
  closes. The painted pause message, live coordinate changes, live font size changes and width
  changes were not observed live in the game, only verified by metadata/IL tests. The localized
  biome names in the messages were not observed live either; their option, formatter and
  `Localization` adapter are covered by pure tests and metadata/IL tests. None of these paths
  changes targeting. `ArmorBiomeMethod.FormatLogFields` includes `ArmorBiomeChangeMessage=<value>`,
  `ArmorBiomePauseMessage=<value>` and `ArmorBiomeLocalizedNames=<value>`.
- `FearRules` exposes pure `Decision` (`Vanilla`, `Fear`, `Retaliation`), `GetDecision(in Input)`
  and `GetReason(in Input)` derived from the same gates as `ShouldFear`/`IsFeared` (unchanged).
  Reasons, checked in order: `mod disabled`, `Crown of Valheim equipped`, `dead enemy`,
  `tamed enemy`, `target is not a player`, `dead player`, `boss excluded`, `dungeon excluded`,
  `not hostile to player`, `unknown armor biome`, `unknown enemy origin biome`,
  `armor margin not reached`, `player score not higher`, then
  `targets attacker while player is stronger` for an active retaliation and `player is stronger` for
  fear. `GetDecision` reports `Retaliation` only when `ShouldFear` is true and `IsRetaliating` is
  set; a weaker retaliating enemy stays vanilla aggressive with the score or margin reason.
- `ArmorBiomeScore.GetPlayerBiome(Character)` and `GetEnemyBiome(MonsterAI)` expose the cached biome
  names used for rank lookup. `EnemyFear.LogDiagnosticIfEnabled(ai, self, player, in input)` builds
  the method-agnostic `DiagnosticRules.Context` with both biome names and ranks computed with
  `BiomeRules.GetRank(ArmorBiomeConfig.ActiveOrder, biome)`, the margin from
  `ArmorBiomeConfig.GetMargin()`, `FearRules.GetDecision` and `FearRules.GetReason`, then asks
  `ScoringConfig.ResolveCurrentMethod()` for `GetDiagnosticScores` (ScoreFormula player and enemy
  scores; 0 for ArmorBiome) and formats a line only when the cached state changed. The ranks and
  margin are always filled the same way so the line shows where the player armor and enemy origin
  sit in the order.
- `DiagnosticRules` holds the shared `Prefix` and formatting helpers (`FormatDecision`,
  `FormatEnemyBiome`, `FormatPlayerBiome`, `FormatReason`, `FormatScore`) plus `Context`.
  `ScoreFormulaDiagnosticRules.Format(in Context, playerScore, enemyScore)` and
  `ArmorBiomeDiagnosticRules.Format(in Context)` are pure and produce
  `WeakEnemiesIgnoreYou diagnostic: <player> armor biome=<biome> rank=<rank> vs <enemy> origin=<biome> rank=<rank> margin=<margin> method=<method> decision=<fear|retaliation|vanilla aggressive> reason=<reason>.`
  `ScoreFormulaDiagnosticRules` inserts ` score=<playerScore>` after the player rank and
  ` score=<enemyScore>` after the enemy rank (`0.##`, invariant culture). Missing player biome is
  `none`, missing enemy origin is `Unknown`, and unknown ranks print `-1`.
- `EnemyFear.IsFeared` calls `ReadInput` (gate, dungeon state and `BuildInput`), then
  `LogDiagnosticIfEnabled(ai, self, player, in input)`, then `FearRules.IsFeared`; the diagnostic
  helper returns at once when `DiagnosticConfig.DetailedLogs` is false/absent, only calls the biome
  getters, rank lookup, `FearRules.GetDecision/GetReason`, `IScoringMethod.GetDiagnosticScores`,
  `IScoringMethod.FormatDiagnostic` and `Log.LogInfo`, and never calls `EnsureTarget`,
  `ClearTarget`, `CalmDown` or sets targeting fields. It keeps a per-`(MonsterAI, Player)` cached
  `Generation` and snapshot of every displayed value (`Method`, `EnemyName`, `PlayerName`,
  `PlayerBiome`, `EnemyBiome`, `PlayerRank`, `EnemyRank`, `Margin`, `Decision`, `Reason`,
  `PlayerScore`, `EnemyScore`) in a nested `ConditionalWeakTable`; when the generation, scoring
  method identity, names and all displayed values match, it returns
  before building the `DiagnosticRules.Context` and formatting the line, so unchanged state
  allocates nothing. A line is written only when a displayed value changed. Enabling the option
  increments a generation so the current state is logged again after a disable/enable cycle.

## Console command

- One native Valheim console command is registered in the static `Terminal.commands` dictionary
  (`Dictionary<string, Terminal.ConsoleCommand>`) through
  `new Terminal.ConsoleCommand(name, description, action, false, false, false, false, false, false, null, false, false, false)`.
  The `Terminal.ConsoleCommand` constructor lowercases the name and inserts itself into
  `Terminal.commands`; `Terminal.TryRunCommand` lowercases the typed command and calls
  `ConsoleCommand.RunAction`. The command uses the native console rather than Jotunn's
  CommandManager so its name can come from config. It uses `IsCheat=false`, so it works without
  developer commands. `ConsoleCommands` is in `ConsoleCommands.cs`.
- Vanilla `Terminal.TryRunCommand` matches typed command names without regard to case because it
  lowercases the first token before the `Terminal.commands` lookup. With JereKuusela's Server
  Devcommands installed (as in the dev profile), its Harmony prefix
  `ServerDevcommands.TryRunCommand.Prefix` replaces that lookup: `RunCommand` calls
  `Terminal.commands.TryGetValue` with the raw first token, without lowercasing, and prints
  `Unknown command '<token>'. Type 'help' to see a list of valid commands` when the token is not
  the exact lower-case key (in practice, when it has any uppercase letter; this affects every
  command, for example `Pos`). The mod's registration stays
  lower-case and `CommandRules.GetSubcommand` still lowercases the subcommand, so
  `weakenemiesignoreyou Scores` works; the README and the `CommandName` description tell users to
  type the command name in lowercase when a mod replaces the console command handling.
- `[Commands] CommandName` (default `WeakEnemiesIgnoreYou`) is bound in `Awake` and logged in the
  load/reload lines. `TakeLegacyCommands` calls `CommandConfig.RemoveLegacyEntries`, which calls
  `LegacyConfigMigration.RemoveEntriesIfExist` to bind, remove and save the old separate
  `ArmorInfoCommand` and `ArmorIngredientsCommand` entries only when they exist in the raw config
  file, before `CommandConfig.BindCommandName` binds `CommandName` in the `Commands` section; an
  existing `CommandName` value is kept and a missing one gets the default.
  `ConsoleCommands.Refresh()` runs in `Awake` and after `Config.Reload()` in `Update`; it sets
  `_commandDisplayName` with `CommandRules.GetDisplayCommandName` and calls `ApplyCommand`.
  `CommandRules.TryNormalizeCommandName` trims and lowercases the name, treats an empty value as
  disabled (returns true with a null name), and rejects names containing whitespace with a warning
  (`Invalid CommandName value ... command names must be one word without spaces.`). `ApplyCommand`
  calls `CommandRules.ResolveRegistration` (Invalid, Unchanged, Disabled or Register): an empty name
  unregisters and disables the command, an invalid or unchanged name does not register, and a new
  normalized name unregisters the old instance before registering. Before registering,
  `ApplyCommand` checks `Terminal.commands.ContainsKey` so it never overwrites another mod or
  vanilla command; a collision logs
  `Console command '<name>' already exists; CommandName is not registered.` A successful
  registration logs `Registered console command '<name>' (CommandName).` `OnDestroy` calls
  `ConsoleCommands.UnregisterAll()` so a hot reload removes only the mod's own command instance
  (`TryGetValue` + reference equality) before Script Engine recreates the plugin.
- The subcommands are fixed lower-case tokens read by `CommandRules.GetSubcommand(args)` from
  `Terminal.ConsoleEventArgs.Args[1]` (the first token is the main command).
  `CommandRules.ResolveCommand` returns the `CommandAction` and normalized token: no subcommand,
  blank token or `help` -> Help; `armorinfo` -> ArmorInfo; `armoringredients` -> ArmorIngredients;
  `biomes` -> Biomes; `scorevalues` -> ScoreValues; `scores` -> Scores; anything else -> Unknown.
  Matching is case-insensitive and extra arguments after the subcommand are ignored.
  `ConsoleCommands.OnCommand` dispatches Help -> `PrintHelp`; ArmorInfo ->
  `PrintArmorReport(false)`; ArmorIngredients -> `PrintArmorReport(true)`; Biomes ->
  `PrintBiomeAggression`; ScoreValues -> `PrintScoreValues`; Scores -> `PrintScores`; Unknown ->
  prints `CommandRules.FormatUnknownSubcommandOutput` (the unknown error line followed by the help).
  `CommandRules.FormatHelp` returns lines prefixed with `WeakEnemiesIgnoreYou armor: ` using the
  configured display name (trimmed, or `WeakEnemiesIgnoreYou` when empty):
  `<command> subcommands=[help, armorinfo, armoringredients, biomes, scorevalues, scores].`,
  `<command> help - Shows this help.`,
  `<command> armorinfo - Shows the final armor biome, rank, ScoreMethod, ArmorBiomeMargin and each equipped armor piece biome and rank.`,
  `<command> armoringredients - Shows the same summary plus each equipped armor piece recipe ingredients and retained biome.`,
  `<command> biomes - Shows the biomes where enemies are not aggressive and the biomes where enemies are aggressive; requires ScoreMethod ArmorBiome.`
  and
  `<command> scorevalues - Shows the ScoreFormula placeholder values of the local player: armor, weapon, health, stamina and eitr.`
  and
  `<command> scores - Shows the ScoreFormula score of the local player and the EnemyScoreFormula score of each nearby enemy; requires ScoreMethod ScoreFormula.`
  The unknown line is `Unknown subcommand '<name>'. Use <command> help.`
- `CommandRules.FormatArmorInfo` and `FormatArmorIngredients` are pure and return lines prefixed
  with `WeakEnemiesIgnoreYou armor: `. The header line is
  `<player> method=<method> margin=<margin> armor biome=<biome> rank=<rank>.`; the per-piece line
  for the summary command is `<player> piece=<piece> biome=<biome> rank=<rank>.` and for the
  ingredients command adds ` ingredients=[<ingredient>=<biome>, ...]`. Ranks come from
  `BiomeRules.GetRank` on `ArmorBiomeConfig.ActiveOrder` (zero-based; unknown/missing biome prints
  `none` and `rank=-1`). Missing pieces print only the header; no local player prints
  `WeakEnemiesIgnoreYou armor: no local player.`
- `CommandRules.FormatBiomeAggression(playerName, scoreMethod, margin, armorBiome, order)` is pure
  and returns the same armor header, then `<player> non-aggressive biomes=[<biome>, ...].` and
  `<player> aggressive biomes=[<biome>, ...].` (prefixed with `WeakEnemiesIgnoreYou armor: `). It
  walks `order` from lowest rank `0` and calls `ArmorBiomeRules.IsStronger` with the equipped armor
  rank from `BiomeRules.GetRank(order, armorBiome)`; each biome is `not aggressive` when stronger
  and `aggressive` otherwise. For Swamp rank 2 and margin 1, Meadows and BlackForest are
  non-aggressive and Swamp and higher are aggressive; for margin 2, only Meadows is non-aggressive.
  Unknown armor biome (rank -1) lists every biome as aggressive; a null order prints empty lists.
  `CommandRules.FormatArmorBiomeRequired(scoreMethod)` returns
  `ScoreMethod=<method> is not ArmorBiome; ScoreMethod=ArmorBiome must be selected to list non-aggressive and aggressive biomes.`
  (missing method prints `none`).
- `ConsoleCommands.PrintBiomeAggression` reads `ScoringConfig.Method` first and checks
  `ScoringMethodRules.NameMatches(scoreMethod, ScoringMethodRules.ArmorBiomeMethod)`; when false it
  prints `CommandRules.FormatArmorBiomeRequired` and stops before checking the player. When the
  method is ArmorBiome it reads `Player.m_localPlayer` (`FormatNoPlayer` when missing), calls
  `ArmorBiomeScore.GetPlayerArmorReport(player, true)`, reads `ArmorBiomeConfig.GetMargin()` and
  `ArmorBiomeConfig.ActiveOrder`, formats `CommandRules.FormatBiomeAggression` and prints each line.
  `PrintArmorReport` reads `Player.m_localPlayer`, calls
  `ArmorBiomeScore.GetPlayerArmorReport(player, true)` to force a fresh equipment calculation with
  a rebuilt ingredient index, reads
  `ScoringConfig.Method`, `ArmorBiomeConfig.GetMargin()` and `ArmorBiomeConfig.ActiveOrder`, formats
  the lines with `CommandRules` and writes each line with `Console.instance.Print` and
  `Log.LogInfo`. The handlers only read equipment/config state, print lines and log; they never
  change targeting.
- `CommandRules.FormatScoreValues(playerName, armor, weaponDamage, health, stamina, eitr)` is pure
  and returns one line
  `<player> armor=<armor> weapon=<weapon> health=<health> stamina=<stamina> eitr=<eitr>.` (prefixed
  with `WeakEnemiesIgnoreYou armor: `, values formatted with `DiagnosticRules.FormatScore`, missing
  player name prints `none`). `ConsoleCommands.PrintScoreValues` reads `Player.m_localPlayer`
  (`FormatNoPlayer` when missing), calls `GearScore.GetScoreInputs(player)` and prints the line.
  `GearScore.GetScoreInputs(Character)` returns the clamped `GearScore.ScoreInputs` (armor, weapon
  damage, health, stamina and Eitr at least 0) built by the private `CollectInputs` that
  `GearScore.Compute` also uses; it does not change scores or targeting. `CollectInputs` reads
  `Inventory.GetAllItems()` once (the internal `m_inventory` list, no allocation) and iterates it:
  for players it takes armor from `m_equipped` items through `AccumulateArmor` and weapon damage
  from the equipped weapon (`IsWeapon`); when no weapon is equipped, it accumulates the best
  non-equipped weapon with `m_gridPos.y == 0` (the hotbar row, slots 1 to 8) in the same pass, so
  `Inventory.GetEquippedItems()` and `Inventory.GetHotbar()` (temporary lists and LINQ) are not
  called. It reads the totals with `Character.GetMaxHealth()`,
  `Character.GetMaxStamina()` and `Character.GetMaxEitr()`. Remote players have no replicated
  hotbar, so `ComputeFromZdo` still reads the equipped right/left hand hashes; health is replicated
  in the ZDO (`maxHealth`), but stamina and Eitr are local only and read 0 on the host for a remote
  player.
- `CommandRules.FormatScores(playerName, playerScore, enemies)` is pure and returns one line
  `<player> score=<score>.` then one line per `CommandRules.EnemyScoreEntry` (`Name`, `Level`,
  `Score`, `Distance`): `<player> enemy=<enemy> level=<level> score=<score> distance=<distance>.`
  (prefixed with `WeakEnemiesIgnoreYou armor: `, values formatted with
  `DiagnosticRules.FormatScore`, missing names print `none`).
  `CommandRules.FormatScoreFormulaRequired(scoreMethod)` returns
  `ScoreMethod=<method> is not ScoreFormula; ScoreMethod=ScoreFormula must be selected to show formula scores.`
  `ConsoleCommands.PrintScores` reads `ScoringConfig.Method` and checks
  `ScoringMethodRules.NameMatches(scoreMethod, ScoringMethodRules.ScoreFormulaMethod)`; when false
  it prints the requirement and stops before checking the player. Otherwise it reads
  `Player.m_localPlayer` (`FormatNoPlayer` when missing), gets `GearScore.Get(player)`, walks
  `Character.GetAllCharacters()` and keeps living non-tamed non-player characters hostile to the
  player (`BaseAI.IsEnemy(character, player)`) within `CommandRules.NearbyEnemyRadius` (30 m), calls
  `character.GetLevel()` and `GearScore.Get(character)` for each, sorts by distance and prints
  `FormatScores`. It only reads state and prints; it never changes targeting.
- `ArmorBiomeScore.GetPlayerArmorReport(Player player, bool forceRefresh)` returns the internal
  `PlayerArmorResult` (final biome and sorted piece entries); `forceRefresh=true` calls
  `RequestIndexRebuild()` for a new source discovery, recomputes with `ComputePlayerBiome` and
  stores the result in the scoring cache immediately so the command shows the current equipment
  and sources; `forceRefresh=false` reuses `GetPlayerArmorResult`. A null player returns an empty
  result.

## Score formula

- `FormulaRules` owns the scoring formula roles, normalization, compile validation, clamping and
  runtime fallback. Formulas are parsed and evaluated natively in C#; the mod has no NCalc
  dependency, no dependency resolver and no embedded dependency resources. The default formula is
  stored in `FormulaRules.DefaultFormula`.
- `FormulaParser` (`FormulaParser.cs`) is a dedicated recursive-descent parser that turns
  normalized formula text into an immutable `FormulaExpression` tree (`FormulaExpression.cs`). It
  knows only the formula grammar: decimal numbers (with optional exponent), `+ - * / %`, unary
  `-`, parentheses, `{placeholder}` names bound to parameter indexes and calls to the functions
  registered in `FormulaFunctions`. It does not know roles, defaults, clamping or
  fallback. `FormulaRules.ParameterNames` fixes the parameter array order (`armor`, `weapon`,
  `level`, `health`, `stamina`, `eitr`); the parser binds `{name}` to that index. Unknown bare
  identifiers fail as unknown placeholders; unknown function names fail compile-time validation.
- `FormulaFunctions` (`FormulaFunctions.cs`) is the case-sensitive table of accepted math
  functions with exact argument counts, all evaluated in double precision with `System.Math`:
  unary `Abs`, `Acos`, `Asin`, `Atan`, `Ceiling`, `Cos`, `Exp`, `Floor`, `Ln`, `Log10`, `Sign`,
  `Sin`, `Sqrt`, `Tan`, `Truncate`; binary `Atan2`, `IEEERemainder`, `Log(value, base)`, `Pow`,
  `Round(value, digits)`, `Max`, `Min`. `Round` uses `Convert.ToInt32` for the digit count and
  `MidpointRounding.ToEven`, matching the previous NCalc defaults. `%` has the same precedence as
  `*` and `/`. Other NCalc features (comparisons, logical, bitwise and shift operators, ternary
  `?:`, `if`/`in`, string functions) are not part of the formula language and fail as syntax errors
  (`{armor} > 1` reports `Unexpected character '>' ...`).
- `FormulaRules.TryNormalize` still runs before parsing: it trims and lowercases placeholder names,
  rejects unknown or disallowed placeholders, converts `×` to `*`, `÷` to `/`, `−`/`–` to `-`,
  non-breaking spaces to spaces and decimal commas between two digits to `.` outside function
  argument parentheses; commas inside a function call separate arguments.
- `FormulaRules.Formula` stores the parsed `FormulaExpression` in `_expression` and an int
  `_fastPath` (plus the internal `UsesFastPath` property). `Compile` sets the fast path when the
  normalized text equals the role default (`DefaultFormula` or `DefaultEnemyFormula`), and
  `EvaluateNumber` then computes the same clamped sum or `({armor} + {health}) * 7` in double
  precision with the same finite, float and negative clamping rules, without building the
  parameter array or walking the expression tree. Custom formulas clamp inputs to armor, weapon,
  health, stamina and Eitr >= 0 and level >= 1, build the six-entry `double[]` parameter array in
  `ParameterNames` order and call `FormulaExpression.Evaluate`. Expression nodes are immutable and
  evaluation uses only locals, so no lock is needed. Results below 0 are clamped to 0; a
  non-finite or non-numeric result returns NaN. `EvaluateNumber` is the shared core of `Evaluate`
  and also reports whether the raw result is numeric; evaluation exceptions are caught and stored
  in `LastError`.
- `FormulaKind` (`Player`, `Enemy`) selects a private `Role` holding the error label (`ScoreFormula`
  or `EnemyScoreFormula`), the default text, the empty error, the placeholder list and the allowed
  placeholders; `GetLabel` and `GetDefaultFormula` expose the label and default text, and
  `Compile(FormulaKind, text, out formula, out error)` is the single compile entry point. Player
  formulas allow `{armor}`, `{weapon}`, `{health}`, `{stamina}` and `{eitr}`; `{level}` is rejected
  because players have no star level. Enemy formulas allow `{armor}`, `{weapon}`, `{level}` and
  `{health}`; `{stamina}` and `{eitr}` are rejected. `Formula.Evaluate` is the only evaluation
  method (6 arguments).
- `FormulaRules.EvaluateOrFallback(configured, fallback, ..., out bool configuredFailed)` evaluates
  the configured formula, sets `configuredFailed` when a non-null configured formula returns NaN,
  and then uses the role's default formula (`DefaultFormula` or `DefaultEnemyFormula`) when the
  configured formula is missing or returns NaN; it returns NaN when both fail.
  `FormulaSlot.Evaluate` uses it, and `GearScore.EvaluateScore` uses the slot and the 6-argument
  `GearRules.ComputeScore(armor, weaponDamage, level, health, stamina, eitr)` (the only
  `ComputeScore` overload) only as a last resort.
- `Compile` parses the normalized text with `FormulaParser.TryParse` and then evaluates a sample
  through `EvaluateNumber` with the `FormulaRules` constants `SampleArmor=3.5`, `SampleWeapon=5`,
  `SampleLevel=2`, `SampleHealth=100`, `SampleStamina=50` and `SampleEitr=25`, so valid divisions by
  `{health}`, `{stamina}` or `{eitr}` (for example `{armor} / {health}`) compile. A constant
  formula without placeholders that returns a non-finite result (`1 / 0`, `Pow(10, 50)`) is
  rejected with `must return a finite number (check division by zero or overflow).` A formula that
  is non-finite at the sample values (for example `{armor} / ({health} - 100)`) or with
  placeholders (`{armor} / ({weapon} - {weapon})`) compiles; it returns NaN at runtime when the
  inputs hit the non-finite point and `EvaluateOrFallback` uses the default formula. Evaluation
  exceptions are stored in `LastError` and reported by `Compile` as
  `<label> failed to evaluate. Details: <error>`. Invalid formulas log
  `Invalid ScoreFormula: <error> Falling back to the default formula.` or
  `Invalid EnemyScoreFormula: <error> Falling back to the default formula.` and use the role's
  default formula (`FormulaRules.DefaultFormula` or `FormulaRules.DefaultEnemyFormula`). A
  configured formula that returns NaN at runtime (for example `{armor} / ({health} - 100)` at health
  100, or `{armor} / ({weapon} - {weapon})` on every evaluation) uses the default formula;
  `FormulaSlot.Evaluate` sets `warnFallback` only for the first such result since its own text
  changed, and `GearScore.EvaluateScore` logs
  `<label> did not return a finite number at runtime. Falling back to the default formula.` once.
- `GearScore` keeps two pure `FormulaSlot` holders (`WeakEnemiesIgnoreYou.FormulaSlot`, defined in
  `FormulaSlot.cs` and linked into the tests: `PlayerFormula` with `FormulaKind.Player` and
  `EnemyFormula` with `FormulaKind.Enemy`), with labels and default texts from
  `FormulaRules.GetLabel` and `FormulaRules.GetDefaultFormula`: `FormulaRules.DefaultFormula`
  (`{armor} + {weapon} + {health} + {stamina} + {eitr}`, five placeholders) and
  `FormulaRules.DefaultEnemyFormula` (`({armor} + {health}) * 7`, two placeholders). Vanilla enemies
  inherit `Character.GetMaxStamina()`/`GetMaxEitr()`, which return 0, because only `Player`
  overrides them. Enemy formulas therefore reject `{stamina}` and `{eitr}` with the enemy
  placeholder list; player formulas reject `{level}` with the player placeholder list. An empty
  `EnemyScoreFormula` is invalid (`Formula cannot be empty for enemies.`).
  `FormulaSlot.Reload(text, out error)` returns false and leaves the slot unchanged when its own
  text did not change, so editing one role does not recompile it or reset the other role's warning
  flag; it compiles the role default lazily on first use, resets the runtime warning flag only on a
  text change and returns the compile error for an invalid text (`Configured` becomes null).
  `GearScore.ReloadFormula` calls `ReloadSlot` for both slots, logs the warning only for a changed
  invalid text and clears the cache only when a slot changed. `FormulaSlot.Evaluate` calls
  `FormulaRules.EvaluateOrFallback` and sets `warnFallback` once per text. `Compute` passes
  `character is not Player` to `EvaluateScore`; `ComputeFromZdo` (remote players) passes false. The
  `scores` command uses `GearScore.Get` and so shows the enemy score computed with
  `EnemyScoreFormula`.
- NCalc was removed: `DependencyResolver.cs`, the plugin static constructor, the
  `EmbedRuntimeDependencies` MSBuild target and the NCalc package references in both projects are
  gone; the mod DLL embeds no dependency resources and references no NCalc assembly. Script Engine
  loads plugins from memory with `Assembly.Load(byte[])`, so BepInEx's preloader `LocalResolve`
  does not search `BepInEx/scripts`; no runtime dependency resolution is needed now because the
  plugin only references BepInEx, Harmony, Jotunn and game assemblies. Each Debug build copies
  only `WeakEnemiesIgnoreYou.dll`, its PDB and MDB to `BepInEx/scripts/<plugin>`, removes other
  files from that folder left by older builds (warning if locked) and removes the obsolete
  `BepInEx/plugins/_manual_install/<plugin>` folder (warning if locked). The Release package
  contains only the single plugin DLL under `plugins`.
- The profile dev config has `[General]` with `Enabled = true`, `ExcludeBosses = true` and
  `ExcludeDungeons = true`; `[Scoring]` with
  `ScoreFormula = {armor} + {weapon} + {health} + {stamina} + {eitr}`,
  `EnemyScoreFormula = ({armor} + {health}) * 7`, `ScoreMethod = ArmorBiome`, `ArmorBiomeMargin`
  within 0 to 10, `ArmorBiomeChangeMessage = true`, `ArmorBiomePauseMessage = true`,
  `ArmorBiomeLocalizedNames = Localized` (migrated by a live load from the legacy boolean `true`),
  `ArmorBiomeNonAggressiveMessage = Non-aggressive biomes: {biomes}`,
  `ArmorBiomeAggressiveMessage = Aggressive biomes: {biomes}`,
  `ArmorBiomePauseMessageX = 20`/`ArmorBiomePauseMessageY = 120`,
  `ArmorBiomePauseMessageFontSize = 18` and `ArmorBiomePauseMessageWidth = 1200` (the short-lived
  `ArmorBiomePauseMessageLineLength` key was added by an earlier live load and removed by a later
  live load); the legacy `ArmorBiomeMessage` key was migrated to `ArmorBiomeChangeMessage` and
  `ArmorBiomePauseMessage` and removed by a live load; `[Biomes]` with the read-only
  `AcceptedBiomes` entry and a user-edited `BiomeOrder` (currently the default progression order
  without `Jungle`; the live hot reload moved the biome and scoring settings from `[General]` and
  removed the old keys); `[Diagnostics]` with `DetailedLogs = false` and
  `ArmorIngredientLogs = false`; and `[Commands]` `CommandName = WeakEnemiesIgnoreYou`: a live
  reload ran `TakeLegacyCommands` (`CommandConfig.RemoveLegacyEntries`) and
  `CommandConfig.BindCommandName`, removed the old `ArmorInfoCommand` and `ArmorIngredientsCommand`
  entries, and registered the console command. The tests also copy this profile config to a
  temporary file and run the migration helpers to verify the old entries are removed and
  `CommandName` is kept or defaults without modifying the live profile. The `BiomeOrder` description
  lists the live accepted names, and `Jungle` (BiomesJungle / BiomeManager) is in
  `AcceptedBiomes = AshLands, BlackForest, DeepNorth, Jungle, Meadows, Mistlands, Mountain, Ocean, Plains, Swamp`
  (no `All`/`Land`); the profile test checks that `BiomeOrder` parses as a valid order against
  `AcceptedBiomes`.
- Tests: 1040 passed with formula/ArmorBiome/Crown rules (fake recipes, conversions and equipped
  armor through the pure ArmorBiome path, dynamic ingredient index sources, conversions, recipe
  recursion, cycles, multi-biome lowest-biome selection, location fallbacks,
  `GetLowestBiome`/`GetHighestBiome`, margin semantics, `ScoringMethodRules` selection,
  `GearRules.GetFailureReason`/`ArmorBiomeRules.GetFailureReason`, HelmetCrownofValheim prefab
  matching and crown wearer fear gate), diagnostic rules (`FearRules.GetDecision`/`GetReason`,
  `ScoreFormulaDiagnosticRules.Format` and `ArmorBiomeDiagnosticRules.Format` for both methods and
  fallbacks, and `ArmorBiomeDiagnosticRules.FormatArmorPiece`/`FormatArmorSummary` with the separate
  armor category prefix, piece and summary lines and `none`/empty fallbacks), diagnostic config and
  IL checks (`DetailedLogs` and `ArmorIngredientLogs` in `Diagnostics` default false, `IsFeared`
  call order, helper reading the option and biome/rank/decision/format helpers, per-pair dedupe and
  no targeting writes, `ArmorBiomeScore.GetPlayerBiome`/`Update` calling `LogArmorDetailsIfEnabled`,
  the `ArmorIngredientLogs` gate, cached detailed armor results,
  `FormatArmorPiece`/`FormatArmorSummary`, per-player signature/generation dedupe and no targeting
  writes), console command rules (`TryNormalizeCommandName` trimming, lowercasing, empty disable and
  whitespace rejection; display name; `GetSubcommand` parsing; `ResolveCommand` dispatch with
  missing/blank/help -> Help, `armorinfo`, `armoringredients`, `biomes`, `scorevalues` and `scores`
  case-insensitive, unknown normalized and extra arguments ignored; `FormatHelp`, `FormatScores`,
  `FormatScoreFormulaRequired`, `FormatUnknownSubcommand`, `FormatUnknownSubcommandOutput`,
  `FormatArmorBiomeRequired`; `ResolveRegistration` empty disables, invalid rejected, unchanged
  no-op and normalized new name registered; `FormatArmorInfo`/`FormatArmorIngredients` headers,
  piece ranks, ingredient biomes, `none`/`-1` and no-player output; `FormatBiomeAggression` for
  Swamp rank 2 with margin 1 and 2, unknown armor biome (all aggressive) and null order;
  `ArmorBiomeRules.PartitionBiomes` and `ArmorBiomeMessageRules.FormatBiomeMessage` for margins 1
  and 2 with Swamp armor, unknown rank, null order and `none` lists for empty groups, game-language
  names applied after canonical ranking, and fallback for missing or blank translations), executable
  config migration tests using the profile's real BepInEx `ConfigFile` on temporary files and a copy
  of the profile config (old `ArmorInfoCommand` and `ArmorIngredientsCommand` removed, missing
  `CommandName` defaults to `WeakEnemiesIgnoreYou`, existing or empty `CommandName` retained, values
  persist after reload), console command IL/game surface checks (`Terminal.commands`,
  `Terminal.ConsoleCommand`, `Console.Print`, `[Commands]` `CommandName` bind through
  `CommandConfig.BindCommandName` with default `WeakEnemiesIgnoreYou`,
  `TakeLegacyCommands`/`CommandConfig.RemoveLegacyEntries` cleanup, `ConsoleCommands.Refresh`
  load/reload/unload wiring, `ApplyCommand` calling `ResolveRegistration`, collision guard,
  own-instance unregister, `OnCommand` calling `ResolveCommand` and `FormatUnknownSubcommandOutput`
  for dispatch including `help` and `PrintBiomeAggression`, `PrintBiomeAggression` checking
  `ScoringMethodRules.NameMatches`, printing `FormatArmorBiomeRequired` when the method is not
  ArmorBiome, reading the local player/armor report/settings and formatting through
  `FormatBiomeAggression`, `FormatHelp` and formatting calls, no targeting writes;
  `ArmorBiomeConfig` binding `ArmorBiomeChangeMessage` and `ArmorBiomePauseMessage` in `Scoring`
  with default `true` and their descriptions, `ArmorBiomeLocalizedNames` in `Scoring` with default
  `Localized`, `AcceptableValueList<string>` from `ArmorBiomeNameRules.ModeNames`, the mode
  constants and its description, `ArmorBiomeNonAggressiveMessage`/`ArmorBiomeAggressiveMessage` in
  `Scoring` with the default `{biomes}` templates and descriptions, and
  `GetNonAggressiveMessage`/`GetAggressiveMessage` reading those entries; `ArmorBiomeMessageRules`
  pure tests for default templates, custom templates replacing `{biomes}` (including repeated
  placeholders), template without placeholder and null/empty/blank fallback; `ArmorBiomeNameRules`
  pure tests for the default, choices, legacy boolean mapping, case-insensitive mode matching and
  unknown fallback; `MigrateLocalizedNames` calling `IsLegacyBoolean`/`NormalizeMode`, assigning the
  entry value and saving; `GetBiomeNamesMode` calling `NormalizeMode`; `TakeLegacyArmorMessage`
  reading/removing the old `ArmorBiomeMessage` in `Scoring` only when the raw config file contains
  it, `LegacyConfigMigration.HasEntry` scanning the raw config file and
  `TryTake`/`RemoveEntriesIfExist` leaving missing keys untouched without saving, and `Bind` copying
  a non-default legacy value to both new options; `ArmorBiomeConfig.IsChangeMessageEnabled`,
  `IsPauseMessageEnabled` and `GetBiomeNamesMode`; `ArmorBiomeScore.FormatBiomeMessage` selecting
  `BiomeCatalog.GetEnglishBiomeName` for English, null for BiomeOrder and
  `BiomeCatalog.GetLocalizedBiomeName` for Localized; `BiomeCatalog.GetEnglishBiomeName`,
  `GetEnglishBiomeNames`, `ParseEnglishBiomeNames`, `FindEnglishColumn` and `AddEnglishBiomeName`
  reading `Resources.Load<TextAsset>("localization")`, the English column and `biome_` rows with
  fallback; `BiomeCatalog.GetLocalizedBiomeName` using `Localization.instance`,
  `Localization.Localize` and the `$biome_` key with `[`/`]` missing-key fallback; the game
  `Localization` type in `assembly_guiutils.dll` (`get_instance` static, `Localize(string)`);
  `MessageHud` and `MessageType` game surface (`get_instance`, 6-parameter `ShowMessage`); pause
  coordinate entries `get_PauseMessageX`/`Y` and readers `GetPauseMessageX`/`Y`;
  `ArmorBiomeScore.IsChangeMessageActive`, `IsPauseMessageActive` and `IsArmorMethodActive` checking
  the matching message option, `ScoringConfig.Method`, `ScoringMethodRules.NameMatches` and
  `EnemyFear.IsActiveFor`; `ArmorBiomeScore.FormatBiomeMessage` using `BiomeRules.GetRank`,
  `ArmorBiomeConfig.GetMargin`/`ActiveOrder` and `ArmorBiomeMessageRules.FormatBiomeMessage`;
  `ShowArmorMessageIfEnabled` using local player, `IsChangeMessageActive`, cached
  `GetPlayerArmorResult`, player signatures in `ArmorMessageStates`, `FormatBiomeMessage`,
  `MessageHud.instance`/`ShowMessage` and the `MessageHud` retry request, with no targeting writes;
  `GetActiveBiomeMessage` using local player, `IsPauseMessageActive`, `GetPlayerArmorResult` and
  `FormatBiomeMessage`; `RefreshPauseMessage` calling `GetActiveBiomeMessage`; `GetCachedBiomeMessage`
  returning `_pauseBiomeMessage` without checking pause activation or the armor result;
  `Plugin.Update` consuming the pending refresh before calling the log, message and pause-message
  refresh; `Plugin.OnGUI` calling `Event.current`, `Menu.IsActive` (static), checking
  `Player.m_localPlayer`, reading `GetCachedBiomeMessage`,
  `GetPauseMessageX`/`Y`, `GetPauseMessageFontSize` and `GetPauseMessageWidth`, keeping automatic
  word wrap and calling `GUI.Label`, with no targeting writes; `RemoveLegacyPauseMessageLineLength`
  removing the short-lived `ArmorBiomePauseMessageLineLength` key only when it exists via
  `LegacyConfigMigration.RemoveIfExists`; `ArmorBiomeMethod.FormatLogFields` containing
  `ArmorBiomeChangeMessage=`, `ArmorBiomePauseMessage=` and `ArmorBiomeLocalizedNames=`), dungeon
  exclusion (`ExcludeDungeons` default true, dungeon and player-building enemies, both scoring
  methods, `EnemyFear.IsInDungeon` calling `Character.InInterior`, `Location.GetLocation` and
  reading `m_hasInterior`, the `ExcludeDungeons` config description, and `BuildInput` wiring),
  embedded dependency resolver, single-DLL layout/profile checks, BiomeManager custom biome catalog
  checks (shared list, `BiomeData`, `DisplayName`/`Id` fallback), origin biome log checks, biome
  order rules, biome and scoring config sections, the `ScoreMethod` default `ArmorBiome` in the
  `Awake` bind and both choices, the `ArmorBiomeMargin` 0 to 10 acceptable range and default 2, the
  short `ScoreFormula` description with one placeholder per line and without the README syntax
  details, pause message font size bind/getter/default 18/range 8 to 48, pause message width
  bind/getter/default 1200/range 100 to 4000, their descriptions and `OnGUI` style, width and
  automatic word wrap checks, legacy key removal, legacy migration checks, ArmorBiomeScore and
  CrownEquipment IL/game surface checks, and profile checks. The IL audit checks every behavioral
  `Enabled` read in the four fear and retaliation patch classes and `EnemyFear` is paired with a
  Crown guard (`IsActiveFor`, `HasUncrownedPlayer`, `CrownEquipment.IsEquipped` or `TargetWearsCrown`), and
  checks `FindEnemy` vanilla fallback, target drop, target-bound retaliation, attack logs,
  `LastHitTime`, absence of vanilla timer resets and of a fixed retaliation duration, `IsActiveFor`,
  `HasUncrownedPlayer` and `Inventory.GetEquippedItems` (`m_equipped` only). Dedicated
  prefix-only/old prefix+postfix equivalence checks cover canceled or zero damage (RPC guards and
  `ApplyDamage` `<= 0.1` return before `m_onDamaged`), multiple hostile attackers in one frame
  (non-player rejection, `SetTarget` null guard, idempotent `EnsureTarget`, latest player hit
  replacing as before), existing third-party targets, the dead/tamed/non-hostile enemy guard, lost
  or replaced targets re-feared by `FindEnemy`, and the absence of any later aggro write; production
  code is unchanged. The log load checks run once `LogOutput.log` is newer than the deployed plugin
  DLL and inspect the section after the latest `File WeakEnemiesIgnoreYou.dll changed.` marker.
  Deployed Debug DLL SHA256 (script copy):
  `7f8bd0a35f5e619bff839f062bb10fe3f7f1e767c151abb90a386c4964aef371`; this simplified review-fixes
  build was produced after the game closed and never loaded live. It adds pure fake-data recipe,
  conversion and equipped-armor tests, one content signature for index cache invalidation with a
  single resource scan, shared recipe requirement extraction, copied `ResolveBiomes` results,
  raw-file legacy migration checks without saving when keys are absent, live message-setting
  signatures, and the message signature moved to `ArmorBiomeMessageRules`. Tests pass 1040 checks.
  The profile config currently has `ArmorBiomePauseMessageWidth = 1200`. The earlier 4000-pixel
  width-limit build (`801d31589a42e25638d389e8fecd36ec18c703ae37fc63610c8267f2ce513374`)
  hot-reloaded cleanly in the live Gale `dev` session at 23:38:42: Script Engine reloaded the
  plugins, logged `WeakEnemiesIgnoreYou 0.1.0 loaded.` and the load line with
  `ArmorBiomeLocalizedNames=Localized`, and logged no patch exception. The config header shows
  `Acceptable value range: From 100 to 4000` for `ArmorBiomePauseMessageWidth`, and the profile's
  user-set value `2000` was kept at that time. The pause message display and width changes were not
  observed visually live; the width option and `OnGUI` wiring are covered by tests. The earlier
  pause-width build (`536a5a29...`) hot-reloaded cleanly at 23:35:18 and added
  `ArmorBiomePauseMessageWidth = 1200` while removing the short-lived
  `ArmorBiomePauseMessageLineLength` key. The earlier pause-line-length build (`6af15b82...`)
  hot-reloaded cleanly in that session at 23:21:56 and was replaced by the pixel-width option. The
  earlier message-template build (`b6df1cce...`) hot-reloaded cleanly in that session at 22:49:42
  and added `ArmorBiomeNonAggressiveMessage = Non-aggressive biomes: {biomes}` and
  `ArmorBiomeAggressiveMessage = Aggressive biomes: {biomes}`, migrated `ArmorBiomeLocalizedNames`
  from the legacy boolean `true` to `Localized`, and removed the legacy `ArmorBiomeMessage` key
  (migrated to `ArmorBiomeChangeMessage` and `ArmorBiomePauseMessage`). The customized message text
  display was not observed visually live; template replacement is covered by tests. The earlier
  biome-name-mode build (`3c77bd96...`), pause-message font-size build (`7b5b748f...`), shortened
  `ScoreFormula` description build (`4c9a0b75...`) and split-message-options build (`d60a7d14...`)
  were produced after the game closed; their binding, default values, migration, mode formatting,
  English localization parsing and gate wiring are covered by tests. The earlier default-margin
  build (`18bf6856...`) hot-reloaded cleanly in the live Gale `dev` session and logged the load line
  with `ArmorBiomeMargin=2`; the new default value is covered by the config binding test. The
  earlier localized-names build (`ef148bd5...`) also hot-reloaded cleanly and added
  `ArmorBiomeLocalizedNames = true` to the profile config; its localized messages were not observed
  live. The earlier pause-overlay build (`58e27f10...`) also hot-reloaded cleanly and added
  `ArmorBiomePauseMessageX = 20` and `ArmorBiomePauseMessageY = 120`; the pause overlay display was
  not observed live. The earlier armor-message build (`a4dd6674...`) also hot-reloaded cleanly and
  added `ArmorBiomeMessage = true` to the profile config. The earlier biomes-subcommand build
  (`2b522ea4...`) also hot-reloaded cleanly in the live session. The earlier review build
  (`f350ffb2...`) also hot-reloaded cleanly and migrated `[Commands]` to
  `CommandName = WeakEnemiesIgnoreYou`. The earlier testability refactor build
  (`cf88d023d8e96c21fd9a2e029fe7a6e0d900e0a40214c362182d5f9ec6177747`) and single-command build
  (`8115dbb7...`) were produced after the game closed and never loaded live. The earlier
  separate-command build (`5c8b4d21...`) hot-reloaded cleanly in that session
  (`WeakEnemiesIgnoreYou 0.1.0 loaded.`,
  `Enabled=True, ExcludeBosses=True, ExcludeDungeons=True, DetailedLogs=False, ScoreMethod=ArmorBiome, ArmorBiomeMargin=1, BiomeOrder=Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth, ArmorIngredientLogs=False, ArmorInfoCommand=armorinfo, ArmorIngredientsCommand=armoringredients`)
  and registered `armorinfo` and `armoringredients`. A later live reload ran `TakeLegacyCommands`
  and `CommandConfig.BindCommandName`, removed those old entries and left
  `CommandName = WeakEnemiesIgnoreYou` in `[Commands]`. Armor ingredient lines and the console
  command subcommands were not exercised live at that time (the 26 Dec 2026 run later ran `help`
  and four subcommands; see the Live validation section); their format, migration, dispatch and IL
  wiring are covered by automated tests without launching the game.
- Live DetailedLogs proof on the Gale `dev` profile (2026-12-17 17:23, DLL `3876ab3a...`): with
  `DetailedLogs = true`, the config reload logged `DetailedLogs=True` and 14 diagnostic lines
  appeared for the 14 loaded Plains enemies within 40 m, all
  `decision=fear reason=player is stronger`
  (`Player(Clone) armor biome=DeepNorth rank=7 vs Goblin(Clone) origin=Plains rank=4 margin=1 method=ArmorBiome decision=fear reason=player is stronger.`).
  `get_nearby` after the reload showed every observed nearby enemy with `isAlerted:false`, matching
  the feared decision, and repeated checks emitted no duplicate lines for the same pair. After
  restoring `DetailedLogs = false`, changing `ArmorBiomeMargin` from 1 to 2 and back to 1 logged
  only the two configuration reload lines and no diagnostic line (count stayed 14), and the config
  was restored byte for byte with `DetailedLogs = false` and `ArmorBiomeMargin = 1`. Retaliation and
  vanilla diagnostic lines were not observed live; their format and decision/reason mapping are
  covered by pure and IL tests. The config description carries
  `# Acceptable value range: From 0 to 10` for the ConfigurationManager slider (the live log showed
  margin changes 9 then 10), `ExcludeDungeons` was added to `[General]` with default true, and the
  profile check accepts any integer margin from 0 to 10 and any valid `BiomeOrder` against
  `AcceptedBiomes`.
- Live session on the Gale `dev` profile (Valheim started 12:34, still running): the first load of
  the single DLL failed during Script Engine type scanning because `FormulaRules.Formula` had a
  field typed `NCalc.Expression` (`TypeLoadException` before `DependencyResolver.Install` ran).
  After changing the field to `object`, Script Engine hot-reloaded `orax.WeakEnemiesIgnoreYou`
  successfully; the config then included `Jungle` in `AcceptedBiomes` and the `BiomeOrder`
  description. The live log still recorded `Invalid ScoreFormula ... Details: TypeLoadException` in
  `NCalc.Visitors.EvaluationVisitorHelper.EvaluateBinary`; the running process had already loaded
  the earlier net462 NCalc assemblies (which reference `System.ValueTuple`), so the netstandard2.0
  embedded builds were not verified in a fresh Valheim session until the cold-start check below. A
  later hot reload of the ArmorBiome build loaded the plugin and logged
  `ScoreMethod=ScoreFormula, ... ArmorBiomeMargin=1`; the config migrated to `[Scoring]` and the log
  still had the `Invalid ScoreFormula` TypeLoadException from the old NCalc assemblies.
- Cold start: a separate fresh headless Valheim process loaded only the built DLL from an isolated
  temporary BepInEx profile. `LogOutput.log` showed `WeakEnemiesIgnoreYou 0.1.0 loaded.` and
  `Enabled=True, ExcludeBosses=True, ScoreMethod=ScoreFormula, ... ArmorBiomeMargin=1` with no
  warning or error from the mod (no `Invalid ScoreFormula`), and the generated config had
  `[General]` (`Enabled`, `ExcludeBosses`), `[Scoring]` (`ScoreFormula`,
  `ScoreMethod = ScoreFormula`, `ArmorBiomeMargin = 1`) and `[Biomes]` (`BiomeOrder`,
  `AcceptedBiomes`). This confirms the netstandard2.0 embedded NCalc assemblies load cleanly in a
  fresh Unity process.
- Live ArmorBiome proof: a temporary diagnostic plugin (removed afterwards) ran in the Gale `dev`
  session with real `ItemDrop` prefabs, real `ObjectDB.GetRecipe` data and real `MonsterAI`
  creatures. Equipped `ArmorIronChest` (Iron->Swamp) + `HelmetBronze` + `ArmorBronzeLegs`
  (Bronze->BlackForest) selected Swamp (rank 2) even with Crown of Valheim (DeepNorth), Flametal
  chest/legs (AshLands), CapeFeather (Mistlands) and ArmorFenringChest only in the inventory;
  unequipped armor only gave no biome (rank -1). Real `Greyling` objects with ZDO `spawnpoint`
  values resolved by `WorldGenerator.GetBiome` gave Meadows rank 0, BlackForest rank 1 and Swamp
  rank 2; with Swamp armor, margin 1 returned feared=true for Meadows and BlackForest and
  feared=false for Swamp (`true, true, false`), and margin 2 returned `true, false, false`. The live
  equipped armor also matched its expected DeepNorth rank 7. All 15 checks passed; the fake player
  and temporary creatures were destroyed immediately and the real player's inventory and equipment
  were not changed. Hot reload of the live process still logs the old `Invalid ScoreFormula`
  TypeLoadException because the old NCalc assemblies stay in memory; a cold start is clean.
- .NET Framework 4.8 check: a temporary C# console program loaded `WeakEnemiesIgnoreYou.dll`,
  registered an `AssemblyResolve` handler with the same embedded-resource pattern as
  `DependencyResolver` (`GetManifestResourceStream` + `Assembly.Load(byte[])`), created
  `NCalc.Expression` with the embedded `NCalc.Core`, `NCalc.Domain` and `NCalc.Parser` assemblies
  and evaluated the default formula with armor 20, weapon 30 and level 1: result 50. The embedded
  `NCalc.Core`, `NCalc.Domain` and `System.Text.Json` resources match the netstandard2.0 NuGet files
  by SHA256. Without an `AssemblyResolve` handler, `NCalc.Parser` (netstandard2.0) asks for
  `System.Memory` 4.0.2.0 while the embedded DLL is 4.0.5.0; loading the embedded assembly by simple
  name lets the runtime accept it.

## History and root causes found

- NCalc removal (2026-12-28): `FormulaRules` no longer uses NCalc 7.7.0. A native recursive-descent
  parser (`FormulaParser`), immutable expression tree (`FormulaExpression`) and `System.Math`
  function table (`FormulaFunctions`) replace it; `DependencyResolver.cs`, the plugin static
  constructor, the `EmbedRuntimeDependencies` target and the NCalc package references were removed.
  The documented arithmetic language (`+ - * / %`, unary `-`, parentheses, 22 math functions),
  precedence, `Round` midpoint rounding, clamping and fallback are unchanged; all arithmetic runs
  in double precision (NCalc used unchecked Int32 for integer sub-expressions, which only differs
  for constant formulas beyond the Int32 range). NCalc features outside the documented arithmetic
  language (comparisons, logical, bitwise and shift operators, ternary `?:`, `if`/`in`, string
  functions) are now syntax errors (`{armor} > 1` reports `Unexpected character '>'`).
  During the change, the running Gale `dev` session hot-reloaded the rebuilt DLL and logged
  `WeakEnemiesIgnoreYou 0.2.0 loaded.` with no load failure or exception; that session uses
  `ScoreMethod=ArmorBiome`, so its live config did not exercise the new evaluator.
- Crown of Valheim history: the old `Player.InCrownMode` bypass patch, the `MonsterAI.UpdateAI`
  tracking patch, `EnemyFear.ShouldIgnoreCrown`, `EnemyFear.BeginUpdateAI`, `EnemyFear.EndUpdateAI`,
  `FearRules.ShouldIgnoreCrown` and their tests were removed so vanilla Crown protection stays
  unchanged. The current, separate request adds a different rule: a player wearing
  `HelmetCrownofValheim` makes the mod behave as if `Enabled=false`. `CrownEquipment` checks the
  equipped helmet (local `GetEquippedItems` or remote `s_helmetItem` hash) and the fear and
  retaliation rules ignore that player; no Harmony patch is added for this rule. The mod declares
  seven Harmony patch targets: `BaseAI.FindEnemy`, `MonsterAI.UpdateTarget`, `MonsterAI.OnDamaged`,
  `MonsterAI.DoAttack`, the armor-change notifications on `Humanoid.EquipItem` and
  `Humanoid.UnequipItem`, and the local-player-ready refresh on `Player.SetLocalPlayer`.
- Regression "when I attack a creature, after a while it stops attacking me" (live Gale `dev`
  session 2026-12-17 16:21, DLL `76f1b8fe...`): a feared Plains Goblin attacked the player 13 times
  from 0.3 s to 28.9 s after the hit, then went passive while still in combat because the mod's
  retaliation handling kept resetting the vanilla combat timers instead of letting the vanilla AI
  drop the target. Retaliation is now bound to the enemy's vanilla target: the mod records the
  attacker, makes them the target once on hit, and stops treating them as retaliating as soon as the
  vanilla AI clears or replaces the target. `RecordRetaliation` keeps `Retaliation.LastHitTime` for
  the log delay.
- Regression "when I attack an enemy, another enemy of the same type attacks me": Valheim enemies
  carry their armor and weapons in their inventory, and the AI equips them from the inventory when
  it gets a target. Reading `GetCurrentWeapon()` and `GetEquippedItems()` only made the enemy score
  jump mid-combat: a live diagnostic with player score 127 showed a Goblin at 120 (no weapon
  equipped, feared) and 205 with its 85-damage weapon equipped (not feared), and similarly Lox 0 ->
  130 and GoblinBrute 60 -> 180. A feared enemy that briefly equipped its weapon therefore stopped
  being feared and attacked the player while identical enemies stayed passive. The fix in
  `GearScore.Compute` scores non-player humanoids from `Inventory.GetAllItems()` (every carried
  armor piece and the best carried weapon), so the score is stable and identical enemies get the
  same decision. Players use `GetEquippedItems()` for armor and for the equipped weapon, with
  `GetHotbar()` for the best hotbar weapon only when no weapon is equipped (and remote players use
  the ZDO fallback).

- Earlier versions added `RetaliateWhenAttacked = true` (a fixed fight-back delay after a hit). Live
  tests with the Crown of Valheim showed that a feared Lox was targeted but never attacked because
  `MonsterAI.UpdateAI` flees from a Crowned player before `DoAttack`. A Crown bypass ignored Crown
  while that enemy was retaliating, which made Lox, Goblin and GoblinBrute attack 4 to 6 times (live
  log lines 1029-1082, DLL `725b284e...`).
- A later change removed retaliation so a feared enemy stayed passive even when hit. The current
  requirement is the opposite: enemies attacked by the player must attack back regardless of their
  level. Retaliation is therefore restored, mandatory while the mod is enabled, applied to every
  attacked living wild hostile enemy without a gear comparison. The `RetaliateWhenAttacked` setting
  and the passive-hit log remain removed.

## Comparison with TruePassiveMobs

- Analysed repository: https://github.com/lhoffl/TruePassiveMobs (MIT, `main` branch, Valheim 1.0,
  Jotunn required). It answers the same need (strong players stop enemy aggression) with a different
  method.
- Criterion: TruePassiveMobs simulates the fight instead of comparing a fixed gear score.
  `CombatMath.cs` builds a player profile (max HP, armor, resistances, `DamageTakenRate`, current
  weapon with ammo, multiplier, skill and buffs) synchronised through ZDO (`ProfileSync`). Test 1:
  the strongest enemy attack after armor, resistances and difficulty must deal at most
  `MaxEnemyHitPercent` (10 %) of the player's max HP. Test 2: the player must kill the enemy in at
  most `MaxHitsToKill` (3) hits. `RequireBothChecks` defaults to true (both tests must pass). It
  accounts for stars, `randomSkillFactor`, difficulty, world level, resistances and buffs. Our mod
  compares only one number: equipped armor plus best weapon damage, times the star factor, and
  requires `playerScore > enemyScore` (strictly greater, no combat simulation).
- Enemy reaction: TruePassiveMobs makes the enemy flee. `MonsterAIPatch.cs` prefixes
  `MonsterAI.UpdateAI` (on the ZNetView owner, when awake), runs the reversed `BaseAI.UpdateAI`,
  then calls `RunFrom` to clear `m_targetCreature` and `m_targetStatic`, then
  `SetTargetInfo(ZDOID.None)`, `ChargeStop`, `SetAlerted(true)` and
  `Flee(dt, player.transform.position)`. It does not patch `FindEnemy` or `UpdateTarget`.
  `FearOfStrongPlayers.cs` re-evaluates every 0.5 s, within `FearRange` 30 m, keeps a `FearLinger`
  memory of 3 s, and requires the player to be detected, targeted or already feared. Our mod keeps
  the feared enemy passive and calm instead (drops the target in `UpdateTarget`, skips feared
  players in `FindEnemy`).
- Retaliation: TruePassiveMobs stores the last player hit in the ZDO from a `Character.RPC_Damage`
  prefix (`TruePassiveMobs.LastPlayerHit`, time in ms from `ZNet.instance.GetTimeSeconds()`, synced
  over the network), with `FightBackWhenAttacked` and `FightBackDuration` 60 s. Our mod keeps the
  last attacker in memory (`Retaliations` table), ties retaliation to the vanilla target, and covers
  every living wild non-tamed hostile `MonsterAI` hit by a player with no score check.
- Scope and exclusions: TruePassiveMobs has separate rules in `ModConfig.cs` for passive creatures
  (`Lox`, `Asksvin`, `Moose`, `Boar`, `Hen`, `Neck`, `Bjorn`, etc., `ProvokedDuration` 60 s),
  fearful, territorial and neutral creatures (`Dvergr`), never flees raid creatures
  (`RaidersNeverFlee`), excludes tamed creatures, bosses and the Boss faction, reloads its config at
  runtime and syncs it between server and clients. Our mod only has `Enabled` and `ExcludeBosses`,
  excludes tamed creatures, bosses and non-hostile enemies, and reloads its config file at runtime.
- Shared points: both run on the peer that simulates the enemy (usually the host), both exclude
  tamed creatures and bosses, both carry the player information through ZDO for remote players
  (TruePassiveMobs syncs a full combat profile through `ProfileSync`; our mod rebuilds a score from
  the equipment hashes replicated in the character ZDO, with approximate chest, legs and helmet
  quality), and both use Harmony patches.

## Verification

- Live retaliation check on 2026-12-17 with the prefix-only DLL
  `a2bb68f693311b8775b7ab12817bdf1cc6dad70bfab35214ad17bcf34989ef8d` on the Gale `dev` profile:
  - Feared 1-star Goblin `-512092691:141369` hit with SpearFlint (175 to 117.9 HP):
    `Goblin(Clone) [Meadows] will retaliate against Player(Clone).` (log line 342414),
    `targetCreature: Player(Clone)` (18:07:07),
    `attacked Player(Clone) during retaliation (attack 1, 2.2 s after hit).` (line 343315),
    `get_threats alerted=true targetsPlayer=true`.
  - Third-party target: 2-star Goblin `-512092691:141167` logged `targetCreature: Troll(Clone)`
    (18:05:57), then `will retaliate against Player(Clone).` when hit with SpearFlint (line 320700),
    `targetCreature: Player(Clone)` (18:06:10) and attack 1, 1.5 s after the hit (line 321327). A
    feared Troll hit in the same session logged
    `Troll(Clone) [Meadows] will retaliate against Player(Clone).` (line 228915).
  - Target loss and re-fear: after the hit above, the Goblin was left; at 63 m it reported
    `get_threats targetsPlayer=null` (not owned by this client) and its `MonsterAI` stopped ticking,
    leaving the replicated alert frozen. Back within ownership range and under debug fly
    (`BaseAI.CanHearTarget`/`CanSeeTarget` return false for `Player.InDebugFlyMode()`), the owned
    Goblin cleared its target after 30 s: `targetCreature: NULL` (18:16:14),
    `alerted=false targetsPlayer=false targeted=false underAttack=false`. After leaving debug fly
    7.45 m away, `FindEnemy` kept `targetCreature: NULL` (18:16:42) and no new `will retaliate` or
    `attacked` line appeared.
  - Lethal hit bug found live: `Character.IsDead()` is false in the `OnDamaged` prefix when a lethal
    hit has just set health to 0, so the prefix logged `will retaliate` for an enemy that died from
    the hit. Added `self.GetHealth() <= 0f` to the prefix guard (`Patches.cs`) and an IL assertion
    in `RetaliationEquivalenceTests.VerifyEnemyGuard` (`GetHealth` between `IsDead` and `IsTamed`).
    After build/hot reload, a fresh Goblin killed in one hit by `THSwordGold_FrostFire` logged no
    retaliation line.
  - Tamed 2-star Lox `-512092691:140245` hit with `KnifeButcher` (3000 to 2160.565 HP) logged no
    retaliation line. Dverger `-512092691:140306` hit with SpearFlint logged `will retaliate` and
    attacks 1-3 (lines 45369-45382) because `Character.Damage` calls `BaseAI.AggravateAllInArea`
    before `ApplyDamage`/`OnDamaged`, so `BaseAI.IsEnemy(Dverger, Player)` is already true through
    `IsAggravated` at prefix entry; the `!BaseAI.IsEnemy` guard is still verified by IL.
  - Cleanup: spawned Goblins, Trolls, Loxes, Dverger and the tamed Boar `-512092691:139984` were
    removed; `test target` was removed and test logging toggled off (log growth stopped); player
    restored to Hammer equipped, SpearFlint unequipped, position `(-0.25, -257)`; config unchanged.
    The `KnifeButcher` test item remains in the inventory because the `drop_item` MCP tool needs the
    PreciseDrop mod, which is not installed.
- Historical live log from the earlier retaliation version (session 20:30, DLL `725b284e...`): Lox
  attacks 1-6, Goblin attacks 1-7, GoblinBrute attacks 1-4, all with the Crown bypass lines of that
  version (removed since; see "History and root causes found").
- Build: `dotnet build WeakEnemiesIgnoreYou.sln -c Debug` succeeds with 0 errors and the existing
  `MSB3245 UnityEngine.ProfilerModule` warning. The deployed DLL matches the built DLL
  (`cb0fc272ffc07fba8eec0faa8ec6f4431eb77a50e5da0536343e198aff3e6c12`) and contains the 14
  `WeakEnemiesIgnoreYou.Dependencies.*` manifest resources. Script Engine hot-reloaded the
  four-patch Crown build in the live Gale `dev` session and logged
  `WeakEnemiesIgnoreYou 0.1.0 loaded.` with the user's current config (`Enabled=False`,
  `ScoreMethod=ArmorBiome`) and no patch exception.
- Tests:
  `dotnet run --project tests/WeakEnemiesIgnoreYou.Tests/WeakEnemiesIgnoreYou.Tests.csproj -c Debug`
  passes 1241 checks. They cover the pure gear, formula, fear, biome, armor biome and crown rules
  (including retaliation regardless of gear until the enemy loses its target, and the absence of a
  fixed retaliation timer or vanilla timer resets, biome order parsing and single-bit filtering,
  armor biome ingredient mapping, highest biome, margin semantics and method routing,
  HelmetCrownofValheim prefab matching and TargetWearsCrown), the live gear scenarios (413, 367, 225
  and 127 against Goblin 205 and Lox 320), game assembly metadata/IL including the four Harmony
  patch targets, the ArmorBiomeScore and CrownEquipment adapters, absence of embedded dependency
  resources and single-DLL layout, BiomeManager custom biome discovery, read-only `AcceptedBiomes`,
  biome and scoring config sections and legacy migration checks, the dedicated prefix-only/old
  prefix+postfix retaliation equivalence checks (zero/canceled damage, multiple attackers,
  third-party target, dead/tamed/non-hostile guard, lost/replaced target and no later aggro write),
  and profile loading chain checks (any valid `Enabled` boolean and `ScoreMethod` choice in the
  profile config).
- Live diagnostic check with DLL `d3869e96...` on the Gale `dev` profile (22:10-22:19): the
  temporary `WeakEnemiesDiag` Script Engine plugin logged timestamped equipment snapshots, the mod
  `GearScore` value (matching the manual formula) and nearby hostile scores/states, then was removed
  and the profile reloaded cleanly.
  - Final coherent snapshot at 22:19:14.682 (same Staff of Embers loadout from 22:18:38.664 to
    22:19:14.682): Feather cape 1 armor, Crown 50 armor, Flametal legs 38 armor, Flametal chest 38
    armor (127 armor), Staff of Embers 240 damage, level 1; `modScore=367.0 manualScore=367.0`. All
    35 nearby hostiles were weaker than 367 (21 Goblin 205, GoblinArcher 205, GoblinShaman 140,
    level-2 Goblin 307.5, GoblinBrute 330, Lox 320, Deathsquito 90) and all logged
    `weakerThanPlayer=True alerted=False targetsPlayer=False`, including a Goblin 3.0 m away and a
    GoblinBrute 8.4 m away. No retaliation or attack line was logged during the snapshot.
  - Intermediate snapshot at 22:18 (gold two-handed FrostFire sword 286 + 127 armor = 413,
    `modScore=413.0 manualScore=413.0`): all nearby Goblins 205, Lox 320, GoblinBrutes 330, level-2
    Goblin 307.5 and Deathsquitos 90 logged the same passive state.
  - Earlier readings: player score 225 (Black Metal pickaxe, weapon 98): Goblin 205 feared/passive,
    Lox 320 not feared and targeting the player, level-2 Goblin 307.5 and GoblinBrute 330 not
    feared. Player score 367 (Staff of Embers): an unprovoked Lox at 48.6 m stayed passive; the Lox
    and GoblinBrute that attacked were retaliating after player hits (`will retaliate` and
    `attacked ... during retaliation` log lines). Player score 127 (armor only): Goblin 205 and Lox
    320 are stronger and aggressive.
- The live proofs below were recorded for earlier builds as history.
- Live proof with the earlier passive-hit DLL (`35a44ec8...`) in the Gale `dev` profile
  `LogOutput.log` (historical behavior, removed):
  - Feared GoblinBrute: `playerScore=100126.0 bruteScore=330.0 feared=True` (line 1370),
    `GoblinBrute(Clone) remains passive after hit by Player(Clone).` (line 1371), three hits
    `target=null alerted=False inAttack=False` with HP going from 800 to 785.5 (lines 1372-1374),
    and `lastHitAttacker=null` (line 1375). No retaliation or Crown bypass line was written, and the
    enemy never attacked the player.
  - Equal/stronger GoblinBrute: `crown=True playerScore=50.0 enemyScore=450.0 feared=False` (line
    1384), then
    `target=Player(Clone) alerted=True inAttack=True lastHitAttacker=GoblinBrute(Clone) targetSeen=True attackSeen=True hitSeen=True`
    (line 1385) and
    `equal-or-stronger result crown=True targetSeen=True attackSeen=True hitSeen=True` (line 1386).
    The enemy attacked and hit the Crowned player despite the Crown protection.
  - Cleanup restored the original equipment (line 1387), the 7 paused nearby creatures (line 1388)
    and logged the final state `teleporting=False hp=1.0 god=True crown=True` (line 1389). The
    temporary proof plugin was then removed and the profile reloaded without it.
- Live check of the enemy-inventory score fix with DLL `8cd2aaa6...` on the Gale `dev` profile
  (player score 127.0): a Goblin scored 205.0 both with `weapon=null` and with `GoblinClub:85.0`
  equipped, a level-2 Goblin scored 307.5, GoblinBrutes scored 330.0 and 450.0, a Lox scored 320.0
  and a Deathsquito scored 90.0. The temporary `WeakEnemiesDiag` plugin was removed and the log
  showed the clean Reloaded all plugins sequence and `WeakEnemiesIgnoreYou 0.1.0 loaded.`
- Historical live combat regression test with the earlier passive-hit DLL `8cd2aaa6...` on the Gale
  `dev` profile (behavior replaced by mandatory retaliation):
  - Player score 225.0 (Crown of Valheim, Flametal chest and legs, Feather cape, Black Metal
    pickaxe); 10 nearby `Goblin(Clone)` all score 205.0, `shouldFear=True isFeared=True`.
  - Armed target `-401358` (`GoblinClub:85`) and witness `-388844` with weapon stowed (`null`) both
    scored 205.0 and both had `target=null alerted=False inAttack=False`.
  - A real `Player.StartAttack(null,false)` hit the target
    (`targetHpBefore=175.0 targetHpAfter=30.7`, `hits=1`) and logged
    `Goblin(Clone) remains passive after hit by Player(Clone).`; the target kept `target=null` and
    `hp=30.7` through the observation.
  - In the 4-second observation window (snapshots every 0.5 s), 7 to 8 nearby Goblins stayed
    `feared=shouldFear`, `targetingPlayer=0 targetingAny=0 inAttack=0 anomalies=0`, and the DoAttack
    probe counted `cloneAtkPlayer=0 cloneAtkOther=0 otherAtkPlayer=0 otherAtkOther=0`
    (`RESULT hits=1 ... anyGoblinTargetingPlayer=False`); no `DoAttack` was logged in the observing
    window. Non-feared creatures (GoblinBrutes at 330.0, Lox at 320.0) were moved out of the arena
    for the attack window.
  - Cleanup restored the witness weapon, unequipped the five test items with their original
    durability, restored stamina and player position, healed 8 damaged Goblins to full HP, and moved
    the player back to `(344.05, 61.97, -3155.56)` with score 0.0, `crown=False`, `equipped=0`,
    `hp=1.0/25.0` and `god=True`. The temporary battle and cleanup plugins were removed and the log
    showed the clean Reloaded all plugins sequence and `WeakEnemiesIgnoreYou 0.1.0 loaded.`
  - World cleanup after the test moved the two parked GoblinBrutes and two Lox back to their logged
    original positions: GoblinBrutes at `(359.97, 57.60, -3154.93)` and `(357.77, 57.83, -3157.15)`,
    Lox at `(359.82, 58.54, -3159.64)` and `(348.47, 60.45, -3155.21)`. The four ZDOs had those
    positions (within 0.1 m) and all four creatures loaded at them on return. The player was
    restored to `(344.05, 61.97, -3155.56)`, the five test items were unequipped with durability
    restored (`PickaxeBlackMetal=209.0`, the other four at `0.0`), stamina was 50.0, hp 1.0/25.0,
    `crown=False`, `god=True`, and all damaged Goblins within 120 m were healed (5 after the world
    reload). The character and world saves were written after restoration. The temporary
    restore/finalize plugins were removed, the profile reloaded cleanly with
    `WeakEnemiesIgnoreYou 0.1.0 loaded.`, and no test script or temporary plugin remained in the
    profile or the repository.

## Code structure

Scoring methods are isolated behind `IScoringMethod`, with one adapter per method
(`ScoreFormulaMethod`, `ArmorBiomeMethod`) registered in `ScoringMethods.All`. Pure
`ScoringMethodRules` holds the method names, default and name matching rule. Each method owns its
configuration (`ScoreFormulaConfig`, `ArmorBiomeConfig`), comparison (`Evaluate` using `GearScore`
and `GearRules` or `ArmorBiomeScore` and `ArmorBiomeRules` with their `GetFailureReason` helpers)
and diagnostic formatter (`ScoreFormulaDiagnosticRules`, `ArmorBiomeDiagnosticRules`). Shared
configuration is in `DiagnosticConfig` and `ScoringConfig`; `DiagnosticRules` holds the shared log
prefix, formatting helpers and `Context`; `ItemCategoryAdapter` shares item classification between
`GearScore` and `ArmorBiomeScore`. `FearRules.Input` is method-agnostic (`PlayerStronger` and
`ScoringFailureReason`), `FearRules.PassesCheapGates` holds the gates that do not depend on the
scoring comparison, and `EnemyFear.BuildInput` resolves the current method and calls `Evaluate`
only when the cheap gates pass or `DetailedLogs` is on.

## Verification of the test project and IL checks

The repository includes a command line test project (`tests/WeakEnemiesIgnoreYou.Tests`) that runs
without launching the game:

```
dotnet run --project tests/WeakEnemiesIgnoreYou.Tests -c Debug
```

It runs three groups of checks:

- Gear score, score formula, fear, biome order, armor biome, diagnostic and crown tests on
  `GearRules.cs`, `FormulaRules.cs`, `FormulaParser.cs`, `FormulaExpression.cs`,
  `FormulaFunctions.cs`, `FearRules.cs`, `BiomeRules.cs`, `ArmorBiomeRules.cs`,
  `IngredientBiomeIndex.cs`, `DiagnosticRules.cs`, `ScoreFormulaDiagnosticRules.cs`,
  `ArmorBiomeDiagnosticRules.cs`, `ArmorBiomeMessageRules.cs`, `ScoringMethodRules.cs`,
  `CommandRules.cs`, `CommandConfig.cs` and `CrownRules.cs`, the same files the mod uses
  (`CommandConfig.cs` runs against the profile's BepInEx `ConfigFile`): armor plus weapon damage,
  decision and reason checks for fear, retaliation and vanilla gates, the diagnostic line format for
  both scoring methods and its `none`/`Unknown` fallbacks, the armor ingredient log format (separate
  armor category prefix, piece line, summary line and `none`/empty fallbacks), console command name
  validation, case-insensitive subcommand dispatch (missing, blank or `help` shows help;
  `armorinfo`, `armoringredients`, `biomes`, `scorevalues` and `scores` route to their reports;
  unknown shows the error then help), empty-name disable and registration rules, config migration on
  temporary files and a copy of the profile config (old `ArmorInfoCommand` and
  `ArmorIngredientsCommand` removed, `CommandName` retained or defaulted), help/unknown output,
  armor report formatting, biome aggression formatting for margins 1 and 2, unknown armor biome, no
  biome order and the ArmorBiome requirement message, armor biome partition and on-screen message
  formatting for margins 1 and 2, unknown armor rank, empty and null order and `none` lists,
  localized and English message names applied after canonical ranking, fallback for missing or blank
  translations, biome name mode normalization and legacy boolean mapping, message text template
  defaults, `{biomes}` replacement and blank fallback, pause message coordinate defaults and
  descriptions, the pause message font size default, `8` to `48` range, description and `OnGUI`
  style use, the pause message width default `1200`, `100` to `4000` range, description,
  `GetPauseMessageWidth` reader, `OnGUI` width and automatic word wrap checks, and removal of the
  old `ArmorBiomePauseMessageLineLength` key, missing weapon or armor, item quality, star level
  multiplier, the default formula, custom formulas, parser functions and placeholders (`{armor}`,
  `{weapon}`, `{health}`, `{stamina}`, `{eitr}` for players; `{armor}`, `{weapon}`, `{level}`,
  `{health}` for enemies), Unicode operators, decimal commas, operator precedence, every built-in
  function (including `Round` midpoints to even), function arity and case errors, scientific
  notation, invalid syntax, unknown placeholders and functions, division by zero, clamping to 0
  and strict score comparison, remote player ZDO quality rules, the fear decision (disabled, bosses,
  dungeon enemies, tamed, neutral, dead, equal and weaker players, wild non-tamed non-boss Lox and
  GoblinBrute), the Crown of Valheim rule (wearing `HelmetCrownofValheim` disables the mod like
  `Enabled=false`, with clone/case matching), the rule that an attacked enemy fights back regardless
  of gear until it loses its target, and that the mod has no fixed retaliation timer. Biome order
  tests cover the default order, single-bit flag filtering, name normalization and aliases, partial
  lists, `Ocean`, mod-added names, duplicates, invalid input and `GetRank`. Armor biome tests cover
  the dynamic ingredient index (direct sources, station conversions, recipe recursion, cycles,
  multi-biome ingredients picking the lowest biome, location fallbacks, unknown inputs and the
  removal of the static table), highest and lowest biome selection, the Swamp/BlackForest example,
  margins 1, 2, 0 and negative, unknown ranks and biomes missing from the order, method selector
  parsing and the fear decision with `ArmorBiome`.
- Metadata and IL verification of the built mod DLL against the installed game assembly
  (`assembly_valheim.dll`): each Harmony patch target type, method name, parameter name and type,
  the `m_targetCreature` field, `BaseAI.SetAlerted` and `MonsterAI.SetTarget`, the game methods
  involved in target choice, attack, aggro and taming, the gear formulas matching
  `ItemData.GetArmor`, `ItemData.GetDamage` and `Attack.GetLevelDamageFactor`, and the IL calls
  proving that `MonsterAI.UpdateTarget` calls `BaseAI.FindEnemy` before `DoAttack`, that
  `MonsterAI.OnDamaged` is bound to the damage delegate with virtual dispatch and calls `SetAlerted`
  and `SetTarget`, and that enemy score reads the whole carried inventory (`Inventory.GetAllItems`)
  while player score reads equipped items, and that `UpdateAI` checks its flee, circle, cooldown and
  alert gates before `DoAttack`. It also decodes the IL of the hook methods to check that the
  patches read `Enabled`, `ExcludeBosses` and `ExcludeDungeons`, that every behavioral `Enabled`
  read in the four fear and retaliation patch classes and `EnemyFear` is paired with a Crown guard
  (`EnemyFear.IsActiveFor`, `EnemyFear.HasUncrownedPlayer`, `CrownEquipment.IsEquipped` or
  `FearRules.Input.TargetWearsCrown`), that `EnemyFear.IsActiveFor` requires `Enabled` and no
  equipped Crown, that `EnemyFear.HasUncrownedPlayer` scans `Player.GetAllPlayers`, that
  `Inventory.GetEquippedItems` only returns `m_equipped` items, and that the patches call
  `EnemyFear.IsFeared`, `GetTarget`, `ClearTarget`, `CalmDown`, `ShouldFear` and
  `RecordRetaliation`, that `OnDamaged` records retaliation for any living wild hostile enemy
  without a gear comparison and makes the attacker its target once, that `IsRetaliating` requires
  the enemy to still target the attacker, that `DoAttack` logs successful attacks on the player, and
  that prefix-only retaliation matches the old prefix+postfix path for canceled or zero damage,
  several hostile attackers in the same frame (a later non-player hit cannot steal the target,
  repeated hits are idempotent, and the latest player hit wins as before), an existing third-party
  target, dead/tamed/non-hostile enemies, lost or replaced targets re-feared by `FindEnemy`, and the
  absence of any later aggro write, that the mod never resets the vanilla combat timers
  (`m_timeSinceAttacking`, `m_timeSinceSensedTargetCreature`, `m_unableToAttackTargetTimer`,
  `m_pauseTimer`) and has no fixed retaliation timer, that `EnemyFear` caches `SetTarget`, that
  `Update` consumes config file watcher events and reloads the config when its file timestamp
  changes, calls `ArmorBiomeConfig.ReloadBiomeOrder` and polls
  `ArmorBiomeConfig.RefreshBiomeOrderIfCatalogChanged`, that `Update` calls
  `ArmorBiomeScore.LogArmorDetailsIfEnabled` for `Player.m_localPlayer`, that `Awake` binds the
  three `General` entries directly and delegates to `DiagnosticConfig.Bind`, `ScoringConfig.Bind`
  and `CommandConfig.BindCommandName`, that `ScoringConfig.Bind` delegates configuration and
  diagnostic bindings to the registered scoring methods, that `ScoreFormulaMethod` and
  `ArmorBiomeMethod` bind their configuration classes, with `DetailedLogs` and `ArmorIngredientLogs`
  in the `Diagnostics` section (both default `false`), `CommandName` in the `Commands` section
  (default `WeakEnemiesIgnoreYou`), with `BiomeOrder` and the read-only `AcceptedBiomes` in the
  `Biomes` section, `ScoreFormula`, `ScoreMethod` and `ArmorBiomeMargin` in the `Scoring` section,
  with `ArmorBiome` as the `ScoreMethod` default and both choices available, `ArmorBiomeMargin`
  defaulting to 2 with an `AcceptableValueRange<int>` from 0 to 10 for the ConfigurationManager
  slider, the short `ScoreFormula` description with one placeholder per line and without the syntax
  or validation notes, and `Enabled`, `ExcludeBosses` and `ExcludeDungeons` in `General`, with
  `ExcludeDungeons` defaulting to true, its description stating the detection criterion,
  non-exclusions and both score methods, `Character.InInterior`, `Location.GetLocation` and
  `Location.m_hasInterior` present in the game surface, `BuildInput` calling
  `EnemyFear.IsInDungeon`, calling `ScoringConfig.ResolveCurrentMethod` and
  `IScoringMethod.Evaluate`, and `IsInDungeon` requiring both the interior layer and a `Location`
  with `m_hasInterior`, that legacy `ScoreFormula` is removed by
  `ScoreFormulaConfig.TakeLegacyFormula` and legacy biome entries by
  `ArmorBiomeConfig.TakeLegacyBiomeOrder` only when the raw config file contains them, and that
  `ArmorBiomeConfig.ApplyBiomeOrder` parses the order with the live biome names, updates
  `AcceptedBiomes` and warns on invalid values, that `BiomeCatalog` reads `Heightmap.Biome` through
  `Enum.GetNames`, `Enum.Parse` and `Enum.GetName`, adds BiomeManager custom biome display names
  from the shared biome list and `BiomeData` (falling back to the custom biome id), and filters
  single-bit flags with `BiomeRules.IsSingleBiome`, that `BiomeRules` no longer hardcodes accepted
  biome names, compare scores with the strict `cgt` instruction, read the ZDO equipment keys,
  initialize the reflection cache in `Awake`, and create Harmony with the plugin GUID and `PatchAll`
  in `Awake` (and `UnpatchSelf` in `OnDestroy`). It also checks that `FormulaParser`,
  `FormulaExpression` and `FormulaFunctions` exist, that `FormulaRules.Compile` parses with
  `FormulaParser.TryParse` and evaluates a sample through `EvaluateNumber`, that `EvaluateNumber`
  evaluates the parsed `FormulaExpression` without NCalc, that `FormulaRules.Formula` stores the
  immutable parsed expression in `_expression` with `_fastPath` and no lock field, that
  `GearScore.ReloadSlot` reloads slots and logs invalid formulas, that `GearScore.EvaluateScore`
  evaluates the slot, logs the runtime fallback warning and falls back to
  `GearRules.ComputeScore`, that `FormulaSlot` is linked into the tests, and that the plugin type
  has no static constructor and no `DependencyResolver` type. The profile checks also verify that
  the mod DLL embeds no dependency resources, references no NCalc assembly and that the scripts
  folder contains only the DLL, PDB and MDB. It
  also verifies `ArmorBiomeRules` and `ArmorBiomeScore`: only local `Inventory.GetEquippedItems`
  armor counts for the local player, remote players read the four replicated armor hashes
  (`s_helmetItem`, `s_chestItem`, `s_legItem`, `s_shoulderItem`), recipes come from
  `ObjectDB.GetRecipe`, `m_upgraderResource` requirements are skipped, ingredient names are
  normalized with `ArmorBiomeRules.NormalizePrefabName`, the dynamic index is built from
  `ObjectDB.m_recipes`, `ZoneSystem.m_vegetation`, `SpawnSystemList.m_spawners`, `Plant`, `Beehive`
  and the `Smelter`/`Fermenter`/`CookingStation` conversions, `CollectPrefabSources` reads the drops
  and sources of prefabs, each ingredient resolves to its lowest biome with
  `IngredientBiomeIndex.ResolvePrimaryBiome`, and the highest biome is kept with
  `ArmorBiomeRules.GetHighestBiome`. The game assembly surface checks cover every field used by
  these dynamic sources (`ZoneVegetation`, `SpawnData`, `Plant`, `Beehive`, `CharacterDrop`,
  `Pickable`, `Fish`, `TreeBase`, `TreeLog`, `MineRock`, `MineRock5`, `Destructible`,
  `DropOnDestroyed`, `Container`, `DropTable` and the conversion classes). The diagnostic checks
  verify that `DiagnosticConfig` binds `DetailedLogs` and `ArmorBiomeConfig` binds
  `ArmorIngredientLogs` separately in the `Diagnostics` section with default `false`, that
  `EnemyFear.IsFeared` calls `ReadInput` (`ReadGate`, `BeginSearch` and `BuildInput`), then
  `LogDiagnosticIfEnabled`, then `FearRules.IsFeared`,
  and that the diagnostic helper is gated by `DiagnosticConfig.DetailedLogs`, builds
  `DiagnosticRules.Context` with `ArmorBiomeScore.GetPlayerBiome`/`GetEnemyBiome`,
  `BiomeRules.GetRank`, `ArmorBiomeConfig.ActiveOrder`/`GetMargin`,
  `FearRules.GetDecision`/`GetReason`, then calls `ScoringConfig.ResolveCurrentMethod` and
  `IScoringMethod.FormatDiagnostic` plus `ManualLogSource.LogInfo`, keeps one cached line per
  enemy/player pair (with a re-enable generation), calls no targeting method and writes no targeting
  field. It also checks the armor ingredient log path: `ArmorBiomeScore.GetPlayerBiome` and `Update`
  call `LogArmorDetailsIfEnabled`, the helper is gated by `ArmorBiomeConfig.IsArmorLogsEnabled`,
  uses the cached per-player armor result,
  `ArmorBiomeDiagnosticRules.FormatArmorPiece`/`FormatArmorSummary`, `BiomeRules.GetRank`,
  `ArmorBiomeConfig.ActiveOrder` and `ManualLogSource.LogInfo`, keeps a per-player signature and
  re-enable generation, and writes no targeting state. It also checks the console command: `Awake`
  and config reload call `ConsoleCommands.Refresh`, `OnDestroy` calls
  `ConsoleCommands.UnregisterAll`, `Terminal.commands` and `Terminal.ConsoleCommand` register the
  configured lower-case name, `CommandRules.TryNormalizeCommandName` validates it, `ApplyCommand`
  calls `CommandRules.ResolveRegistration` (empty name unregisters and disables), existing commands
  are not overwritten, only the mod's own command instance is removed, `Awake` calls
  `TakeLegacyCommands` which delegates to `CommandConfig.RemoveLegacyEntries`, `OnCommand` calls
  `CommandRules.ResolveCommand` to route help, `armorinfo`, `armoringredients` and `biomes`, an
  unknown subcommand uses `FormatUnknownSubcommandOutput` (error then help),
  `CommandRules.FormatHelp` lists the subcommands, the armor reports print through
  `CommandRules.FormatArmorInfo`/`FormatArmorIngredients`, `PrintBiomeAggression` requires
  `ScoringMethodRules.NameMatches` for `ArmorBiome` (otherwise prints
  `CommandRules.FormatArmorBiomeRequired`) and prints `CommandRules.FormatBiomeAggression`, all to
  `Console.Print` and the BepInEx log without changing targeting. It also checks the `MessageHud`
  game surface (`instance`, `ShowMessage(MessageType, string, int, Sprite, bool, bool)`),
  `ArmorBiomeChangeMessage` and `ArmorBiomePauseMessage` in `[Scoring]` with default `true`,
  `ArmorBiomeConfig.IsChangeMessageEnabled`/`IsPauseMessageEnabled`, the legacy `ArmorBiomeMessage`
  migration (`TakeLegacyArmorMessage` reads and removes it in `Scoring` only when the raw config
  file contains it and saves only then; `Bind` copies its value to both new options when it differs
  from the default), `LegacyConfigMigration.HasEntry` raw-file scan and
  `LegacyConfigMigration.TryTake`/`RemoveEntriesIfExist`, `Plugin.Update` calling
  `ArmorBiomeScore.ShowArmorMessageIfEnabled(Player.m_localPlayer)` behind the pending refresh, the shared gates
  (`IsArmorMethodActive` with `ScoringMethodRules.NameMatches` and `EnemyFear.IsActiveFor`, local
  player), per-player `ArmorMessageStates` signatures including the live message settings signature
  (`GetChangeMessageSignature`), `GetPlayerArmorResult`,
  `ArmorBiomeMessageRules.FormatBiomeMessage`, `MessageHud.ShowMessage`, the static
  `Menu.IsActive()` pause check, `ArmorBiomeScore.RefreshPauseMessage`/`GetCachedBiomeMessage`,
  `Plugin.OnGUI` drawing the cached message through `GUI.Label` at `ArmorBiomePauseMessageX`/`Y` with the
  `ArmorBiomePauseMessageFontSize` style, the `ArmorBiomePauseMessageWidth` width and automatic word
  wrap kept, only while pause is active, and removing the short-lived
  `ArmorBiomePauseMessageLineLength` key on load, `ArmorBiomeLocalizedNames` in `[Scoring]` with
  default `Localized` and the three choices `BiomeOrder`/`English`/`Localized` through
  `AcceptableValueList<string>`, `ArmorBiomeConfig.GetBiomeNamesMode`, the legacy boolean migration
  (`true` -> `Localized`, `false` -> `BiomeOrder`, saved), `ArmorBiomeNameRules` mode normalization,
  `ArmorBiomeNonAggressiveMessage`/`ArmorBiomeAggressiveMessage` in `[Scoring]` with their
  `{biomes}` default templates, descriptions and
  `ArmorBiomeConfig.GetNonAggressiveMessage`/`GetAggressiveMessage` readers,
  `ArmorBiomeScore.FormatBiomeMessage` passing the templates and selecting
  `BiomeCatalog.GetEnglishBiomeName` or `BiomeCatalog.GetLocalizedBiomeName` from the option,
  `BiomeCatalog.GetEnglishBiomeName`/`GetEnglishBiomeNames`/`ParseEnglishBiomeNames` reading the
  `localization` asset, English column and `biome_` rows with fallback, the game `Localization` type
  in `assembly_guiutils.dll` (`instance`, `Localize(string)`), the `$biome_` key lookup with
  missing-key fallback, and no targeting writes. It also checks the enemy origin biome data path:
  `BaseAI.Awake` records the spawn position in the ZDO `spawnpoint` key, `ZDO.GetVec3` and
  `ZDOVars.s_spawnPoint` exist, `WorldGenerator.GetBiome(Vector3)` returns `Heightmap.Biome` with
  the expected biome values, `EnemyFear.GetOriginBiome` reads the ZDO spawn point with `GetVec3`,
  calls `WorldGenerator.GetBiome` and resolves the live biome name with `BiomeCatalog.GetBiomeName`,
  and both enemy log lines include its result. It also verifies `CrownRules` and `CrownEquipment`:
  `HelmetCrownofValheim` prefab matching, local `Inventory.GetEquippedItems` with
  `ItemDrop.ItemData.m_dropPrefab`, remote `ZDOVars.s_helmetItem` hash through
  `ObjectDB.GetItemPrefab`, the `FearRules.Input.TargetWearsCrown` gate,
  `ItemDrop.ItemData.m_dropPrefab` on the local equipped-items path, and the Crown guards on the
  four fear and retaliation patches (including the `FindEnemy` vanilla fallback, target drop,
  retaliation maintenance and attack logs) through `EnemyFear.IsActiveFor` and
  `EnemyFear.HasUncrownedPlayer`. It also checks the armor-change trigger: the seven declared
  Harmony patch targets include `Humanoid.EquipItem`, `Humanoid.UnequipItem` and
  `Player.SetLocalPlayer`, the equip and unequip postfixes call
  `ArmorBiomeScore.NotifyLocalArmorChanged`, the local-player postfix calls
  `ArmorBiomeScore.RequestLocalArmorRefresh`, the message and log checks read `_localArmorVersion`
  before `GetPlayerArmorResult`, `NotifyLocalArmorChanged` removes the cached result and the crown
  cache entry for armor items only and requests a refresh, `Update` calls
  `ConsumeLocalArmorRefresh` before the log and message checks and calls
  `RequestLocalArmorRefresh` after a config reload, `Awake` subscribes to
  `Config.SettingChanged`/`Config.ConfigReloaded` and requests one initial refresh, `OnDestroy`
  unsubscribes the events, the config event handlers request a refresh, and the message and log
  are not called from `Update` outside the pending branch. `GetEnemyBiome` caches the origin biome
  once without a time check and retries `Unknown` or position-based results.
- Loading chain checks against the Gale `dev` profile: the plugin has one valid `BepInPlugin` entry
  point deriving from `BepInEx.BaseUnityPlugin`, all 14 NCalc runtime dependency DLLs are embedded
  in `WeakEnemiesIgnoreYou.dll` as `WeakEnemiesIgnoreYou.Dependencies.<file>` manifest resources
  (`NCalc.Core`, `NCalc.Domain` and `System.Text.Json` from their netstandard2.0 package builds so
  they do not reference `System.ValueTuple`), and every assembly reference is either embedded or
  resolves with the same version in the profile and game folders. Each Debug build copies
  `WeakEnemiesIgnoreYou.dll`, its PDB and its MDB to `BepInEx\scripts\WeakEnemiesIgnoreYou`, removes
  stale files left by older builds, and removes the obsolete
  `BepInEx\plugins\_manual_install\WeakEnemiesIgnoreYou` folder. The scripts folder contains only
  the plugin DLL, PDB and MDB, and the profile has only one copy of `WeakEnemiesIgnoreYou.dll`. The
  Release package contains only the single plugin DLL under `plugins`. `DependencyResolver` loads
  missing dependencies from the embedded resources first and falls back to DLLs placed next to the
  plugin or in the BepInEx plugin/scripts folders. The plugin's GUID and name appear only once in
  the profile (the script copy), the deployed DLL hash equals the built DLL hash, the profile
  `ScoreFormula` equals the default formula, the profile `ScoreMethod` is a valid choice
  (`ScoreFormula` or `ArmorBiome`), the profile `ArmorBiomeMargin` is an integer from 0 to 10, those
  three entries are in the `Scoring` section with no legacy `ScoreFormula` in `General`, the profile
  `ExcludeBosses` and `ExcludeDungeons` are true, the profile `DetailedLogs` and
  `ArmorIngredientLogs` are booleans in the `Diagnostics` section, the profile `Commands` section
  has `CommandName` or the old command entries pending the next load migration, and a copy of the
  profile config run through the migration helpers removes the old entries while keeping
  `CommandName` or defaulting it, the profile `BiomeOrder` is a valid order against
  `AcceptedBiomes`, its description lists the accepted biome names and the profile `AcceptedBiomes`
  contains them, and the profile's Script Engine 11.1 plugin is configured to scan `BepInEx\scripts`
  recursively and loads plugins through `Chainloader.ToPluginInfo` and `GameObject.AddComponent`
  (confirmed by its IL and config). The log checks for the loaded plugin run once `LogOutput.log` is
  newer than the deployed plugin DLL and inspect the section after the latest
  `File WeakEnemiesIgnoreYou.dll changed.` marker, so an earlier failed load does not hide a later
  successful hot reload.

A separate .NET Framework 4.8 check compiled a small console program that loaded
`WeakEnemiesIgnoreYou.dll`, registered the same `AssemblyResolve` pattern as `DependencyResolver`
(reading `WeakEnemiesIgnoreYou.Dependencies.<name>.dll` resources with `GetManifestResourceStream`
and `Assembly.Load(byte[])`), created `NCalc.Expression` with the embedded `NCalc.Core`,
`NCalc.Domain` and `NCalc.Parser` assemblies and evaluated the default formula with armor 20, weapon
30 and level 1: it returned 50. The embedded `NCalc.Core`, `NCalc.Domain` and `System.Text.Json`
resources have the same SHA256 hashes as the netstandard2.0 files from the NuGet packages. Without
an `AssemblyResolve` handler, `NCalc.Parser` (netstandard2.0) asks for `System.Memory` 4.0.2.0 while
the embedded DLL is 4.0.5.0; loading the embedded assembly by simple name lets .NET Framework accept
it.

What these tests cannot prove: they do not execute the Unity/Mono runtime, so they cannot prove how
the enemy behaves in a live game. The single DLL was hot-reloaded in a live Valheim session on the
Gale `dev` profile: Script Engine loaded `orax.WeakEnemiesIgnoreYou` after the
`FormulaRules.Formula` field fix and wrote `Jungle` (added by BiomesJungle through BiomeManager)
into both the `BiomeOrder` description and `AcceptedBiomes`. A later hot reload of the `ArmorBiome`
build (`e9751a1b114db424464d8943b5e5215d74ffada03d209728c95d54790a2fe39f`) loaded the plugin without
a new exception, logged `ScoreMethod=ScoreFormula, ... ArmorBiomeMargin=1`, and migrated the config
file to the `[Scoring]` section. In that long-running process, hot reload still logged
`Invalid ScoreFormula` with a `TypeLoadException` because the earlier net462 NCalc assemblies (which
referenced `System.ValueTuple`) were already loaded; the embedded `NCalc.Core`, `NCalc.Domain` and
`System.Text.Json` use their netstandard2.0 builds. The later `DetailedLogs` build
(`3876ab3a8eabff63b83ce272cdcc699a98ca1079c78297f546ab3337ff4050a4`) hot-reloaded cleanly in the
same session, logged `DetailedLogs=False`, and the config gained the `[Diagnostics]` section with
`DetailedLogs = false`. With `DetailedLogs = true`, the live game then wrote the diagnostic line for
the 14 nearby Plains enemies, for example
`WeakEnemiesIgnoreYou diagnostic: Player(Clone) armor biome=DeepNorth rank=7 vs Goblin(Clone) origin=Plains rank=4 margin=1 method=ArmorBiome decision=fear reason=player is stronger.`
All observed nearby enemies stayed unalerted (`isAlerted=false`), matching the `fear` decision. No
diagnostic line was written after setting `DetailedLogs` back to `false` and changing
`ArmorBiomeMargin` from 1 to 2 and back to 1 (the log only showed the two config reload lines); the
config was restored to `DetailedLogs = false` and `ArmorBiomeMargin = 1`. The later
`ArmorIngredientLogs` build (`336749296592f32b12c0fdc1d89cfd86876de1609bef4812f13c8cea9f96bc7d`)
hot-reloaded cleanly in the same session, logged `ArmorIngredientLogs=False` at the end of the load
line, and added `ArmorIngredientLogs = false` to `[Diagnostics]` next to `DetailedLogs = false`.
Armor ingredient lines were not enabled live; their format and IL wiring are covered by tests. The
earlier separate-command build (`5c8b4d21022e232f062417e283d7a18eefec01356e4a0822b0f9c33a91ae43c3`)
hot-reloaded cleanly in the same session, registered `armorinfo` and `armoringredients`, logged the
old command values, and added `[Commands]` with those defaults; those commands were not executed
live. The single-command build (`8115dbb7ea34a5630c2dbdf6ceb1688a0f3fc43e367c9c4892ebc98bcafa8f3d`),
the testability refactor build (`cf88d023d8e96c21fd9a2e029fe7a6e0d900e0a40214c362182d5f9ec6177747`)
and the first scoring method separation build
(`f9cc2a44187f629a5f8ec88f6923387827ffeceb0e3f6b5cafa56f0c675180cf`) were built after the game
closed. The review build (`f350ffb223a9dbf83d71c10ebf6e2b3e6d7fbbba20e99a2b7352ecfa5a97884a`)
hot-reloaded cleanly in the live Gale `dev` session: Script Engine loaded the plugin, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` and the load line with `ScoreMethod=ArmorBiome`, registered the
`weakenemiesignoreyou` command, and migrated `[Commands]` to `CommandName = WeakEnemiesIgnoreYou`
without a patch exception. The biomes-subcommand build
(`2b522ea470d661320227713e876c33ca32625f2a6b7dedbed36b39cc3281d144`) hot-reloaded cleanly in the
same live Gale `dev` session: Script Engine loaded the plugin, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` and the load line with `ScoreMethod=ArmorBiome`, registered the
`weakenemiesignoreyou` command, and logged no patch exception. The armor-message build
(`a4dd6674ab34448c909bdd02f8c6c7a97b8d24863fe9be521985aa2c9ab5a7f0`) hot-reloaded cleanly in the
same live Gale `dev` session: Script Engine loaded the plugin, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` and the load line with `ArmorBiomeMessage=True` (with the live
`ArmorBiomeMargin=2` and the `Jungle` biome in `BiomeOrder`), and logged no patch exception; the
profile config gained `ArmorBiomeMessage = true` in `[Scoring]`. The on-screen message was not
observed live. The pause-overlay build
(`58e27f10721981b6ed439649a1d9f2c25b2a4d2f886dba17948cc91ede00b09e`) hot-reloaded cleanly in the
same live Gale `dev` session: Script Engine loaded the plugin, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` with `ArmorBiomeMessage=True`, and logged no patch exception;
the profile config gained `ArmorBiomePauseMessageX = 20` and `ArmorBiomePauseMessageY = 120` in
`[Scoring]`. The pause message display and live coordinate changes were not observed live. The
localized-names build (`ef148bd5d8537f247a738570f348b3cfba9b7d66f5ce459ad8eba8dacbb8b3bd`)
hot-reloaded cleanly in the same live Gale `dev` session: Script Engine loaded the plugin, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` and the load line with `ArmorBiomeMessage=True` and
`ArmorBiomeLocalizedNames=True`, and logged no patch exception; the profile config gained
`ArmorBiomeLocalizedNames = true` in `[Scoring]`. The localized on-screen message text was not
observed live; its formatting, config binding and IL wiring are covered by tests. The default-margin
build (`18bf6856f19681510df3cc7577ee70b0e5d8c73087122382dcf7652ae2b7c45d`) hot-reloaded cleanly in
the same live Gale `dev` session: Script Engine loaded the plugin, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` and the load line with `ArmorBiomeMargin=2` (the profile
already used `ArmorBiomeMargin = 2`), and logged no patch exception; the new default value is
covered by the config binding tests. The split-message-options build
(`d60a7d1448a668c19e97420ceec04219ceafddad5c4048131288d9a60503e952`) was produced after the game
closed, so it did not load live; at that time the profile config still had the legacy
`ArmorBiomeMessage = true` until a later live load migrated it to `ArmorBiomeChangeMessage` and
`ArmorBiomePauseMessage` (the migration and option wiring are covered by tests). The shortened
`ScoreFormula`-description build
(`4c9a0b755d64db85f5c57744bc43d836b296803550354b5b8d72a4915d79b651`) was also produced after the
game closed, so it did not load live; the description format is covered by the config IL tests. The
pause-message font-size build (`7b5b748fa2a901dcbee25b331e0cafb7e577d4caf2aae5c65f24c8867ae866fd`)
was also produced after the game closed, so it did not load live; `ArmorBiomePauseMessageFontSize`
(default `18`, `8` to `48` slider) was added to `[Scoring]` on a later live load, and its binding,
default, range and `OnGUI` style use are covered by tests. The biome-name-mode build
(`3c77bd96279bd40f14266c30f839f0dd039cb23f6803c1b2f1104d42a4f7b807`) was also produced while the
game was closed; a later live load migrated the profile's legacy boolean
`ArmorBiomeLocalizedNames = true` to `Localized` (the migration, name modes and English names are
covered by tests). The message-template build
(`b6df1cceec041f7465ff07741399062fe8daf4e771936ad54ad727c1b1b3e7d7`) hot-reloaded cleanly in that
live Gale `dev` session: Script Engine loaded the plugin, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` with `ArmorBiomeLocalizedNames=Localized`, and logged no patch
exception. The profile config gained
`ArmorBiomeNonAggressiveMessage = Non-aggressive biomes: {biomes}` and
`ArmorBiomeAggressiveMessage = Aggressive biomes: {biomes}` and no longer has the legacy
`ArmorBiomeMessage` key (a live load migrated it to `ArmorBiomeChangeMessage` and
`ArmorBiomePauseMessage`). The customized message text display was not observed visually live;
template replacement is covered by tests. The short-lived pause-line-length build
(`6af15b826b8087692a7284bd555fdb456f0c737479e5295618208c91eb166a5d`) hot-reloaded cleanly in that
live Gale `dev` session at 23:21:56. The pause-width build
(`536a5a2925b35376a916fbc457fac6f4028ca72d66e15972fcefd8d887315045`) hot-reloaded cleanly in that
live Gale `dev` session at 23:35:18: Script Engine reloaded the plugins, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.` with `ArmorBiomeLocalizedNames=Localized`, and logged no patch
exception. The profile config gained `ArmorBiomePauseMessageWidth = 1200` in `[Scoring]` and removed
the short-lived `ArmorBiomePauseMessageLineLength` key. The 4000-pixel width-limit build
(`801d31589a42e25638d389e8fecd36ec18c703ae37fc63610c8267f2ce513374`) hot-reloaded cleanly in that
live Gale `dev` session at 23:38:42: Script Engine reloaded the plugins, logged
`WeakEnemiesIgnoreYou 0.1.0 loaded.`, updated the `ArmorBiomePauseMessageWidth` description to
`Acceptable value range: From 100 to 4000`, kept the profile value
`ArmorBiomePauseMessageWidth = 2000` at that time, and logged no patch exception. The current
review-fixes build (`7f8bd0a35f5e619bff839f062bb10fe3f7f1e767c151abb90a386c4964aef371`) was produced
after the game closed and never loaded live; it adds fake-data armor tests, one content signature
for all index sources with a single scan, copied `ResolveBiomes` results, migrations that leave
missing keys untouched, and live message-setting signatures. The profile config now has
`ArmorBiomePauseMessageWidth = 1200`, and 1040 tests pass. The pause message display and width
changes were not observed visually live; the width option and the `OnGUI` wiring are covered by
tests. The command's `help`, `armorinfo`, `armoringredients` and `biomes` subcommands were not
executed live. Config migration runs against real BepInEx `ConfigFile` temporary files and a copy of
the profile config, and subcommand dispatch and output are covered by tests without launching the
game. A separate fresh headless Valheim process loaded only the same DLL from an isolated BepInEx
profile: startup logged `WeakEnemiesIgnoreYou 0.1.0 loaded.` and
`ScoreMethod=ScoreFormula, ... ArmorBiomeMargin=1` with no warning or error from the mod (no
`Invalid ScoreFormula`), and generated `[Scoring]` with `ScoreMethod = ScoreFormula` by default (the
default at that time; it is now `ArmorBiome`). A temporary diagnostic plugin (removed afterwards)
exercised `ArmorBiome` in the live Valheim session with real item prefabs, real `ObjectDB` recipes
and real `MonsterAI` creatures. The equipped Swamp chest (`ArmorIronChest`, Iron->Swamp) with two
BlackForest pieces (`HelmetBronze`, `ArmorBronzeLegs`, Bronze->BlackForest) selected Swamp (rank 2);
DeepNorth, AshLands, Mistlands and Meadows pieces left only in the inventory were ignored, and
unequipped armor only returned no biome (rank -1). With real `Greyling` origins, margin 1 made
Meadows and BlackForest enemies non-aggressive and Swamp aggressive, while margin 2 made only
Meadows non-aggressive. The same diagnostic matched the live equipped armor (Flametal chest and
legs, Crown of Valheim, Feather cape: DeepNorth, rank 7). All 15 runtime checks passed. The
temporary fake player and creatures were destroyed immediately and the live player was left
unchanged. A live diagnostic check was run for an earlier build (`d3869e96...`) on the Gale `dev`
profile with a temporary diagnostic plugin (removed after use):

- Player score 225 (Crown, Flametal chest and legs, Feather cape, Black Metal pickaxe): normal
  Goblin 205 feared and passive, Lox 320 not feared and targeting the player, level-2 Goblin 307.5
  and GoblinBrute 330 not feared.
- Player score 367 (Staff of Embers replacing the pickaxe): normal Goblins 205 and an unprovoked Lox
  320 stayed passive with `alerted=False targetsPlayer=False`. In the final snapshot at 22:19:14.682
  (Feather cape 1, Crown 50, Flametal chest 38, Flametal legs 38, Staff of Embers 240; armor 127,
  weapon 240, `modScore=367.0`), all 35 nearby hostiles up to GoblinBrute 330 stayed passive; the
  Lox and GoblinBrute that attacked earlier were retaliating after player hits.
- Player score 127 (armor only, no weapon): Goblin 205 and Lox 320 are stronger and aggressive.
- An intermediate snapshot at 22:18 with the gold two-handed FrostFire sword (286 + armor 127 = 413)
  also showed all nearby enemies passive.

A live retaliation check on the Gale `dev` profile with the prefix-only build
(`a2bb68f693311b8775b7ab12817bdf1cc6dad70bfab35214ad17bcf34989ef8d`, `ScoreMethod=ArmorBiome`)
confirmed the live behavior on 2026-12-17:

- A feared Goblin hit with SpearFlint (175 to 117.9 HP) logged
  `Goblin(Clone) [Meadows] will retaliate against Player(Clone).`, targeted `Player(Clone)` and
  logged attack 1, 2.2 s after the hit; `get_threats` reported `alerted=true targetsPlayer=true`.
- A 2-star Goblin with the third-party target `Troll(Clone)` logged `will retaliate` when hit,
  replaced its target with `Player(Clone)` and logged attack 1, 1.5 s after the hit. A feared Troll
  hit in the same session also logged
  `Troll(Clone) [Meadows] will retaliate against Player(Clone).`.
- After the fresh Goblin lost its target while owned and kept blind with debug fly, the target log
  changed to `targetCreature: NULL` and `get_threats` reported
  `alerted=false targetsPlayer=false targeted=false underAttack=false`. After leaving debug fly 7.45
  m away, `FindEnemy` kept `targetCreature: NULL` and no new retaliation or attack line was written.
- A lethal one-hit kill exposed a live-only bug: `IsDead()` is false in the `OnDamaged` prefix at
  the moment of a lethal hit, so the prefix still logged `will retaliate` for a killed enemy. The
  guard now also checks `self.GetHealth() <= 0f`; the rebuilt DLL was hot-reloaded and a fresh
  Goblin one-shot with `THSwordGold_FrostFire` logged no retaliation line. The IL test now checks
  the extra `GetHealth` guard.
- A tamed 2-star Lox hit with `KnifeButcher` (3000 to 2160.565 HP) logged no retaliation line.
- A Dverger hit with SpearFlint logged `will retaliate`: `Character.Damage` calls
  `BaseAI.AggravateAllInArea` before `OnDamaged`, so `BaseAI.IsEnemy(Dverger, Player)` is already
  true through `IsAggravated` at the prefix. An aggravated neutral is hostile to the player; the
  `!BaseAI.IsEnemy` guard remains covered by IL checks.

No unprovoked attack by a feared enemy was observed, so no behavior change was needed. The live
checks below were recorded for earlier builds and are kept as history.

With the earlier passive-hit build (`35a44ec8...`), a live session on the Gale `dev` profile
(`LogOutput.log`, lines 1370-1389) showed a GoblinBrute hit by the stronger Crowned player logging
`GoblinBrute(Clone) remains passive after hit by Player(Clone).` (line 1371), staying with
`target=null alerted=False inAttack=False` through three hits (lines 1372-1374) with no retaliation
or Crown bypass line; an equal/stronger enemy with `crown=True playerScore=50.0 enemyScore=450.0`
(line 1384) targeted, attacked and hit the player (`attackSeen=True hitSeen=True`, lines 1385-1386).
The test equipment and nearby creatures were restored afterwards (lines 1387-1389).

A later live check on the same profile with DLL `8cd2aaa6...` confirmed the stable enemy score after
the fix loaded (`Enabled=True, ExcludeBosses=True`): for a player at 127.0, a Goblin scored 205.0
both without an equipped weapon and with its weapon equipped, a level-2 Goblin scored 307.5,
GoblinBrutes scored 330.0 and 450.0, and a Lox scored 320.0. The temporary diagnostic plugin was
removed afterwards and the mod reloaded cleanly.

A live combat test on the same profile with the earlier passive-hit DLL `8cd2aaa6...` exercised the
earlier reported case; it describes the behavior before the retaliation change. The player (score
225.0 with Crown of Valheim, Flametal chest and legs, Feather cape and Black Metal pickaxe) started
a real melee attack against an armed Goblin (score 205.0): the target's HP fell from 175.0 to 30.7
and the mod logged `Goblin(Clone) remains passive after hit by Player(Clone).` An armed target and a
witness Goblin with its weapon stowed both scored 205.0 and both stayed
`shouldFear=True isFeared=True target=null alerted=False inAttack=False`. During the 4-second combat
window, all 7 to 8 nearby Goblins stayed feared with `targetingPlayer=0 inAttack=0 anomalies=0`; the
DoAttack counters for `Goblin(Clone)` stayed at 0, and no `DoAttack` was logged in the observing
window. The test restored the witness weapon, unequipped the five test items with their original
durability, restored stamina and position, healed 8 damaged Goblins to full HP and removed both
temporary plugins; the profile reloaded cleanly with only the mod loaded. The two GoblinBrutes and
two Lox moved out of the arena were also returned to their logged original positions, and the
character and world saves were written with the player back at `(344.05, 61.97, -3155.56)`, no
equipped test items and all nearby damaged Goblins healed.

Use `--game-assembly <path>`, `--mod-dll <path>` or `--profile <path>` to override the default
paths. The default profile is `C:\Users\a\AppData\Roaming\com.kesomannen.gale\valheim\profiles\dev`.

## Armor biome ingredient index

For each equipped armor piece, the mod reads the recipe with `ObjectDB.GetRecipe` and checks its
non-upgrader resource requirements (`m_upgraderResource` entries are skipped) to collect the
ingredient prefab names of the equipped pieces. A dynamic ingredient index built lazily from the
running game data then resolves each ingredient: open-world sources come from `ZoneSystem`
vegetation prefabs, `SpawnSystemList` spawns (creature drops and fish catches), `Plant` grown
prefabs, `Beehive` honey items and the drops and sources of their prefabs (`CharacterDrop`,
`Pickable`, `Fish`, `TreeBase`, `TreeLog`, `MineRock`, `MineRock5`, `Destructible`,
`DropOnDestroyed` and `Container`); recipes come from `ObjectDB.m_recipes` and station conversions
from the `Smelter`, `Fermenter` and `CookingStation` conversions (smelting, cooking, windmill, eitr
refinery and similar pieces). Conditional multi-biome spawners and disabled spawners are ignored. An
ingredient found in several biomes keeps the lowest biome in `BiomeOrder`; six location-only vanilla
ingredients (`BoneFragments`, `CrownJewel`, `Fish4_cave`, `GoldOre`, `TrophyCultist` and
`WolfHairBundle`) use a small fallback because their only prefabs are on-demand dungeon or location
assets, not always-loaded open-world data. Unknown ingredients are ignored. The highest biome among
all ingredient biomes of all equipped armor pieces is retained according to `BiomeOrder`. The index
is rebuilt when the `ObjectDB`, `ZNetScene` or `ZoneSystem` instance or the recipe, prefab or
vegetation counts change, when `RequestIndexRebuild()` was called (config reload, biome catalog
change or console command report), or when the signature of the cached source components changes;
armor changes never scan or rebuild it. The full `FindObjectsOfTypeAll` scan runs only for the
first build, an instance or count change and an explicit rebuild request.
Resolved biome sets are returned as copies, so callers cannot modify the index cache.

## Biome order discovery

Accepted names are generated at runtime from the game's live biome list (`Heightmap.Biome`), so
vanilla biomes and biomes added by mods are both accepted. Mods that add custom biomes (for example
Expand World Data or mods using its API) patch the enum lookups used by the game, and the mod reads
those lookups. Mods that use Marlthon's BiomeManager (for example BiomesJungle, which adds the
`Jungle` biome) keep their custom biomes in a separate registry that does not change
`Enum.GetNames`; the mod reads that registry too and uses the biome display name (`Jungle`, not the
internal id `sagaland`). Composite flags (`All`, `Land`) and `None` are excluded. The read-only
`AcceptedBiomes` config entry carries a local `ReadOnly` ConfigurationManager tag recognized by
ConfigurationManager (shudnal's fork); manual edits to its value in the config file are overwritten
by the mod.

## Configuration legacy migrations

Settings created by older versions in `[General]` (`ScoreFormula`, `BiomeOrder` and
`AcceptedBiomes`) are moved to their new sections on load; the old separate `[Commands]` entries
`ArmorInfoCommand` and `ArmorIngredientsCommand` are removed on load. The old `[Scoring]` entry
`ArmorBiomeMessage` is replaced on load by `ArmorBiomeChangeMessage` and `ArmorBiomePauseMessage`,
both keeping its value, and removed. The old boolean `ArmorBiomeLocalizedNames` value is migrated on
load: `true` becomes `Localized` and `false` becomes `BiomeOrder`. Legacy migrations inspect the
config file first: a missing legacy key is never created and does not cause a config save.

## Logs reference

Logs are separated by category prefix: `WeakEnemiesIgnoreYou diagnostic: ` for decision diagnostics
and `WeakEnemiesIgnoreYou armor: ` for armor ingredient details. Future log families should use
their own `WeakEnemiesIgnoreYou <category>: ` prefix.

- With `DetailedLogs` enabled (default `false`), each change of the fear or retaliation decision for
  a player target writes one line:
  `WeakEnemiesIgnoreYou diagnostic: <player> armor biome=<biome> rank=<rank> vs <enemy> origin=<biome> rank=<rank> margin=<margin> method=ArmorBiome decision=<decision> reason=<reason>.`
  With `ScoreFormula`, ` score=<player score>` is added after the player rank and
  ` score=<enemy score>` after the enemy rank. `<decision>` is `fear`, `retaliation` or
  `vanilla aggressive`. The reason states the rule that decided it (for example
  `player is stronger`, `targets attacker while player is stronger`, `player score not higher`,
  `armor margin not reached`, `unknown armor biome`, `unknown enemy origin biome`, `mod disabled`,
  `boss excluded`, `dungeon excluded` or `Crown of Valheim equipped`). A missing player armor biome
  prints `none`, a missing enemy origin biome prints `Unknown`, and unknown ranks print `-1`. The
  line is written only when its text changes for that enemy/player pair, and again after
  `DetailedLogs` is turned off and back on; no line is written while the option is `false`. The
  diagnostic only reads state and writes a log line, so it never changes targeting or the decision.
- With `ArmorIngredientLogs` enabled (default `false`), each change of the equipped armor
  calculation for a player writes one line per equipped armor piece and one summary line, using the
  `WeakEnemiesIgnoreYou armor: ` category prefix:
  `WeakEnemiesIgnoreYou armor: <player> piece=<piece> biome=<biome> ingredients=[<ingredient>=<biome>, ...].`
  `WeakEnemiesIgnoreYou armor: <player> armor biome=<biome> rank=<rank> pieces=[<piece>=<biome>, ...].`
  The piece line lists each recipe ingredient with the biome retained for it and the highest biome
  of the piece; the summary lists the final armor biome, its rank in `BiomeOrder` and each equipped
  piece with its biome. Ingredients and pieces are sorted case-insensitively; a missing piece or
  ingredient biome prints `none` and an empty equipment summary prints `rank=-1 pieces=[]`. The
  local player is checked after an armor change, a config reload or setting change, the local
  player spawn, a biome order change or plugin startup, so equipment changes appear without an
  enemy nearby; remote players are also logged when their armor is calculated for a fear check.
  Lines are written only when the result changes for that player, and again after the option is
  turned off and back on; no line is written while the option is `false`. The option only reads
  state and writes log lines, so it never changes targeting or the decision.
- `<enemy> [<biome>] will retaliate against <player>.` is written when an enemy starts retaliating
  after a player hit.
- `<enemy> [<biome>] attacked <player> during retaliation (attack <n>, <seconds> s after hit).` is
  written for each successful attack against that player while the enemy still targets them. The
  seconds are measured from the latest hit by the player.
- `<biome>` is the origin biome of the enemy: the mod reads the spawn position stored by the game in
  the ZDO (`spawnpoint`) and calls `WorldGenerator.GetBiome` for that position. The name comes from
  the game's live biome list (`Enum.GetName` on `Heightmap.Biome`), so modded biome names are shown
  when a mod exposes them; otherwise the numeric enum value is used. It is `Unknown` when the world
  generator is not available or the biome is `None`. An enemy that follows a player into another
  biome keeps the biome where it spawned.
- `Invalid ScoreFormula: <error> Falling back to the default formula.` is written when the
  configured player formula cannot be compiled.
  `Invalid EnemyScoreFormula: <error> Falling back to the default formula.` is written when a
  separate enemy formula cannot be compiled.
- `Invalid BiomeOrder: <error> Falling back to the default order.` is written when the configured
  biome order is invalid.
- `Biome list changed. BiomeOrder=<effective order>` is written when the biome names known to the
  game change (for example when a biome mod loads its names) and that changes the effective order.

## Console command implementation

One optional command is registered in Valheim's console (`Terminal.commands`), using
`Terminal.ConsoleCommand`. The command works without developer commands enabled, recomputes the
current equipment immediately and prints to the in-game console and the BepInEx log. Changing the
command name reloads the command registration; a name already used by another command is not
registered and logs a warning. The command only reads the armor calculation and never changes
targeting.

## Performance

- The config file is watched with a `FileSystemWatcher` instead of being polled every second on
  the main thread. `Awake` calls `StartConfigWatcher` after the baseline `_configWriteTimeUtc`
  read. It watches the directory of `Config.ConfigFilePath` (`Filter = "*"`,
  `IncludeSubdirectories = false`) and subscribes `OnConfigFileEvent` to Changed, Created and
  Deleted, `OnConfigFileRenamed` to Renamed and `OnConfigWatcherError` to Error. The handlers run
  on a background thread, touch no Unity or BepInEx API, keep only events whose `Name` or
  `OldName` matches the config file name (`IsConfigFileName`, ordinal ignore case) and set
  `_configFileChangePending` with `Interlocked.Exchange`. `StartConfigWatcher` sets the pending
  flag once after enabling the watcher so the first `Update` compares the timestamp once and sees
  a change made between the baseline read and the watcher start. `OnConfigWatcherError` treats an
  `InternalBufferOverflowException` (events dropped while the watcher keeps running) as
  non-fatal by setting only the pending flag so the timestamp comparison catches up; any other
  error (or null event arguments) sets `_configWatcherFailed` and the pending flag.
  `Plugin.Update` each frame calls `ConsumeConfigFileChange()`: with an active watcher it only
  reads and clears the pending flag through `Interlocked.Exchange` (no disk access), and only a
  pending flag makes `Update` read `ReadConfigWriteTimeUtc` once and call `Config.Reload()` when
  the timestamp differs from `_configWriteTimeUtc`, so the mod's own config writes (`AcceptedBiomes`
  saves) and repeated events from one save do not trigger a reload. When `_configWatcherFailed`
  is set, `ConsumeConfigFileChange()` calls `DisposeConfigWatcher`, logs `Configuration file
  watcher stopped after an error, using the periodic check instead.` and switches to the polling
  fallback: `ConsumeConfigFileChange()` compares `Time.unscaledTime` with `_nextConfigCheckTime`
  and returns true at most once per `ConfigCheckInterval` (1 s), which keeps the previous
  timestamp poll. The same polling fallback runs when the watcher cannot start (missing path or
  exception; `StartConfigWatcher` logs `Could not watch the configuration file, using the
  periodic check instead: <message>` and leaves `_configWatcher` null). `OnDestroy` calls
  `DisposeConfigWatcher`, which stops raising events, removes the handlers and disposes the
  watcher. Config reload applies on the next `Update` after the file change when the watcher is
  active, or lags up to 1 s in the polling fallback. The biome catalog poll
  (`RefreshBiomeOrderIfCatalogChanged`) still runs every `BiomeRefreshInterval` (15 s); `Awake`
  sets `_nextConfigCheckTime` and `_nextBiomeRefreshTime`.
- The armor message and armor log are event-driven. `Plugin.Update` each frame only reads the
  single `ArmorBiomeScore.ConsumeLocalArmorRefresh()` boolean; it checks no activation, settings,
  armor version or armor result while the flag is false. The pending flag is set by
  `ArmorBiomeScore.RequestLocalArmorRefresh()` from: local armor equip/unequip
  (`NotifyLocalArmorChanged` via the `Humanoid.EquipItem`/`Humanoid.UnequipItem` postfixes),
  config reload and setting change (`Config.ConfigReloaded` and `Config.SettingChanged` handlers in
  `Awake`, plus the successful reload block in `Update`), local player spawn
  (`Player.SetLocalPlayer` postfix), a change of the `ActiveOrder` array reference in the 15 s biome
  catalog poll, and plugin startup (`Awake`). Multiple events in one frame, including the internal
  unequip of an old piece during an armor swap, coalesce into one refresh with the final
  equipment. The pause overlay text is recomputed only by `RefreshPauseMessage` in that pending
  branch; `Plugin.OnGUI` only reads `GetCachedBiomeMessage` while the pause menu is active, without
  checking pause activation, reading the armor result or formatting on each repaint.
- When the flag is true, `ShowArmorMessageIfEnabled` compares the message generation, the local
  `_localArmorVersion` and the `ArmorBiomeConfig.GetChangeMessageSignature()` reference stored in
  the per-player `ArmorMessageState` (`Generation`, `ArmorVersion`, `SettingsSignature`) and
  returns before calling `GetPlayerArmorResult` when all three are unchanged.
  `ArmorBiomeConfig.ReuseEqualOrder` keeps the same `ActiveOrder` array when the parsed order has
  the same entries, so a config reload that does not change `BiomeOrder` keeps the cached settings
  signature and `CanReuseLocalResult` can reuse the cached armor result. A no-change config reload
  or active-state event therefore does not recompute the message or the armor result.
  `ShowArmorMessageIfEnabled` requests the pending refresh again when `MessageHud.instance` is null,
  so the event retries on the next Update instead of being dropped. `GetChangeMessageSignature`
  caches its joined string and rebuilds it only when the margin, raw `ArmorBiomeLocalizedNames`
  value, a message template or the `ActiveOrder` array reference changes.
  `LogArmorDetailsIfEnabled` entry point uses the same pattern with `ArmorLogState` (`Generation`,
  `ArmorVersion`, `Order`).
- `NotifyLocalArmorChanged(character, item)` returns for remote players. For the local player it
  removes the local entry from `GearScore` (`GearScore.Invalidate(player)`) for any equipped or
  unequipped item, including weapons and null items. For armor items it also increments
  `_localArmorVersion`, removes the local player entry from `ArmorBiomeScore.Cache`, calls
  `CrownEquipment.Invalidate(player)` so the next `IsActiveFor` reads the current Crown of Valheim
  state instead of the scoring cache, and requests the pending refresh. Non-armor items then stop.
  The two Harmony postfixes on `Humanoid.EquipItem` and `Humanoid.UnequipItem` call it. The
  `Player.SetLocalPlayer` postfix requests the same pending refresh so a world load or plugin
  reload shows the message once, and the config event handlers do the same when `Enabled`,
  `ScoreMethod`, the message options or another mod setting changes in memory.
- `ArmorBiomeScore.GetIngredientIndex` keeps the cheap reference/count checks on every call.
  An armor change does no index work: `_indexArmorVersion` is removed and `_localArmorVersion`
  only drives the armor message and log state. The full source scan (`FindIndexSources`: one
  `Resources.FindObjectsOfTypeAll<MonoBehaviour>()` pass for smelters, fermenters, cooking
  stations, spawn lists, plants and beehives) runs only on the first build, a changed object
  instance or count, or an explicit `RequestIndexRebuild()` (config reload, biome catalog change,
  console command report). The resulting component arrays stay cached and `GetCachedSourceSignature`
  rebuilds the signature string from them (a few dozen components, no Unity scan); the index is
  rebuilt from those cached arrays only when the signature differs, so
  in-place edits of conversions, spawners, plants or beehives are still detected without a new
  scan.
- `BiomeRules.GetRank` uses `NormalizedEquals`, an allocation-free comparison that ignores outer
  whitespace, inner spaces, hyphens and underscores and matches case-insensitively, instead of
  building normalized strings on every rank lookup. `HasNameText` keeps the previous behavior
  that a biome name with no name character (for example `"-_-"`) has rank -1.
- `ScoringConfig.ResolveCurrentMethod` caches the resolved `IScoringMethod` until the
  `ScoreMethod` value changes.
- `EnemyFear.BuildInput` reads `Enabled.Value` and `CrownEquipment.IsEquipped(player)` once into
  locals and sets `TargetWearsCrown = crown` and
  `IsRetaliating = enabled && !crown && IsRetaliatingCore(ai, player)`. The public `IsRetaliating`
  keeps the `IsActiveFor(attacker)` gate and then calls `IsRetaliatingCore`, which checks the
  `Retaliations` table, `Attacker` and `GetTarget`; `BuildInput` therefore does not read `Enabled`
  or the crown twice through `IsActiveFor`.
- `ArmorBiomeScore.GetPlayerRank` returns the rank cached in `PlayerArmorResult.Rank`, and
  `GetEnemyRank` returns the rank cached in `EnemyBiomeCache.Rank` while the `ActiveOrder` array
  reference is unchanged, so the targeting path no longer runs `BiomeRules.GetRank` over the order
  on every fear evaluation.
- `GearScore.CollectInputs` walks `Inventory.GetAllItems()` once with no temporary list or LINQ
  pipeline (`m_equipped` for equipped armor/weapon, `m_gridPos.y == 0` for the hotbar weapon
  fallback). `FormulaRules.Formula` uses a direct double-precision arithmetic path for the two
  default formulas instead of NCalc parameter boxing and evaluation; custom formulas keep the NCalc
  path.
- `BiomeCatalog.GetBiomeDataField` caches the reflected static `BiomeData` field per manager type,
  and the `Update` biome catalog refresh period is 15 s (`BiomeRefreshInterval`).
- `EnemyFear.LogDiagnosticIfEnabled` stores a snapshot of every displayed diagnostic value per
  enemy/player pair and skips building the context and formatting the line when the generation and
  all displayed values are unchanged; only `IScoringMethod.GetDiagnosticScores` (cached gear scores
  for ScoreFormula, constants for ArmorBiome) runs on each call while `DetailedLogs` is enabled.
- The Debug build and the full test suite (1212 tests passed, 0 failed) cover these changes; no
  live game session was run for this performance set.
- `Patches.MonsterAI_UpdateTarget_DropFearedTarget.Prefix` returns before the crown check and
  `EnemyFear.IsFeared` when the current target is not a `Player`, so monster-vs-monster targets
  skip the fear evaluation; player targets still run the full evaluation every frame.
- `EnemyFear.GetOriginBiome` still calls `GetComponent<ZNetView>()`, `ZDO.GetVec3`, `ZDO.IsValid`
  and `WorldGenerator.GetBiome` (fixed by the patch IL tests); `ArmorBiomeScore.GetEnemyBiome`
  caches the resolved origin biome once per enemy in the weak-keyed `EnemyCache` without a time
  check, so the lookup runs once per enemy lifetime (and again only while the biome is `Unknown` or
  no ZDO spawn point is stored). `EnemyFear.HasFixedSpawnPoint` adds one ZDO spawn point presence
  check on that first resolution.
- The Debug build with these changes hot-reloaded cleanly in the live Gale `dev` session
  (`WeakEnemiesIgnoreYou 0.1.0 loaded.`, `Registered console command`, no patch exception). Steady
  Lag Meter windows after the reload show about 59.7 fps; the per-mod share was not isolated (the
  `scripts: Script Engine` line covers every script plugin).
- Live check in the Gale `dev` profile (2026-12-24 22:40, world `test1`, Debug DLL copied to
  `BepInEx/scripts/WeakEnemiesIgnoreYou`): `LogOutput.log` shows the Script Engine plugin load,
  `WeakEnemiesIgnoreYou 0.1.0 loaded.` and no patch exception. Equipping and unequipping
  `ArmorWolfChest` through the Valheim MCP `equip_item`/`unequip_item` tools (which call
  `Humanoid.EquipItem`/`UnequipItem`) refreshed the armor ingredient log when it was temporarily
  enabled (3 pieces, 4 pieces, 3 pieces) and showed the top-left biome message again after the
  unequip (`Non-aggressive biomes: Meadows, Black Forest` / `Aggressive biomes: Swamp, Mountain,
  Plains, Mistlands, Ashlands, Deep North`). The four equipped pieces (`ArmorWolfChest`,
  `HelmetDrake`, `CapeWolf`, `ArmorWolfLegs`), player position and health were restored, and the
  profile config file was restored byte for byte (`ArmorIngredientLogs = false`). The enemy origin
  biome cache was not observed separately in game.
- Live check of the event-driven message build in the Gale `dev` profile (2026-12-24 23:20, world
  `test1`, Debug DLL `2363d6bb...a6260`): `LogOutput.log` shows the plugin load and
  `WeakEnemiesIgnoreYou 0.1.0 loaded.` with no patch exception. `unequip_item ArmorWolfChest`
  through the Valheim MCP tool showed the top-left message on screen (`Non-aggressive biomes:
  Meadows, Black Forest` / `Aggressive biomes: Swamp, Mountain, Plains, Mistlands, Ashlands, Deep
  North`). Editing `ArmorBiomeMargin` in the profile config file made `Update` log
  `Configuration reloaded...` within the 1 s config poll, and the on-screen message showed the new
  groups for margin 0 (`Non-aggressive biomes: Meadows, Black Forest, Swamp, Mountain` /
  `Aggressive biomes: Plains, Mistlands, Ashlands, Deep North`) with no armor change. Toggling
  `ArmorIngredientLogs` from `false` to `true` by config edit, again with no armor change, wrote the
  five `WeakEnemiesIgnoreYou armor:` lines (four pieces and the summary), confirming that the
  config reload requested the pending refresh. The initial world-load message from the
  `Player.SetLocalPlayer` hook was not captured on screen (biome banner and message timing), and a
  Crown of Valheim equip or unequip was not exercised in game. The four equipped pieces
  (`ArmorWolfChest`, `HelmetDrake`, `CapeWolf`, `ArmorWolfLegs`), player health and the profile
  config file (`ArmorIngredientLogs = false`, `ArmorBiomeMargin = 2`, byte for byte) were restored,
  and Valheim was closed.
- Live check of the final build with the pause cache, HUD retry and order reuse (2026-12-24 23:35,
  world `test1`, Debug DLL `eafa4d9a...`): `LogOutput.log` shows the plugin load and
  `WeakEnemiesIgnoreYou 0.1.0 loaded.` with no patch exception. No armor or config event happened
  before the pause menu was opened, and the pause overlay showed the cached message
  (`Non-aggressive biomes: Meadows, Black Forest` / `Aggressive biomes: Swamp, Mountain, Plains,
  Mistlands, Ashlands, Deep North`), confirming that the `Player.SetLocalPlayer` pending refresh
  filled the pause cache at world load. `unequip_item ArmorWolfChest` through the Valheim MCP tool
  was confirmed by `get_inventory` (`ArmorWolfChest` not equipped, three armor pieces equipped); the
  top-left chest message itself was not captured in that run because of screenshot timing. While
  the pause menu stayed open, editing `ArmorBiomeMargin` from 2 to 0 logged `Configuration
  reloaded...` and the pause overlay changed to the margin 0 groups (`Non-aggressive biomes:
  Meadows, Black Forest, Swamp, Mountain` / `Aggressive biomes: Plains, Mistlands, Ashlands, Deep
  North`) without reopening the menu, confirming that the pending refresh updates the pause cache
  while paused. The four equipped pieces, player health and the profile config file (byte for byte)
  were restored, and Valheim was closed.
- Live check of `ScoringCacheDuration` (2026-12-24 23:57, world `test1`, Debug DLL `77e78adf...`):
  `LogOutput.log` shows `WeakEnemiesIgnoreYou 0.1.0 loaded.` with no patch exception, the load line
  contains `ScoringCacheDuration=1`, and the first load added `ScoringCacheDuration = 1` to the
  profile config. In game, editing the profile config from 1 to 0.25 logged `Configuration
  reloaded... ScoringCacheDuration=0.25` within the 1 s config poll. Editing it from 0.25 to 0.01
  clamped it to `ScoringCacheDuration=0.05` in both the reload log and the saved config value,
  confirming the 0.05 to 10 runtime clamp. The pause overlay still showed the cached biome message
  (`Non-aggressive biomes: Meadows, Black Forest` / `Aggressive biomes: Swamp, Mountain, Plains,
  Mistlands, Ashlands, Deep North`) after the cache-clear change. Restoring the profile config
  removed the new key, and the still-running session kept the previous in-memory value after the
  reload; the restored config is byte for byte identical and Valheim was closed. The actual 1 s
  cache expiry timing during combat, the `ScoreFormula` and `CrownEquipment` cache delays in game,
  and the ConfigurationManager slider rendering were not observed (binding, range, call sites and
  clamping are covered by the IL tests).
- Live check of the rebuilt Debug DLL from commit `ac65a31` in the Gale `dev` profile
  (2026-12-25 10:11-10:21, world `test1`, SHA256 `cfbee7f6...`): `LogOutput.log` shows
  `WeakEnemiesIgnoreYou 0.1.0 loaded.` with no patch exception, the load line contains
  `ScoringCacheDuration=1`, and the first load added `ScoringCacheDuration = 1` to the profile
  config. The pause overlay at world load showed the cached message (`Non-aggressive biomes:
  Meadows, Black Forest` / `Aggressive biomes: Swamp, Mountain, Plains, Mistlands, Ashlands,
  Deep North`). Editing `ArmorBiomeMargin` from 2 to 0 while the pause menu stayed open logged
  `Configuration reloaded... ArmorBiomeMargin=0` and the overlay showed the margin 0 groups
  (`Non-aggressive biomes: Meadows, Black Forest, Swamp, Mountain` / `Aggressive biomes: Plains,
  Mistlands, Ashlands, Deep North`) without reopening the menu. Editing `ScoringCacheDuration`
  from 1 to 0.25 (with `ArmorBiomeMargin` back to 2 in the same edit) logged
  `Configuration reloaded... ScoringCacheDuration=0.25, ... ArmorBiomeMargin=2`; editing it from
  0.25 to 0.01 clamped it to `ScoringCacheDuration=0.05` in the reload log and the saved config.
  `unequip_item ArmorWolfChest` changed `weakenemiesignoreyou scorevalues` from `armor=61` to
  `armor=41` with three armor pieces, and equipping the chest again restored the four pieces;
  the top-left armor change message was not captured in the screenshots. With a temporary
  `ScoreMethod = ScoreFormula` and `ScoringCacheDuration = 10`, `weakenemiesignoreyou scores`
  showed player score 211, then 422 after equipping `THSwordGold_FrostFire`; the log shows two
  Digi's Lag Meter `over 10 s` reports between the two calls, so more than 10 s passed and the
  cache could have expired naturally. The live check of the non-armor `GearScore.Invalidate`
  path is therefore inconclusive and stays covered only by the IL tests. Restoring the config
  file while the session ran reloaded `ScoreMethod=ArmorBiome` and the file was rewritten with
  `ScoringCacheDuration = 10` (the in-memory value); the config was restored again after Valheim
  closed and matches the backup byte for byte (SHA256 `3be8d667...`, no `ScoringCacheDuration`
  key). The four armor pieces were restored and yaw was unchanged (335.073); health stayed 1, and
  `goto` returned the player to the original X/Z (-3822.6, -4357.3); the player settled at
  Y 43.5 instead of the original 46.4. Valheim was closed.
- Valheim Performance Monitor 1.0.2 Diagnose run in the Gale `dev` profile (2026-12-25 18:20
  local, world `test1`, character `test`, Debug DLL loaded by Script Engine from
  `BepInEx/scripts/WeakEnemiesIgnoreYou`, 60 s, 3600 frames): 60.00 FPS average (VSync 1),
  min/max 59.80/60.06, 0 hitches, game log 0 errors/warnings/exceptions; CPU main 6.37 ms (p99
  8.69, max 12.38), CPU render 2.06 ms, GPU 12.91 ms (p99 15.90, max 17.74) with 10.29 ms
  waiting for the GPU or VSync (GPU-bound likely); Scripts Update 1.18 ms, FixedUpdate 1.03 ms,
  LateUpdate 0.44 ms; 32.7 KB/frame allocated, 3 GCs with pauses up to 0.02 ms. The census
  listed 16 Goblin (14 near), 3 GoblinArcher (3 near), 3 Deathsquito, 1 Player and 29
  `vfx_player_hit` near objects, and `diagnose.csv` counted 147 `Player.OnDamaged` calls, so the
  fear check ran with the player under attack. VPM did not probe WeakEnemiesIgnoreYou: Diagnose
  covers assemblies in the `BepInEx/plugins` and `BepInEx/patchers` directories
  (`loadedModAssembliesScope`), and a Script Engine mod loaded from `BepInEx/scripts` is absent
  from the 23-mod Diagnose table and `diagnose.csv`; in the per-mod Diagnose data it appears
  only as 7 `patches.csv` rows (`BaseAI.FindEnemy()` prefix with `can_skip=1`, three postfixes
  flagged shared, no transpiler), so VPM does not attribute time or allocations to it. VPM's
  notices were the GPU/VSync wait, 4 game methods rewritten by more than one mod via
  transpilers (Zen.ModLib, ZenUI, Jotunn, Server Devcommands; none from this mod) and F8 shared
  with Test2 (see `summary.txt`). Measuring this mod with Diagnose would need a test run with it
  loaded as a regular plugin from `BepInEx/plugins` and the `BepInEx/scripts` copy removed to
  avoid a duplicate GUID.
- Valheim Performance Monitor Diagnose trial setup in the Gale `dev` profile (2026-12-25, game
  closed, before relaunch): to let Diagnose probe WeakEnemiesIgnoreYou as a regular plugin, the
  Debug DLL loaded in the 18:20 Diagnose session (SHA256
  `84c609514532000dd77981d41735d6b433e351c5649c2492777d41e390e2104b`, built 18:09) was copied
  with its PDB and MDB to `BepInEx/plugins/WeakEnemiesIgnoreYou`, and the
  `BepInEx/scripts/WeakEnemiesIgnoreYou` folder was moved to
  `BepInEx/_vpm_trial/WeakEnemiesIgnoreYou`, so Script Engine no longer loads the mod and the
  GUID `orax.WeakEnemiesIgnoreYou` appears once; the profile config
  `BepInEx/config/orax.WeakEnemiesIgnoreYou.cfg` is unchanged. Restore after the trial: delete
  `BepInEx/plugins/WeakEnemiesIgnoreYou` and move `BepInEx/_vpm_trial/WeakEnemiesIgnoreYou` back
  to `BepInEx/scripts/WeakEnemiesIgnoreYou`, then remove the empty `BepInEx/_vpm_trial` folder. Do
  not run a Debug build during the trial: the post-build step would recreate
  `BepInEx/scripts/WeakEnemiesIgnoreYou` and cause a duplicate-GUID load failure.
  `ProfileVerificationTests` expect the script layout and fail while this setup was in place.
- Valheim Performance Monitor Diagnose trial run with WeakEnemiesIgnoreYou loaded as a regular
  BepInEx plugin in the Gale `dev` profile (2026-12-25 19:07 local, world `test1`, Debug DLL SHA256
  `84c60951...`, 60 s, 3600 frames, folder
  `2026-12-25/180728-359-ef9bf46e321648409ae3ebbd15ade81a`): `LogOutput.log` shows
  `[Info   :   BepInEx] Loading [WeakEnemiesIgnoreYou 0.1.0] (orax.WeakEnemiesIgnoreYou)` at
  startup and the mod's `WeakEnemiesIgnoreYou 0.1.0 loaded.` line, with no duplicate-GUID, load or
  patch error. A first manual Diagnose attempt stopped after 0.7 s (`insufficient_duration`).
  Result of the 60 s run: 60.00 FPS average (min/max 59.83/60.06), 0 hitches, run log 0 errors/
  warnings/exceptions; CPU main 6.72 ms, render 2.15 ms, GPU 14.29 ms with 9.94 ms waiting for
  the GPU or VSync (GPU-bound likely); 22.8 KB/frame allocated, 3 GCs with pauses up to 0.003 ms;
  896 draw calls, 1202 scene instances; census: 16 Goblin (14 near), 3 GoblinArcher (3 near), 3
  Deathsquito (0 near), 50 `vfx_player_hit` (50 near), and `diagnose.csv` counts 256
  `Player.OnDamaged` calls through ValheimMCP, so the player was under attack. Diagnose probed 611
  methods in 24 mods at about 0.18 ms/frame probe cost (previous run: 602 in 23 mods) and
  attributed WeakEnemiesIgnoreYou 0.0185 ms/frame (0.019 in `summary.txt`, confidence high,
  noise floor 0.0051, third after Server Devcommands 0.0469 and Jotunn 0.0402), 9.3 calls/frame,
  0.017 KB/frame allocation, 9 probe targets, no transpiler and no suggestion. `diagnose.csv` has
  6 rows: `MonsterAI.UpdateTarget` prefix 0.0115 ms/frame (21600 calls, 0.0056 KB/frame), `Update`
  0.0038 ms/frame (3600 calls, 0.01 KB/frame), `BaseAI.FindEnemy` prefix 0.0018 ms/frame (463
  calls), `OnGUI` 0.0014 ms/frame (7200 calls), `MonsterAI.DoAttack` postfix 0.0001 ms/frame (210
  calls) and `Humanoid.EquipItem` postfix 0 ms/frame (365 calls); the `Humanoid.UnequipItem`,
  `MonsterAI.OnDamaged` and `Player.SetLocalPlayer` targets had no calls in the run. `patches.csv`
  has the 7 mod patch rows plus 18 Diagnose probe rows (9 mod methods with prefix and finalizer);
  all 9 mod probe targets were patched, and the 2 failed Diagnose probes (first failure
  `YamlDotNet.RepresentationModel.YamlMappingNode.SafeAllNodes`, HarmonyException IL compile
  error) are unrelated to this mod. No mod change is justified: 0.0185 ms per 16.66 ms frame is
  about 0.11% and 0.017 KB/frame is negligible. The profile was restored after the run:
  `BepInEx/plugins/WeakEnemiesIgnoreYou` was removed, `BepInEx/_vpm_trial/WeakEnemiesIgnoreYou` was
  moved back to `BepInEx/scripts/WeakEnemiesIgnoreYou` (same DLL SHA256 `84c60951...`), the empty
  `_vpm_trial` folder was removed, and the config file kept 9921 bytes (mtime 19:05:15 at startup).
  After restore, `ProfileVerificationTests` passes the layout, hash and copy-count checks and fails
  only `log shows WeakEnemiesIgnoreYou loaded by Script Engine from the scripts folder`, because
  `LogOutput.log` is still the plugin trial session log; the check passes after the next normal
  launch.
- Temporary VPM Diagnose trial setup with the v0.1.0 release commit `0bad9874` in the Gale `dev`
  profile (2026-12-25, game closed, before relaunch): to compare the old build with current
  `master` (`174ee1b`), `WeakEnemiesIgnoreYou.sln` was built with `dotnet build -c Debug` on a
  detached checkout of `0bad9874` and the repository was switched back to `master` (worktree
  clean). The old Debug DLL (SHA256
  `0bdf6ce56e6ab2edfd146912c4e1338f582f062940b8115be87ee2a8e562e3d2`, 1949184 bytes) was copied
  with its PDB and MDB to `BepInEx/plugins/WeakEnemiesIgnoreYou`; the current Debug build copy
  (SHA256 `84c60951...`, 1959424 bytes) was moved from `BepInEx/scripts/WeakEnemiesIgnoreYou` to
  `BepInEx/_vpm_trial/WeakEnemiesIgnoreYou`, so Script Engine does not load a second copy, and
  `WeakEnemiesIgnoreYou/bin/Debug/net48` was restored to the current build files. The config
  `BepInEx/config/orax.WeakEnemiesIgnoreYou.cfg` (9921 bytes) is backed up at
  `BepInEx/_vpm_trial/orax.WeakEnemiesIgnoreYou.cfg.backup`; `0bad9874` binds the same keys as
  `master` except `ScoringCacheDuration` (added later). Restore after the run: delete
  `BepInEx/plugins/WeakEnemiesIgnoreYou`, move `BepInEx/_vpm_trial/WeakEnemiesIgnoreYou` back to
  `BepInEx/scripts/WeakEnemiesIgnoreYou`, copy the config backup over
  `BepInEx/config/orax.WeakEnemiesIgnoreYou.cfg` if the old build rewrote it, then remove
  `BepInEx/_vpm_trial`. The next Diagnose run should probe the old build as a plugin for
  comparison with the 0.0185 ms/frame and 0.017 KB/frame measured for `master` at 19:07 (folder
  `2026-12-25/180728-359-ef9bf46e321648409ae3ebbd15ade81a`); both builds report plugin version
  `0.1.0`, so the old build is identified only by its SHA256 `0bdf6ce5...`. The `master` test
  suite fails while the old DLL is deployed (old patch set and master-only expectations). Do not
  run a Debug build during the trial: the post-build step would recreate
  `BepInEx/scripts/WeakEnemiesIgnoreYou` and cause a duplicate-GUID load failure.
- Valheim Performance Monitor Diagnose trial run with the v0.1.0 release build `0bad9874` loaded as
  a regular BepInEx plugin in the Gale `dev` profile (2026-12-25 19:30 local, 18:30 UTC; world
  `test1`, Debug DLL SHA256 `0bdf6ce5...`, 60 s, 3128 frames, folder
  `2026-12-25/183032-256-5ff6d378b0884d878a403637d2b26c0c`): `LogOutput.log` shows
  `[Info   :   BepInEx] Loading [WeakEnemiesIgnoreYou 0.1.0] (orax.WeakEnemiesIgnoreYou)` and the
  mod's `WeakEnemiesIgnoreYou 0.1.0 loaded.` line, with no duplicate-GUID, load or patch error.
  Result: 52.13 FPS average (min/max 15.00/60.06, 1% low 18.46), mean frame 19.182 ms, P95/P99
  49.991/50.013 ms, worst 66.661 ms, 230 hitches (worst 66.7 ms, 0 with GC), 1664 frames over
  16.67 ms, 233 over 33.33 ms, 81 over 50 ms; CPU main 10.07 ms, render 2.25 ms, GPU 12.33 ms with
  9.11 ms waiting for the GPU or VSync (GPU-bound likely); 46.3 KB/frame allocated, 3 GCs (one
  every 17.2 s, pauses 0.0 ms); 980 draw calls, 1197 scene instances; census: 16 Goblin (14 near),
  3 GoblinArcher (3 near), 3 Deathsquito (3 near), 1 Player, 37 `vfx_player_hit`, and 217
  `Player.OnDamaged` calls through ValheimMCP, so the player was under attack. Diagnose probed 608
  methods in 24 mods at about 0.20 ms/frame (previous run: 611 in 24 mods) and attributed
  WeakEnemiesIgnoreYou 3.3092 ms/frame (3.309 in `summary.txt`, confidence high, noise floor
  0.0051, first of all mods, ahead of Server Devcommands 0.047 and Jotunn 0.039), 10.1 calls/frame,
  10.808 KB/frame allocation (46.2 KB/frame over all threads; top allocator, ahead of Server
  Devcommands 5.3 and Jotunn 3.7), 6 probe targets and no transpiler. `diagnose.csv` has 5 rows:
  `WeakEnemiesIgnoreYou.Update` 2.7979 ms/frame (3128 calls, 1 per frame, 7.7634 KB/frame),
  `MonsterAI.UpdateTarget` prefix 0.5068 ms/frame (21600 calls, 3.0371 KB/frame),
  `BaseAI.FindEnemy` prefix 0.0033 ms/frame (460 calls, 0.0077 KB/frame), `OnGUI` 0.0012 ms/frame
  (6256 calls, 2 per frame) and `MonsterAI.DoAttack` postfix 0 ms/frame (178 calls); the
  `MonsterAI.OnDamaged` target had no calls in the run. `patches.csv` has 4 mod patch rows
  (`BaseAI.FindEnemy` prefix with `can_skip=1`, `MonsterAI.UpdateTarget` and `MonsterAI.OnDamaged`
  prefixes, `MonsterAI.DoAttack` postfix; no `EquipItem`, `UnequipItem` or `SetLocalPlayer` patch
  yet) plus 12 Diagnose probe rows (6 mod methods with prefix and finalizer). The old code
  (`0bad9874`) read the config file write time on every `Update`, refreshed the biome catalog
  (`BiomeCatalog.GetKnownBiomeNames` and `ArmorBiomeConfig.RefreshBiomeOrderIfCatalogChanged`)
  every second, ran the armor log and message checks on every `Update`, and used a fixed 0.25 s
  cache (`CacheDuration = 0.25f`) for the player armor result and enemy origin biome;
  `UpdateTarget` called `EnemyFear.IsFeared` with `BuildInput` on every call. The 230 hitches
  (about 3.8 per second, mean spacing 0.26 s) line up with the 0.25 s cache refresh; VPM found
  no game event in those frames, and `hitches.csv` labels 223 of the 230 hitches `GPU slower
  than CPU`. Next to the `master` run at 19:07 (0.0185 ms/frame, 0.017 KB/frame, 60.00 FPS, 0
  hitches), the old build used about 179 times more mod time (3.3092 / 0.0185) and about 636 times
  more mod allocation (10.808 / 0.017), and the mean frame time rose from 16.667 to 19.182 ms while
  `Scripts (Update)` rose from 1.22 to 4.00 ms, matching the 2.80 ms `Update` cost; `Scripts
  (FixedUpdate)` rose from 0.97 to 1.52 ms. Both runs called `MonsterAI.UpdateTarget` 21600 times
  and had the same 16 Goblin, 3 GoblinArcher and 3 Deathsquito census, but they are two separate
  sessions, not a controlled pair (draw calls 980 vs 896, `vfx_player_hit` 37 vs 50,
  `Player.OnDamaged` 217 vs 256). This confirms that the scoring cache and refresh work in
  `master` fixed a real cost of v0.1.0; no further mod change is justified. The profile was
  restored after the run: `BepInEx/plugins/WeakEnemiesIgnoreYou` was removed,
  `BepInEx/_vpm_trial/WeakEnemiesIgnoreYou` was moved back to
  `BepInEx/scripts/WeakEnemiesIgnoreYou` (DLL SHA256 `84c60951...`), the old build had rewritten
  the config (it moved `ScoringCacheDuration = 1` to the end), the backup was copied back (9921
  bytes, SHA256 `ee6712b5...`, mtime 19:05:15), and `BepInEx/_vpm_trial` was removed.
  Two log assertions fail until the next normal launch because `LogOutput.log` is still the
  old-build plugin session log: the Script Engine load line and the `ScoringCacheDuration` load
  line (`1216 passed, 2 failed`).

## Performance work and follow-ups (25-26 Dec 2026)

The temporary performance list was fully applied and deleted; the details live in the body
paragraphs above. Targeting and scoring behavior is unchanged. Only the Debug build and the test
project ran (`dotnet build -c Debug`, tests with `-c Debug`, 1235 passed, 0 failed).

Limits and caveats:
- `Diagnostics/DetailedLogs`: only sensed candidates are evaluated in `FindEnemy`, enemies that can
  never fear anyone no longer log on that path (`UpdateTarget` still logs them while they target a
  player), and the 0.25 s per-pair throttle can skip shorter states.
- `IsInDungeonCached` classifies an enemy moved between the surface and a dungeon with up to 1 s
  delay.
- Remote players: a crown change can take up to the cache delay; a join, leave or replacement of
  the loaded player list drops the `HasUncrownedPlayer` cache on the next call (reference snapshot
  compared by `SameUncrownedPlayers`, no extra Harmony patch).
- `RequestLocalArmorRefresh` only removes the local player entry; remote entries refresh through
  their normal delay.

Follow-ups applied after the audit:
- `EnemyFear` is split into partial files by concern: `EnemyFear.cs` (input and gates),
  `EnemyFear.Dungeon.cs`, `EnemyFear.Diagnostics.cs`, `EnemyFear.Retaliation.cs` (target control
  and retaliation) and `EnemyFear.Biome.cs`. The IL type name is unchanged.
- `EnemyFear.TargetGate` (readonly struct with `Enabled` and `Crown`) replaces adjacent booleans:
  `ReadGate(player)` reads `Enabled` and the crown once,
  `IsActiveFor(player, enabled, out TargetGate)` returns the gate, `IsFeared(..., in TargetGate)`
  and `BuildInput(ai, self, player, in TargetGate, selfInDungeon)` take it. The behavioral `Enabled`
  reads are now six: four patch entry points, `ReadGate` and `IsActiveFor(Character)`.
- `GearRulesTests` checks all 4096 combinations of the twelve fear gates against the old inline
  formula: `PassesCheapGates`, `ShouldFear` and `IsFeared` agree.
- `ScoringConfig.CacheDurationDescription` cites the uncrowned-player cache and its immediate drop
  when the loaded players change.
- Cleanup pass (26 Dec 2026): `ShouldFear` and `IsFeared` share `ReadInput(ai, self, player)`
  (`ReadGate`, `BeginSearch` and `BuildInput`); the unused `DiagnosticState.Line` field was
  removed (the formatted line goes straight to the log); the one-use generic snapshot helper was
  folded back into `HasUncrownedPlayer` and `SameUncrownedPlayers`. Behavior is unchanged;
  the test count in the body was updated to 1235.

## Live validation (26 Dec 2026)

The live validation was done on 26 Dec 2026 in Valheim 1.0.32, Gale `dev` profile, world
`test1`, with the Debug build of `938db65` deployed in `BepInEx/scripts/WeakEnemiesIgnoreYou`.
Results:
- Load: `WeakEnemiesIgnoreYou 0.1.0 loaded.` and 7 Harmony patches, with no mod warning or
  error in `LogOutput.log`.
- Commands: `help` (6 subcommands), `armorinfo`, `armoringredients`, `biomes` and `scorevalues`
  ran and reported the expected biomes and scores (`armor=79 weapon=35 health=25 stamina=50
  eitr=0`).
- Config hot reload: external edits of `DetailedLogs` and `ScoreMethod` took effect in about
  1-3 s. Each edit wrote two identical `Configuration reloaded` lines (harmless); the values
  were correct.
- Diagnostics (`DetailedLogs=true`): one line per enemy and player pair per state change, with
  no repeat in a stable state. Naked player: `vanilla aggressive reason=unknown armor biome`.
  Mountain armor vs Goblin: `vanilla aggressive reason=armor margin not reached`. AshLands armor
  vs Goblin: `fear reason=player is stronger`. Blob and Draugr outside a crypt with AshLands
  armor: `fear`.
- Fear control: with a Flametal chest, goblins at 1.4-8 m did not target or attack. Unequipping
  it switched them to `vanilla aggressive` and they attacked within seconds; re-equipping it
  switched them back to `fear` and they stopped at once.
- On-screen messages: the top-left armor-change message appeared on an armor change. The pause
  message listed the expected biomes, stayed hidden with `HelmetCrownofValheim` and reappeared
  with `HelmetDrake`.
- `ScoreMethod=ScoreFormula`: `biomes` returned the not-`ArmorBiome` refusal, `scores` reported
  player 189 and Goblin 2065, and diagnostics logged
  `method=ScoreFormula decision=vanilla aggressive reason=player score not higher` while goblins
  attacked. Switching back to `ArmorBiome` gave `fear` again.
- Dungeon exclusion: inside a Sunken Crypt (Swamp, `inInterior:true`), Blob and Draugr at 4.5-7 m
  logged `decision=vanilla aggressive reason=dungeon excluded` and stayed alerted with
  `targetsPlayer` true. Outside the crypt, Draugr and BlobElite logged `fear`.
- Game state after the test: config file restored byte for byte, gear restored, god mode off,
  world saved, Valheim closed. Saved `test1` world side effects: two goblins spawned by console
  remain near the Plains camp (-3849,-4337), the Sunken Crypt near (-2487,-4110) is unlocked with
  the Swamp Key and its gate is left open, and player `Test` is at the Meadows spawn (-5, 38.2,
  -324) with 1/25 HP and no food (the tombstone was recovered and consumed after one death at
  session start). The console `maxCarryWeight` read 1e10 during the session and 300 at the end;
  the cause was not investigated.

Limits of this run:
- The 0.25 s per-pair detailed-log throttle was not timed.
- The 1 s dungeon cache was not tested on an enemy moved between the surface and the interior;
  exclusion was only observed with enemies inside and outside separately.
- Behavior with the crown equipped was not retested in an attack scenario; the crown only gated
  the pause message.
- The optional ValheimProfiler or Lag Meter run was not done.
