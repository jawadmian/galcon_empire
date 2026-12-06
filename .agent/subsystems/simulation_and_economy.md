# Subsystem: Core Simulation, Galaxy, Stars & Economy

This document maps the core tick loop, galaxy generation, star systems, empire state, resources, population mechanics, and planetary improvement construction.

---

## 1. Key Files & Responsibilities

| File | Class / Asset | Role |
| :--- | :--- | :--- |
| [TickManager.cs](../../Gameplay/Managers/TickManager.cs) | `TickManager` (Autoload) | Global simulation clock where each tick represents 1 elapsed month (`int tickCount`). Default `TickUpdateInterval` is `1.0s` (`1x`, with `0.25x..16x` multipliers, `MaxTicksPerFrame = 8` accumulator loop, and `IsPaused`). Wraps each tick in `ChronicleManager.BeginBatch()`/`EndBatch()`, calls `StarManager.Instance.UpdateTick()`, and emits `TickUpdateSignal(int tickCount)`. Provides static calendar formatters `GetYear()`, `GetMonth()`, `FormatDate()` (`"Year X, Month Y"`), and `FormatShortDate()` (`"YX MY"`). |
| [StarManager.cs](../../Gameplay/Managers/StarManager.cs) | `StarManager` | Scene manager in `galaxy_spawner.tscn`. Spawns well-spaced `Star` nodes (`MinStarDistanceSquared = 90000`, `SpawnAreaMin = (-400, -300)`, `SpawnAreaMax = (2800, 1600)`) with random `StarType`, random `SystemSize` (`3..12`), and names from `StarNames.tres`. Provides `GetSpawnedStars()`, `GetUnownedStars()`, `GetNearestUnownedStar()`, and `GetBestUnownedStarToColonize()` (weighted by system size and distance). |
| [EmpireManager.cs](../../Gameplay/Managers/EmpireManager.cs) | `EmpireManager` | Scene manager in `galaxy_spawner.tscn`. Loads all `ImprovementResource` `.tres` files from `res://Data/Improvements`, exposes `GetUpgradePairs()` for sequential `FamilyId` tier transitions, spawns `Empire` nodes, assigns each a `HomeStar` (`SystemSize = 10` -> 10 building slots & 200,000 max pop, 5,000 starting pop, 1 random Tier-1 starter improvement), and forwards `TickUpdateSignal` to every empire's `UpdateTick()`. |
| [GalaxySpawner.cs](../../Gameplay/GalaxySpawner.cs) | `GalaxySpawner` | Simulation scene (`res://Gameplay/galaxy_spawner.tscn`) hosting `StarManager`, `EmpireManager`, `CameraController`, `space_background.tscn`, and HUD `CanvasLayer`. Reads startup settings from `GameConfig` ([GameConfig.cs](../../Gameplay/GameConfig.cs)) and resets `ChronicleManager` / `TickManager` on new game start. |
| [Star.cs](../../Gameplay/Star.cs) | `Star` (`Node2D`, `IChronicleEntity`) | Star system entity: `StarType`, `StarColor`, `SystemSize` (`3..12`, set via `SetSystemSize()`), `StarPopulation`, `MaxPopulation` (`SystemSize * 20,000`), `GrowthRate` (`0.01f`), `BaseFoodProduction` (`100`), `MaxImprovements` (`SystemSize`), `TechLevel` (`1..5`), `MaxShipyardTechLevel`, installed `Improvements`, `UpgradeImprovement()`, and `ProductionPerTick`. |
| [Empire.cs](../../Gameplay/Empire.cs) | `Empire` (`Node`, `IChronicleEntity`) | Empire entity: `HomeStar`, `OwnedStars`, `ResourceStockpiles`, net `ProductionPerTick`, `UpkeepPerTick`, improvement build & upgrade-in-place requests/queue (`QueueImprovement()`, `QueueUpgrade()`), ship build requests/queue, `OwnedFleets`, `ScrapShip()`/`ScrapImprovement()`, and registered `IAdvisor` list. |
| [ImprovementResource.cs](../../Data/ImprovementResource.cs) | `ImprovementResource`, `ResourceType`, `ResourceTypeExtensions` | Data-driven building blueprint (`FamilyId`, `Tier`, `RequiredTechLevel`, `BuildTime`, `ResourceOutput`, `BuildCost`, `UpkeepCost`, `UpkeepRate = 0.02f`, `GetUpkeepCost()`, `GetUpgradeCost()`, `GetUpgradeBuildTime()`) and resource type definitions. |
| [StringArrayResource.cs](../../Data/StringArrayResource.cs) | `StringArrayResource` | String list template used by `StarNames.tres` and `EmpireNames.tres`. |

---

## 2. Tick Execution Order

When `TickManager` advances a tick:
1. `StarManager.Instance.UpdateTick()` -> calls `star.UpdateTick()` on every star (updates population based on net food balance).
2. `TickManager` emits `TickUpdateSignal(tickCount)` to all subscribers:
   - **`EmpireManager.OnEmpireManagerUpdateTick`** -> calls `empire.UpdateTick(tickCount)` for each empire:
     1. Aggregates per-star economy (population outputs/consumption + improvement `ProductionPerTick`) minus per-tick upkeep (`UpkeepPerTick` from all installed improvements via `ImprovementResource.GetUpkeepCost()` and all active ships via `Ship.GetUpkeepCost()`) into net `Empire.ProductionPerTick` and `ResourceStockpiles` (only for `IsStockpileable()` resources).
     2. Calls `advisor.Recommend(this)` (updates AI sensors).
     3. Starts affordable improvement `_buildRequests` (deducting `BuildCost` upfront) and schedules `CompletionTick` onto `_buildCompletionHeap` (`PriorityQueue<BuildQueueItem, int>`), popping only completed items at the head each tick to install via `star.AddImprovement()`.
     4. Starts affordable `_shipBuildRequests` (1 active ship per star shipyard) and advances `_shipBuildQueue` by each star's local `StarShipyardProduction`.
   - **`AIManager.OnTickUpdate`** -> queues registered `GoapAdvisor`s for time-sliced `UpdateAI()` execution in `_Process()`.
   - **`FleetManager.OnFleetManagerUpdateTick`** -> advances all active `Fleet`s by one tick of straight-line movement.
   - **UI Panels** (`EmpiresList`, `EmpireInfoBox`, `StarInfoBox`) -> refresh displayed day counts and live metrics.

---

## 3. Resource & Economy Rules

### `ResourceType` Enum ([ImprovementResource.cs](../../Data/ImprovementResource.cs))
| Value | Enum Int | Stockpileable? | Population Effect (per 100 pop) | Primary Role |
| :--- | :---: | :---: | :--- | :--- |
| `Food` | `0` | Yes | **Consumes `-1`** (offset by `Star.BaseFoodProduction`) | Sustains population and enables growth above baseline |
| `Ore` | `1` | Yes | **Produces `+1`** | Primary material for farms, shipyards, and ships |
| `Money` | `2` | Yes | **Produces `+1`** | Currency for mines, shipyards, and ships |
| `ShipyardProduction` | `3` | **No** | `0` (improvements only) | Local per-star SPP/tick applied to ship construction; idle SPP is not banked |

*`ResourceTypeExtensions.IsStockpileable()` is the single source of truth distinguishing stockpileable economy resources from local/capacity resources.*

### Food, Base Production & Population Growth ([Star.cs](../../Gameplay/Star.cs))
- `BaseFoodProduction` (default `100`): natural biosphere output sustaining a baseline population of `10,000` (`BaseFoodProduction * 100`) without any farms.
- `FoodConsumptionPerTick`: `_population / 100`.
- `NetFoodProductionPerTick`: `BaseFoodProduction + StarFoodProduction - FoodConsumptionPerTick`.
- Population growth in `Star.UpdateTick()`:
  - `netFood > 0`: grows by `Max(1, (int)(_population * GrowthRate))` (clamped at `MaxPopulation`).
  - `netFood == 0`: holds steady at carrying capacity.
  - `netFood < 0`: shrinks toward `BaseFoodProduction * 100` (never starves below baseline).
- In `Empire.UpdateTick()`: `ResourceStockpiles[ResourceType.Food]` is clamped at `>= 0`; `ProductionPerTick[ResourceType.Food]` retains the signed net balance so UI and AI can detect deficits.

### Per-Star Building Cap, Tech Level & Upgrades-in-Place
- `Star.MaxImprovements` (default `6`) limits total improvements per star.
- `Empire.HasAvailableBuildingSlot(star)` checks `(star.Improvements.Count + GetPendingImprovementsCount(star)) < star.MaxImprovements` (in-place upgrades do not consume an extra slot).
- `Empire.QueueImprovement(improvement, star)` enforces the slot cap and `star.TechLevel >= improvement.RequiredTechLevel`.
- `Empire.QueueUpgrade(targetImprovement, star, existingImprovement)` replaces `existingImprovement` in-place once complete, paying only `ImprovementResource.GetUpgradeCost(existing, target)` (`Max(0, Target.BuildCost - Current.BuildCost)`) and taking `Max(1, Target.BuildTime - (Current.BuildTime / 2))` ticks.
- **Star System Tech Level**: A star starts at `TechLevel = 1`. Having `>= 3` (`Star.BuildingsRequiredForNextTechLevel`) installed facilities of `Tier >= L` unlocks `TechLevel = L + 1` (up to `Star.MaxTechLevel = 5`). `Star.MaxShipyardTechLevel` tracks the highest installed shipyard tier on that star.
- `Empire.GetStarWithAvailableBuildingSlot()` returns the owned star with the most free slots so expansion worlds are developed automatically.

### Active Improvement Blueprints (`res://Data/Improvements/`)
All 4 families (`farm`, `mine`, `market`, `shipyard`) have **5 tiers** (`*_1.tres` through `*_5.tres`) following *Space Empires V* scaling (`Output(L) = Base * (1 + 0.25 * (L - 1))`, `Cost(L) = round(Base * 1.65^(L - 1))`, `RequiredTechLevel = L`, `BuildTime = BaseTime + (L - 1)`):
| Family | Tier 1 Base | Tier 5 Max | BuildCost Resource(s) |
| :--- | :---: | :---: | :--- |
| `farm` (`Farm_1..5.tres`) | +500 Food, 2 ticks | +1,000 Food, 6 ticks | Ore (`2,000` -> `14,824`) |
| `mine` (`Mine_1..5.tres`) | +2,000 Ore, 3 ticks | +4,000 Ore, 7 ticks | Money (`1,999` -> `14,817`) |
| `market` (`Market_1..5.tres`) | +2,000 Money, 2 ticks | +4,000 Money, 6 ticks | Food (`2,000` -> `14,824`) |
| `shipyard` (`Shipyard_1..5.tres`) | +25 SPP, 3 ticks | +50 SPP, 7 ticks | Ore (`5,000` -> `37,060`) + Money (`2,500` -> `18,530`) |

---

## 4. Common Extension Recipes

- **Add a new Improvement**: Create a `.tres` of type `ImprovementResource` in `res://Data/Improvements/` via `godot-ai` MCP `resource_manage(op="create", ...)`. `EmpireManager` and `GoapAdvisor` discover it automatically.
- **Add a new ResourceType** (e.g., `Research`, `Culture`): Add to `enum ResourceType` in [ImprovementResource.cs](../../Data/ImprovementResource.cs), update `ResourceTypeExtensions.IsStockpileable()` if non-stockpileable, and check population output logic in [Empire.cs](../../Gameplay/Empire.cs).
- **Tune Star capacities or growth**: Adjust `[Export]` defaults `BaseFoodProduction`, `MaxImprovements`, `MaxPopulation`, or `GrowthRate` on [Star.cs](../../Gameplay/Star.cs).

## 5. Related Tests
- [EmpireTests.cs](../../Tests/EmpireTests.cs) — Stockpile initialization, production summation, build affordability/timing, food consumption, and pending tracking.
- [ShipSystemTests.cs](../../Tests/ShipSystemTests.cs) — Non-stockpileable `ShipyardProduction`, building cap & spillover, and base food / population dynamics.
