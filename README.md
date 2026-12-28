# Description

Aggressive enemies fear players whose equipment is stronger than their own. With the default
`ArmorBiome` method, enemies from lower biomes ignore players whose equipped armor comes from a
higher biome. With `ScoreFormula`, the mod compares a gear score for players and enemies. When a
player attacks an enemy, that enemy fights back regardless of its level or gear score for as long
as the game keeps it targeting that player.

## Scoring methods

`ScoreMethod` in `[Scoring]` selects how the mod decides that a player is stronger. The choices are
`ArmorBiome` (default) and `ScoreFormula`.

`ScoringCacheDuration` in `[Scoring]` sets how long the mod keeps a cached scoring result before it
reads equipment and character stats again. It applies to gear scores (`ScoreFormula`), armor biome
results (`ArmorBiome`) and the Crown of Valheim state. The default is 1 second, shown as a 0.05 to
10 slider; values outside the range are clamped. Equipping or unequipping an item on the local
player refreshes the local player at once. Other changes, such as another mod that changes
equipped items directly (`m_equipped`), enemy health or replicated remote equipment, apply after at
most this delay. Lower values update faster and do more work.

### Armor biome method (default)

With `ScoreMethod = ArmorBiome`, the mod compares biomes instead of gear scores:

- An equipped armor piece takes the highest biome among its recipe ingredients. An ingredient
  counts at the lowest biome where it can be obtained, following recipes and station
  conversions.
- The player's armor biome is the highest biome among the equipped armor pieces. Only equipped
  armor counts: weapons, health, stamina and Eitr do not count.
- The enemy biome is the biome where the enemy spawned.
- The enemy ignores the player when the player's armor biome is at least `ArmorBiomeMargin` tiers
  above the enemy biome in `BiomeOrder`. Unknown biomes never count as stronger.

`ArmorBiomeMargin` in `[Scoring]` sets the minimum number of tiers. The default is 2, shown as a 0
to 10 slider. With margin 1, enemies from every lower biome ignore the player. With margin 2,
enemies from biomes two or more tiers lower ignore the player. With margin 0, enemies from the
same biome also ignore the player.

`BiomeOrder` in `[Biomes]` is the comma-separated list of biomes from weakest to strongest. The
default is `Meadows, BlackForest, Swamp, Mountain, Plains, Mistlands, AshLands, DeepNorth`; Ocean is
not in the default list. Accepted names come from the running game, so biomes added by mods are
accepted too. Matching ignores case, spaces, hyphens and underscores. An unknown, duplicate or
empty order logs a warning and uses the default order.

With `ScoreMethod = ArmorBiome`, the mod shows two on-screen messages for the local player: a
message when the equipped armor changes (`ArmorBiomeChangeMessage`, enabled by default) and the
same message while the pause menu is open (`ArmorBiomePauseMessage`, enabled by default). Both
list the biomes where enemies are not aggressive and the biomes where enemies are aggressive.
`ArmorBiomeLocalizedNames` selects the biome names in these messages: `Localized` (default),
`English` or `BiomeOrder`. The armor-change message is checked only after an armor change, a
config reload, a change of the mod state (enabled, score method or Crown of Valheim) or the local
player spawn; the game does not check it every frame. The pause-menu overlay draws the text cached
by the same events while the pause menu is open.

### Score formula

With `ScoreMethod = ScoreFormula`, `ScoreFormula` computes the gear score of players and
`EnemyScoreFormula` computes the gear score of enemies. `ScoreFormula` supports these
placeholders:

- `{armor}`: sum of armor pieces. Negative values count as 0.
- `{weapon}`: best weapon damage. For the local player, this is the equipped weapon; if no
  weapon is equipped, it is the best weapon in the hotbar (slots 1 to 8). For another player in
  multiplayer, the host reads only the equipped weapon. Negative values count as 0.
- `{health}`: total health. Negative values count as 0.
- `{stamina}`: total stamina. Negative values count as 0.
- `{eitr}`: total Eitr. Negative values count as 0.

Players have no star level, so `{level}` is not allowed in `ScoreFormula`.

`EnemyScoreFormula` cannot be empty. It supports only `{armor}`, `{weapon}`, `{level}` and
`{health}`. `{level}` is the enemy star level, 1 for no stars; values below 1 count as 1. Vanilla
enemies have no stamina or Eitr, so `{stamina}` and `{eitr}` are not allowed in the enemy formula.
The enemy placeholder values are read the same way as for players, except that enemies count their
whole carried loadout instead of only the equipped items.

The formulas support `+`, `-`, `*`, `/`, `%`, unary `-`, parentheses, decimal numbers, the `×`,
`÷` and `−` symbols, and these functions: `Abs`, `Acos`, `Asin`, `Atan`, `Atan2`, `Ceiling`, `Cos`,
`Exp`, `Floor`, `IEEERemainder`, `Ln`, `Log`, `Log10`, `Max`, `Min`, `Pow`, `Round`, `Sign`, `Sin`,
`Sqrt`, `Tan` and `Truncate`. Function names are case-sensitive, and each function takes a fixed
number of arguments. Any other operator or function name is rejected as an invalid formula.

Examples:

- `({armor} + {weapon}) * 1.5`
- `Round(Pow({armor} / 10, 2) + {weapon}, 2)`

Both formulas are evaluated by the mod's built-in evaluator; no external library is required. A
negative result counts as 0. An invalid formula, including an empty `EnemyScoreFormula`, logs a
warning and uses the default formula. A formula whose result is not a finite number at runtime
(for example division by zero or overflow) logs a warning once per formula text and uses the
default formula.

## Console command

One optional console command is available. Its default name is `WeakEnemiesIgnoreYou` (`CommandName`
in `[Commands]`); the console registers it in lowercase (`weakenemiesignoreyou`). It works without
developer commands enabled and prints to the in-game console and the BepInEx log. It takes these
subcommands:

- `help`: lists the command and its subcommands.
- `armorinfo`: prints the final armor biome and its zero-based rank in `BiomeOrder`, the current
  `ScoreMethod` and `ArmorBiomeMargin`, then one line per equipped armor piece with its retained
  biome and rank:
  `WeakEnemiesIgnoreYou armor: <player> method=<method> margin=<margin> armor biome=<biome> rank=<rank>.`
  `WeakEnemiesIgnoreYou armor: <player> piece=<piece> biome=<biome> rank=<rank>.`
- `armoringredients`: prints the same header, then one line per equipped armor piece with its recipe
  ingredients and the retained biome of each ingredient:
  `WeakEnemiesIgnoreYou armor: <player> piece=<piece> biome=<biome> rank=<rank> ingredients=[<ingredient>=<biome>, ...].`
- `biomes`: prints the same header, then the biomes where enemies are not aggressive and the biomes
  where enemies are aggressive, using `BiomeOrder` and `ArmorBiomeMargin`:
  `WeakEnemiesIgnoreYou armor: <player> non-aggressive biomes=[<biome>, ...].`
  `WeakEnemiesIgnoreYou armor: <player> aggressive biomes=[<biome>, ...].` For example, with Swamp
  armor (rank 2) and margin 1, Meadows and BlackForest are non-aggressive and Swamp and higher are
  aggressive; with margin 2, only Meadows is non-aggressive. This subcommand requires
  `ScoreMethod = ArmorBiome`. With another method it prints
  `WeakEnemiesIgnoreYou armor: ScoreMethod=<method> is not ArmorBiome; ScoreMethod=ArmorBiome must be selected to list non-aggressive and aggressive biomes.`
  instead.
- `scorevalues`: prints the `ScoreFormula` placeholder values for the local player:
  `WeakEnemiesIgnoreYou armor: <player> armor=<armor> weapon=<weapon> health=<health> stamina=<stamina> eitr=<eitr>.`
  Negative armor, weapon damage, health, stamina and Eitr count as 0, as in the formula.
- `scores`: prints the `ScoreFormula` score of the local player, then the score of each living
  hostile enemy within 30 m, nearest first:
  `WeakEnemiesIgnoreYou armor: <player> score=<score>.`
  `WeakEnemiesIgnoreYou armor: <player> enemy=<enemy> level=<level> score=<score> distance=<distance>.`
  `<level>` is the enemy star level, 1 for no stars.
  This subcommand requires `ScoreMethod = ScoreFormula`. With another method it prints
  `WeakEnemiesIgnoreYou armor: ScoreMethod=<method> is not ScoreFormula; ScoreMethod=ScoreFormula must be selected to show formula scores.`
  instead.

Examples: `weakenemiesignoreyou help`, `weakenemiesignoreyou armorinfo`,
`weakenemiesignoreyou armoringredients`, `weakenemiesignoreyou biomes`,
`weakenemiesignoreyou scorevalues`, `weakenemiesignoreyou scores`. With no subcommand, or with
an unknown subcommand, the command prints an error line (if unknown) and the help. A missing biome
or rank prints `none` or `-1`; with no local player it prints
`WeakEnemiesIgnoreYou armor: no local player.` The name must be one word without spaces and can be
changed in the config file or disabled by leaving it empty. The vanilla Valheim console matches the
typed command name without regard to case, so `WeakEnemiesIgnoreYou scores` also works there; some
mods that replace the console command handling compare the typed name exactly (for example Server
Devcommands). With these mods, type the command name in lowercase (default: `weakenemiesignoreyou`).
Subcommands are always matched without regard to case.

# Installation

It must run on the machine that simulates the enemies: your own machine in singleplayer, or the
machine that hosts the world in multiplayer (including a dedicated server). Install it on your own
machine too if you want the on-screen messages for yourself.

## Using a mod manager (recommended)

You can install the mod using Vortex or Gale.

## Manual

Install BepInExPack for Valheim. Copy `WeakEnemiesIgnoreYou.dll` from the archive into
`Steam\steamapps\common\Valheim\BepInEx\plugins\WeakEnemiesIgnoreYou\`. No separate dependency
files are needed.

# Other mods

- [Alert Creatures](https://thunderstore.io/c/valheim/p/Dreich/AlertCreatures/) by Dreich
- [Make Me Agro](https://www.nexusmods.com/valheim/mods/3753) by ChamberLand
- [TruePassiveMobs](https://thunderstore.io/c/valheim/p/lhoffl/TruePassiveMobs/) by lhoffl

# Misc.

My Valheim mods: [Nexus Mods](https://www.nexusmods.com/profile/0R4X/mods?gameId=3667) |
[Thunderstore](https://thunderstore.io/c/valheim/p/orax/) |
[Hexium](https://valheim.hexium.gg/?q=orax)

Source code: https://github.com/orax-Valheim-mods/
