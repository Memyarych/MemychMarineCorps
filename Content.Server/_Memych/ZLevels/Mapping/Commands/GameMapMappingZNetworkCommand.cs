using Content.Server._Memych.ZLevels.Core;
using Content.Server._Memych.ZLevels.Core.Components;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.Maps;
using Content.Server.Maps;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Memych.ZLevels.Mapping.Commands;

[AdminCommand(AdminFlags.Server | AdminFlags.Mapping)]
public sealed partial class GameMapMappingZNetworkCommand : LocalizedEntityCommands
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IComponentFactory _compFactory = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private ZLevelsSystem _zLevel = default!;
    [Dependency] private MetaDataSystem _meta = default!;
    [Dependency] private MapSystem _map = default!;

    public override string Command => "znetwork-gamemap-mapping";
    public override string Description => "Load existed game map prototype as ZNetwork for mapping";

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        var options = new List<CompletionOption>();
        foreach (var map in _proto.EnumeratePrototypes<GameMapPrototype>())
        {
            var hasZLevels = false;
            foreach (var station in map.Stations.Values)
            {
                if (station.StationComponentOverrides.TryGetComponent<StationZLevelsComponent>(_compFactory, out var zNetwork))
                {
                    if (zNetwork.MapsAbove.Count > 0 || zNetwork.MapsBelow.Count > 0)
                    {
                        hasZLevels = true;
                        break;
                    }
                }
            }

            if (hasZLevels)
                options.Add(new CompletionOption(map.ID, map.MapName));
        }

        return CompletionResult.FromHintOptions(options, "GameMapPrototype with StationZLevelsComponent");
    }

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length != 1)
        {
            shell.WriteError("Wrong arguments count.");
            return;
        }

        if (!_proto.Resolve<GameMapPrototype>(args[0], out var mapProto))
        {
            shell.WriteError($"Unknown GameMapPrototype {args[0]}");
            return;
        }

        StationZLevelsComponent? zNetwork = null;
        foreach (var station in mapProto.Stations.Values)
        {
            if (station.StationComponentOverrides.TryGetComponent<StationZLevelsComponent>(_compFactory, out var zNet))
            {
                zNetwork = zNet;
                break;
            }
        }

        if (zNetwork == null)
        {
            shell.WriteError($"No station with StationZLevelsComponent found in map {mapProto.ID}");
            return;
        }

        var network = _zLevel.CreateMapNetwork(zNetwork.ZLevelsComponentOverrides);
        _meta.SetEntityName(network, $"Mapping zNetwork: {mapProto.MapName}");
        Dictionary<EntityUid, int> dict = new();

        List<MapId> createdMaps = new();

        var opts = new DeserializationOptions { StoreYamlUids = true };

        if (!_mapLoader.TryLoadMap(mapProto.MapPath, out var defaultMapEnt, out _, opts))
        {
            shell.WriteError($"Failed to load default zNetwork map: {mapProto.MapPath.ToString()}!");
            return;
        }
        dict.Add(defaultMapEnt.Value, 0);
        createdMaps.Add(defaultMapEnt.Value.Comp.MapId);
        _meta.SetEntityName(defaultMapEnt.Value, $"Mapping {mapProto.MapName}");

        var depth = zNetwork.MapsBelow.Count * -1;
        foreach (var path in zNetwork.MapsBelow)
        {
            if (!_mapLoader.TryLoadMap(path, out var mapEnt, out _, opts))
            {
                shell.WriteError($"Failed to load zNetwork map (depth {depth}): {path.ToString()}!");
                return;
            }

            dict.Add(mapEnt.Value, depth);
            createdMaps.Add(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"Mapping {mapProto.MapName} [{depth}]");
            depth++;
        }

        depth = 1;
        foreach (var path in zNetwork.MapsAbove)
        {
            if (!_mapLoader.TryLoadMap(path, out var mapEnt, out _, opts))
            {
                shell.WriteError($"Failed to load zNetwork map (depth {depth}): {path.ToString()}!");
                return;
            }

            dict.Add(mapEnt.Value, depth);
            createdMaps.Add(mapEnt.Value.Comp.MapId);
            _meta.SetEntityName(mapEnt.Value, $"Mapping {mapProto.MapName} [{depth}]");
            depth++;
        }

        var success = true;
        foreach (var mapId in createdMaps)
        {
            if (!_map.MapExists(mapId))
            {
                success = false;
                shell.WriteError($"For some reason some maps dont exist after loading! MapId: {mapId}");
            }
        }

        if (!_zLevel.TryAddMapsIntoNetwork(network, dict))
        {
            shell.WriteError($"Failed to create zNetwork from loaded maps!");
            return;
        }

        if (!success)
        {
            shell.WriteError("Unloading all created maps...");
            foreach (var mapId in createdMaps)
            {
                _map.DeleteMap(mapId);
            }
            EntityManager.QueueDeleteEntity(network);
            return;
        }

        if (player.AttachedEntity is { Valid: true } playerEntity &&
            (EntityManager.GetComponent<MetaDataComponent>(playerEntity).EntityPrototype is not { } proto || proto != GameTicker.AdminObserverPrototypeName))
        {
            shell.ExecuteCommand("aghost");
        }

        shell.ExecuteCommand("changecvar events.enabled false");
        shell.ExecuteCommand("changecvar shuttle.auto_call_time 0");

        shell.ExecuteCommand($"tp 0 0 {defaultMapEnt.Value.Comp.MapId}");
        shell.RemoteExecuteCommand("mappingclientsidesetup");
        foreach (var mapId in createdMaps)
        {
            DebugTools.Assert(_map.IsPaused(mapId));
        }
    }
}