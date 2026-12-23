# ZLevels Architecture

## Concept
Z-levels are a vertical stack of full RobustToolbox `Map` entities, each carrying a
`ZLevelMapComponent`. Depth 0 is the main map of the stack, negative depths are below it,
positive depths are above it. The client renders a window of these maps as stacked passes
using a per-level screen offset to fake height, while physics, PVS and interactions remain
mostly map-local.

Planet z-levels load as separate full maps (each with its own `MapComponent`); station/ship
levels are configured on the map or grid via `StationZLevelsComponent`.

## Core data - `Content.Shared/_Memych/ZLevels/Core/Components`
- `ZLevelMapComponent` (networked, unsaved): `int Depth`, `EntityUid NetworkUid`,
  `EntityUid? MapAbove`, `EntityUid? MapBelow`.
- `ZLevelMapNetworkComponent` (nullspace manager entity, networked, PVS-forced):
  `Dictionary<int, EntityUid?> ZLevels`, `Dictionary<EntityUid, int> ZLevelByEntity`,
  `List<EntityUid> SortedZLevels` (dense depth-indexed cache, may contain
  `EntityUid.Invalid` holes), `int SortedMin`, `int SortedMax`,
  `ComponentRegistry Components` (shared components applied to every level, server-only).
- `ZLevelMapNetworkComponent` is created by `ZLevelsSystem.CreateMapNetwork` and maps are
  registered with `TryAddMapsIntoNetwork` / detached with `TryRemoveMapsFromNetwork`.
- `ZLevelViewerComponent` (networked, players): `bool LookUp`, `bool LookDown`,
  `Dictionary<int, EntityUid> Eyes` (server-side PVS eyes keyed by depth offset),
  action ids/entities for the lookup/look-down toggles.
- `StationZLevelsComponent` (server, on a station map/grid): `EntityUid? ZNetworkEntity`,
  `List<ResPath> MapsBelow`, `List<ResPath> MapsAbove`,
  `ComponentRegistry ZLevelsComponentOverrides`.

## Systems
- `SharedZLevelsSystem` (`Content.Shared/_Memych/ZLevels/Core/EntitySystems`) - abstract
  partial class: `.Maps .View .Update .Movement .Activation .Cache .Constants`.
  Network traversal, visibility/opening queries and client-predicted movement helpers.
- `ZLevelsSystem` (`Content.Server/_Memych/ZLevels/Core/ZLevelsSystem*.cs`) - server
  implementation: network creation/editing, station z-level loading on
  `StationPostInitEvent`, planet z-level loading via `TrySetupPlanetZLevels`, PVS eye
  management per viewer and per rendered depth.
- `ClientZLevelsSystem` (`Content.Client/_Memych/ZLevels/Core/ClientZLevelsSystem.cs`) -
  client-side visualization of bodies across levels; discovery is purely from networked
  components (no client registry).
- `ZLevelMappingSystem` (`Content.Server/_Memych/ZLevels/Mapping`) applies the network's
  shared `Components` to levels as they enter the network.

## Key API (`SharedZLevelsSystem.Maps.cs`, `.View.cs`)
- `TryGetMapNetwork(mapUid, out Entity<ZLevelMapNetworkComponent>)`
- `CollectZNetworkMaps(mapUid, List<EntityUid>)` - fills the list with every map in the
  network (or just `mapUid` if it is outside a network); used by weather, ambient light and
  powernet grouping.
- `TryGetZLevelOffset(mapA, mapB, out int offset)` - O(1) depth difference within the same
  valid network (0 for the same map).
- `TryMapUp`, `TryMapDown`, `TryMapOffset`, `GetAllMapsAbove`, `GetAllMapsBelow`.
- `TryGetMapAtDepth(network, depth, out mapUid)` - server only.
- `TryGetEffectiveDistance(a, b, out float)` - planar distance plus vertical z-distance for
  murk/audio-style cross-level calculations.
- `IsPeekingAtLevel(viewer, targetMapId/coordinates)`, `IsOpeningBetween`,
  `IsOpeningAt`, `GetVisibleZLevelsAbove`, `HasOpaqueAbove`, `TryFindZShotOpening` -
  visibility and opening queries used by interaction, shooting, explosions and audio.

## Constants and CVars
- `SharedZLevelsSystem.Constants.cs`: runtime-replicated render budgets
  `MaxZLevelsBelowRendering` (default 5) and `MaxZLevelsAboveRendering` (default 3),
  `ZLevelOffset`, `ZGravityForce`, `AirborneHeightThreshold`.
- `Content.Shared/_Memych/ZLevels/CCVars/CCvars.ZLevels.cs`: every z-level CVar is
  `CVar.SERVER | CVar.REPLICATED` and grouped under `zlevels.*`:
  - `zlevels.loading.planet` / `zlevels.loading.ship` toggle planet and station z-level
    loading.
  - `zlevels.rendering.*` render budgets.
  - `zlevels.physics.*` gravity, velocity, impact velocity and client simulation.
  - `zlevels.light.*` light bleeding through openings and max lights.
  - `zlevels.audio.per_level_attenuation_db` / `floor_occlusion`.
  - `zlevels.murk.*` murk scale, threshold, opacity, lerp and noise.

## Client rendering
- `Content.Client/_Memych/ZLevels/Core/ScalingViewport.ZLevels.cs` extends
  `ScalingViewport`: builds one `ZEye` per rendered level, resolves every render pass up
  front, and renders them lowest depth first. While rendering it sets
  `IClydeViewport.AdditionalPass`, `IsFirstPass` (only the lowest rendered pass) and
  `IsFinalPass` (only the last rendered pass), restoring them in `finally`.
- `IClydeViewport` exposes those pass flags; `Overlay.DrawOnAdditionalPasses` lets
  overlays opt into stacked passes. Overlays that must sit behind the whole stack check
  `IsFirstPass` (e.g. `ParallaxOverlay`), while fullscreen vision blockers that must cover
  every level check `IsFinalPass` (e.g. `RMCWeatherFullscreenOverlay`).
- Other client layers: `ZLevelBlurOverlay`, `ZLevelFogOverlay`, `ZLevelDebugOverlay`,
  `ZLevelsLightOverlay`, plus `ClientZLevelsSystem` sprites/eyes and nav-map geometry under
  `Content.Client/_Memych/ZLevels/NavMap`.

## Events (`ZLevelsSystem.Maps.cs`)
- `ZLevelMapNetworkUpdatedEvent` (`[ByRefEvent]`, on network owner) - maps added/removed.
  Raised broadcast; powernet recalculation etc. listen to it.
- `MapAddedIntoZNetworkEvent` / `MapRemovedFromZNetworkEvent` (`[ByRefEvent]`, on map) -
  carry the network and depth.

## Planet integration
- `RMCPlanetMapPrototypeComponent` (`Content.Shared/_RMC14/Rules`) declares
  `MapsBelow` / `MapsAbove` paths.
- `CMDistressSignalRuleSystem.SpawnXenoMap` loads the main planet map at depth 0 and calls
  `ZLevelsSystem.TrySetupPlanetZLevels` with those lists. Each loaded level gets
  `RMCPlanetComponent` and `TacticalMapComponent` before initialization, so planet and
  tactical-map systems see every level.
- Systems that must act across the whole planet use `CollectZNetworkMaps`: weather cycles
  (`RMCWeatherSystem`), planet ambient light animations
  (`CMDistressSignalRuleSystem.ApplyPlanetAmbientLight`), server weather/light admin
  commands, and RMC power grouping (`SharedRMCPowerSystem.GetPowerNet` maps a map to its
  network owner so fusion reactors and APCs share a power net across levels).

## Mapping commands
`Content.Server/_Memych/ZLevels/Mapping/Commands` contains admin commands for adding /
removing maps, combining, inserting, initializing, deleting, saving and variantizing
z-networks.
