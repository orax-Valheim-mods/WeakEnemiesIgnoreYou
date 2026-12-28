## [0.2.1] - 2026-12-28

### 📚 Documentation

- Correct console command case guidance

### 🚜 Refactor

- Replace NCalc with built-in formula parser
## [0.2.0] - 2026-12-26

### 🚀 Features

- Add configurable scoring cache duration

### 📚 Documentation

- Record live check of rebuilt scoring cache build
- Record live check of armor-only ingredient signature scan
- Correct live check counts in KNOWLEDGE.md
- Record live check of plant sources with armor-gated scan
- Clarify plant source live check in KNOWLEDGE.md
- Record VPM Diagnose run in KNOWLEDGE.md
- Fix VPM diagnostic facts in KNOWLEDGE.md
- Record VPM Diagnose plugin trial setup in KNOWLEDGE.md
- Correct duplicate-GUID wording in VPM trial note
- Record VPM Diagnose plugin trial result in KNOWLEDGE.md
- Clarify VPM trial restore state and formatting
- Record temporary v0.1.0 build trial setup in KNOWLEDGE.md
- Note shared plugin version in v0.1.0 trial record
- Record v0.1.0 VPM Diagnose trial result and restore
- Correct v0.1.0 trial time and hitch label in KNOWLEDGE.md
- Record the 26 Dec 2026 live validation in KNOWLEDGE.md

### ⚡ Performance

- Reduce per-frame and polling overhead
- Cache enemy origin biome per enemy and react to armor changes
- Make armor biome messages event-driven
- Apply remaining performance improvements
- Collect armor biome index sources with one scan
- Refresh armor ingredient signature only after armor changes
- Watch the config file with a FileSystemWatcher
- Rebuild the ingredient index only on source or explicit changes
- Reduce targeting, index and cache overhead

### 🚜 Refactor

- Split EnemyFear and tighten follow-up caches
- Simplify EnemyFear input pipeline and diagnostic state

### ⚙️ Miscellaneous Tasks

- *(workflows)* Call reusable workflows and tools from master
- *(release)* Bump version to v0.2.0
## [0.1.0] - 2026-12-22

### ⚙️ Miscellaneous Tasks

- Init
- *(release)* Bump version to v0.1.0
