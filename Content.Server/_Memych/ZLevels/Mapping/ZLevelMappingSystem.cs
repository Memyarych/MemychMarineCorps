using Content.Server._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.Components;
using Robust.Shared.Analyzers;
using Robust.Shared.Map.Components;

namespace Content.Server._Memych.ZLevels.Mapping;

public sealed partial class ZLevelMappingSystem : EntitySystem
{
    [Dependency] private ZLevelsSystem _zLevels = default!;
    [Dependency] private SharedMapSystem _map = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZLevelMapComponent, MapAddedIntoZNetworkEvent>(OnAddedIntoZNetwork);
        SubscribeLocalEvent<ZLevelMapComponent, MapInitEvent>(OnMapInit);
    }

    private void OnAddedIntoZNetwork(Entity<ZLevelMapComponent> ent, ref MapAddedIntoZNetworkEvent args)
    {
        if (_map.IsInitialized(ent))
            EntityManager.AddComponents(ent, args.Network.Comp.Components);
        else
        {
            var hasInitializedMaps = false;
            foreach (var existingMapUid in args.Network.Comp.ZLevels.Values)
            {
                if (existingMapUid.HasValue && _map.IsInitialized(existingMapUid.Value))
                {
                    hasInitializedMaps = true;
                    break;
                }
            }

            if (hasInitializedMaps)
                _map.InitializeMap(ent.Owner);
        }
    }

    private void OnMapInit(Entity<ZLevelMapComponent> ent, ref MapInitEvent args)
    {
        if (!_zLevels.TryGetMapNetwork(ent, out var network))
            return;

        EntityManager.AddComponents(ent, network.Comp.Components);
    }
}