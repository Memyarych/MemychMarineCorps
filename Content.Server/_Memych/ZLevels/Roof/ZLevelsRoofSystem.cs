using System.Linq;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Roof;
using Content.Shared.Light.Components;
using Robust.Shared.Map.Components;

namespace Content.Server._Memych.ZLevels.Roof;

public sealed partial class ZLevelsRoofSystem : SharedZLevelsRoofSystem
{
    private readonly HashSet<Vector2i> _roofMap = new();
    private readonly HashSet<Vector2i> _weatherMap = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZLevelMapNetworkUpdatedEvent>(OnMapNetworkUpdated);
        SubscribeLocalEvent<ZLevelRoofComponent, ComponentStartup>(OnZLevelRoofStartup);
        SubscribeLocalEvent<ZLevelRoofComponent, TileChangedEvent>(OnTileChanged);
    }

    private void OnMapNetworkUpdated(ref ZLevelMapNetworkUpdatedEvent args)
    {
        if (!TryComp<ZLevelMapNetworkComponent>(args.Network, out var network))
            return;

        RecalculateMapRoofs((args.Network, network));
    }

    private void OnZLevelRoofStartup(Entity<ZLevelRoofComponent> ent, ref ComponentStartup args)
    {
        if (!ZMapQuery.HasComp(ent) || !ZLevel.TryGetMapNetwork(ent.Owner, out var network))
            return;

        RecalculateMapRoofs(network);
    }

    private void OnTileChanged(Entity<ZLevelRoofComponent> ent, ref TileChangedEvent args)
    {
        if (!GridQuery.TryComp(ent, out var currentMapGrid))
            return;
        if (!RoofQuery.TryComp(ent, out var currentRoof))
            return;
        if (!ZMapQuery.TryComp(ent, out var zLevelMapComp))
            return;

        if (args.Changes.Length == 0)
            return;

        var mapsBelow = ZLevel.GetAllMapsBelow((ent, zLevelMapComp));
        if (mapsBelow.Count == 0)
            return;

        var covers = new (Vector2i Indices, bool Shadow, bool Weather)[args.Changes.Length];
        for (var i = 0; i < args.Changes.Length; i++)
        {
            var change = args.Changes[i];
            var shadow = Roof.IsRooved((ent, currentMapGrid, currentRoof), change.GridIndices) ||
                         CastsShadow(change.NewTile);
            var weather = IsWeatherBlocked((ent, ent.Comp), change.GridIndices) ||
                          BlocksWeather(change.NewTile);
            covers[i] = (change.GridIndices, shadow, weather);
        }

        foreach (var mapBelow in mapsBelow)
        {
            if (!GridQuery.TryComp(mapBelow, out var mapGridBelow))
                continue;

            var roofBelow = EnsureComp<RoofComponent>(mapBelow);
            ZRoofQuery.TryComp(mapBelow, out var zRoofBelow);

            for (var i = 0; i < covers.Length; i++)
            {
                ref var cover = ref covers[i];

                Roof.SetRoof((mapBelow, mapGridBelow, roofBelow), cover.Indices, cover.Shadow);
                if (zRoofBelow is not null)
                    SetWeatherBlocked((mapBelow, zRoofBelow), cover.Indices, cover.Weather);

                if (!Map.TryGetTile(mapGridBelow, cover.Indices, out var tile))
                    continue;

                cover.Shadow |= CastsShadow(tile);
                cover.Weather |= BlocksWeather(tile);
            }
        }
    }

    private void RecalculateMapRoofs(Entity<ZLevelMapNetworkComponent> network)
    {
        _roofMap.Clear();
        _weatherMap.Clear();

        List<EntityUid> sortedMaps = new();
        foreach (var mapUid in network.Comp.ZLevels
                     .OrderByDescending(kv => kv.Key)
                     .Select(kv => kv.Value)
                     .Where(uid => uid.HasValue)
                     .Select(uid => uid!.Value))
        {
            sortedMaps.Add(mapUid);
        }

        foreach (var map in sortedMaps)
        {
            if (!GridQuery.TryComp(map, out var mapGrid))
                continue;

            var roofComp = EnsureComp<RoofComponent>(map);
            roofComp.Data.Clear();
            Dirty(map, roofComp);
            foreach (var indices in _roofMap)
            {
                Roof.SetRoof((map, mapGrid, roofComp), indices, true);
            }

            if (ZRoofQuery.TryComp(map, out var zRoof))
            {
                zRoof.WeatherData.Clear();
                Dirty(map, zRoof);
                foreach (var indices in _weatherMap)
                {
                    SetWeatherBlocked((map, zRoof), indices, true);
                }
            }

            var enumerator = Map.GetAllTiles(map, mapGrid);
            while (enumerator.MoveNext(out var tileRef))
            {
                if (CastsShadow(tileRef.Value.Tile))
                    _roofMap.Add(tileRef.Value.GridIndices);

                if (BlocksWeather(tileRef.Value.Tile))
                    _weatherMap.Add(tileRef.Value.GridIndices);
            }
        }
    }
}