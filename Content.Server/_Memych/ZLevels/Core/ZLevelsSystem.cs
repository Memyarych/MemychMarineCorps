using Content.Server._Memych.ZLevels.Core.Components;
using Content.Server.Station.Events;
using Content.Server.Station.Systems;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared._RMC14.Rules;
using Content.Shared._RMC14.TacticalMap;
using JetBrains.Annotations;
using Content.Server.Station.Components;
using Content.Shared.CCVar;
using Robust.Server.GameObjects;
using Robust.Shared.Analyzers;
using Robust.Shared.Configuration;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Memych.ZLevels.Core;

public sealed partial class ZLevelsSystem : SharedZLevelsSystem
{
    [Dependency] private MapSystem _map = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZLevelMapComponent, EntityTerminatingEvent>(OnZMapTerminating);
        SubscribeLocalEvent<StationZLevelsComponent, StationPostInitEvent>(OnStationPostInit);

        InitView();
    }

    private void OnZMapTerminating(Entity<ZLevelMapComponent> ent, ref EntityTerminatingEvent args)
    {
        var networkUid = ent.Comp.NetworkUid;

        // Round end and DeleteMapNetwork tear the whole network down at once, so there is nothing
        // left to keep consistent. Only a map dying on its own has to be detached.
        if (TerminatingOrDeleted(networkUid) || !TryComp<ZLevelMapNetworkComponent>(networkUid, out var network))
            return;

        TryRemoveMapsFromNetwork((networkUid, network), new[] { ent.Owner });
    }

    private void OnStationPostInit(Entity<StationZLevelsComponent> ent, ref StationPostInitEvent args)
    {
        if (!_cfg.GetCVar(CCVars.ZLevelsLoadShip))
            return;

        if (ent.Comp.MapsAbove.Count == 0 && ent.Comp.MapsBelow.Count == 0)
            return;

        var stationName = MetaData(ent).EntityName;
        var stationNetwork = CreateMapNetwork(ent.Comp.ZLevelsComponentOverrides);

        ent.Comp.ZNetworkEntity = stationNetwork;

        _meta.SetEntityName(ent.Comp.ZNetworkEntity.Value, $"Station z-Network: {stationName}");

        // Исправление: получаем StationDataComponent и передаём его в GetLargestGrid
        if (!TryComp<StationDataComponent>(ent.Owner, out var stationData))
            throw new Exception("Station has no StationDataComponent!");

        var mainGrid = _station.GetLargestGrid(stationData);
        if (mainGrid is null)
            throw new Exception("Station has no grids to base z-levels off of!");

        var mainMapEnt = Transform(mainGrid.Value).MapUid
            ?? throw new Exception("Station main grid has no parent map entity!");

        var dict = new Dictionary<EntityUid, int>()
        {
            { mainMapEnt, 0 }
        };

        // Loading maps below first
        var depth = ent.Comp.MapsBelow.Count * -1;
        foreach (var mapBelow in ent.Comp.MapsBelow)
        {
            if (!_mapLoader.TryLoadMap(mapBelow, out var mapEnt, out _))
            {
                Log.Error($"Failed to load map for Station zNetwork at depth {depth}!");
                continue;
            }

            Log.Info($"Created map {mapEnt.Value.Comp.MapId} for Station zNetwork at level {depth}");
            _map.InitializeMap(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"{stationName} [{depth}]");
            if (_mapGridQuery.HasComp(mapEnt.Value)) //Adding zlevel map to station, if it is planetmap
                _station.AddGridToStation(ent, mapEnt.Value);
            dict.Add(mapEnt.Value, depth);
            depth++;
        }

        // Loading maps above next
        depth = 1;
        foreach (var mapAbove in ent.Comp.MapsAbove)
        {
            if (!_mapLoader.TryLoadMap(mapAbove, out var mapEnt, out _))
            {
                Log.Error($"Failed to load map for Station zNetwork at depth {depth}!");
                continue;
            }

            Log.Info($"Created map {mapEnt.Value.Comp.MapId} for Station zNetwork at level {depth}");
            _map.InitializeMap(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"{stationName} [{depth}]");
            if (_mapGridQuery.HasComp(mapEnt.Value)) //Adding zlevel map to station, if it is planetmap
                _station.AddGridToStation(ent, mapEnt.Value);
            dict.Add(mapEnt.Value, depth);
            depth++;
        }

        TryAddMapsIntoNetwork(stationNetwork, dict);
    }

    /// <summary>
    /// Initializes all uninitialized maps in the z-network.
    /// </summary>
    [PublicAPI]
    public void InitializeZNetwork(Entity<ZLevelMapNetworkComponent> network)
    {
        foreach (var (_, mapUid) in network.Comp.ZLevels)
        {
            if (!TryComp<MapComponent>(mapUid, out var mapComp))
            {
                Log.Error($"Map entity {mapUid} does not have MapComponent.");
                continue;
            }

            if (!_map.MapExists(mapComp.MapId))
            {
                Log.Error($"Map with ID {mapComp.MapId} does not exist.");
                continue;
            }

            if (_map.IsInitialized(mapComp.MapId))
            {
                Log.Debug($"Map with ID {mapComp.MapId} is already initialized.");
                continue;
            }

            _map.InitializeMap(mapComp.MapId);
            Log.Info($"Map with ID {mapComp.MapId} initialized.");
        }
    }

    /// <summary>
    /// Sets up a z-level network for a standalone map (e.g. a planet map loaded by the distress signal
    /// rule system). Looks for <see cref="StationZLevelsComponent"/> on the provided grid first, then
    /// on the map entity, and loads any configured levels above/below around <paramref name="mapUid"/>
    /// at depth 0.
    /// </summary>
    /// <param name="mapUid">The map entity that should sit at depth 0.</param>
    /// <param name="mainGridUid">Optional grid entity to check for <see cref="StationZLevelsComponent"/> first.</param>
    /// <returns>True if a network was created (or already existed), false otherwise.</returns>
    [PublicAPI]
    public bool TrySetupPlanetZLevels(EntityUid mapUid, EntityUid? mainGridUid = null)
    {
        StationZLevelsComponent? zLevelsComp = null;

        // Grid first — that's where map yaml usually puts it
        if (mainGridUid is { } grid && TryComp<StationZLevelsComponent>(grid, out var gridComp))
            zLevelsComp = gridComp;
        else if (TryComp<StationZLevelsComponent>(mapUid, out var mapComp))
            zLevelsComp = mapComp;

        if (zLevelsComp == null)
            return false;

        // Already set up? Don't create a second network.
        if (zLevelsComp.ZNetworkEntity is { } existing && !TerminatingOrDeleted(existing) &&
            TryComp<ZLevelMapNetworkComponent>(existing, out _))
            return true;

        if (!TrySetupPlanetZLevels(mapUid, zLevelsComp.MapsBelow, zLevelsComp.MapsAbove,
                zLevelsComp.ZLevelsComponentOverrides))
            return false;

        if (TryGetMapNetwork(mapUid, out var network))
            zLevelsComp.ZNetworkEntity = network.Owner;

        return true;
    }

    /// <summary>
    /// Sets up a z-level network for a standalone map from explicit above/below map lists, e.g. the
    /// <c>mapsAbove</c>/<c>mapsBelow</c> fields of a planet prototype. <paramref name="mapUid"/> sits at
    /// depth 0, the maps below take negative depths and the maps above positive ones.
    /// </summary>
    /// <param name="mapUid">The map entity that should sit at depth 0.</param>
    /// <param name="mapsBelow">Maps to load below the main map, furthest first.</param>
    /// <param name="mapsAbove">Maps to load above the main map, closest first.</param>
    /// <param name="components">Optional components shared by every level of the new network.</param>
    /// <returns>True if a network was created (or already existed), false otherwise.</returns>
    [PublicAPI]
    public bool TrySetupPlanetZLevels(
        EntityUid mapUid,
        List<ResPath> mapsBelow,
        List<ResPath> mapsAbove,
        ComponentRegistry? components = null)
    {
        if (!_cfg.GetCVar(CCVars.ZLevelsLoadPlanet))
        {
            Log.Info($"Planet z-levels are disabled by {CCVars.ZLevelsLoadPlanet.Name}, skipping for {MetaData(mapUid).EntityName}.");
            return true;
        }

        if (mapsBelow.Count == 0 && mapsAbove.Count == 0)
            return false;

        // Already part of a network? Don't create a second one.
        if (TryGetMapNetwork(mapUid, out _))
            return true;

        var mapName = MetaData(mapUid).EntityName;
        var network = CreateMapNetwork(components);
        _meta.SetEntityName(network.Owner, $"Planet z-Network: {mapName}");

        var dict = new Dictionary<EntityUid, int> { { mapUid, 0 } };

        // Loading maps below first
        var depth = mapsBelow.Count * -1;
        foreach (var path in mapsBelow)
        {
            TryLoadPlanetZLevel(path, depth, mapName, dict);
            depth++;
        }

        // Loading maps above next
        depth = 1;
        foreach (var path in mapsAbove)
        {
            TryLoadPlanetZLevel(path, depth, mapName, dict);
            depth++;
        }

        if (!TryAddMapsIntoNetwork(network, dict))
        {
            Log.Error($"Failed to register maps into planet z-network for {mapName}!");
            return false;
        }

        Log.Info($"Set up planet z-network for {mapName} with {dict.Count} levels.");
        return true;
    }

    /// <summary>
    /// Loads and initializes a single z-level map for a standalone z-network, names it and registers it
    /// in <paramref name="maps"/> at <paramref name="depth"/>.
    /// </summary>
    private bool TryLoadPlanetZLevel(
        ResPath path,
        int depth,
        string mapName,
        Dictionary<EntityUid, int> maps)
    {
        if (!_mapLoader.TryLoadMap(path, out var mapEnt, out _))
        {
            Log.Error($"Failed to load map {path} for planet zNetwork at depth {depth}!");
            return false;
        }

        var mapId = mapEnt.Value.Comp.MapId;

        // RMC planet z-levels must participate in tactical map and planet systems just like the
        // main planet map. Add the components before map initialization so their MapInit handlers fire.
        EnsureComp<RMCPlanetComponent>(mapEnt.Value);
        EnsureComp<TacticalMapComponent>(mapEnt.Value);

        if (!_map.IsInitialized(mapId))
            _map.InitializeMap(mapId);

        Log.Info($"Created map {mapId} for planet zNetwork at level {depth}");
        _meta.SetEntityName(mapEnt.Value, $"{mapName} [{depth}]");
        maps[mapEnt.Value] = depth;
        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        UpdateView(frameTime);
    }
}