using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared._RMC14.Light;
using Content.Shared.Light.Components;
using Content.Shared.Weather;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Shared._RMC14.Weather;

public sealed partial class RMCWeatherSystem
{
    [Dependency] private SharedZLevelsSystem _zLevels = default!;

    private readonly List<EntityUid> _networkMapUids = new();
    private readonly HashSet<MapId> _networkMapIds = new();

    /// <summary>
    /// Checks whether two maps belong to the same z-level network, so one weather cycle can drive
    /// every level of a planet.
    /// </summary>
    public bool AreMapsInSameNetwork(MapId a, MapId b)
    {
        if (a == b)
            return true;

        if (!_mapSystem.TryGetMap(a, out var mapA) ||
            !_mapSystem.TryGetMap(b, out var mapB))
        {
            return false;
        }

        return _zLevels.TryGetZLevelOffset(mapA.Value, mapB.Value, out _);
    }

    /// <summary>
    /// Fills <paramref name="maps"/> with every map of the network that contains <paramref name="mapId"/>.
    /// A map outside of any network yields just itself.
    /// </summary>
    private void GetWeatherNetworkMapUids(MapId mapId, List<EntityUid> maps)
    {
        maps.Clear();
        if (!_mapSystem.TryGetMap(mapId, out var mapUid))
            return;

        _zLevels.CollectZNetworkMaps(mapUid.Value, maps);
    }

    /// <summary>
    /// Fills <paramref name="mapIds"/> with the ids of every map that should receive weather from
    /// the cycle on <paramref name="mapId"/>.
    /// </summary>
    private void GetWeatherNetworkMapIds(MapId mapId, HashSet<MapId> mapIds)
    {
        mapIds.Clear();
        GetWeatherNetworkMapUids(mapId, _networkMapUids);

        foreach (var uid in _networkMapUids)
        {
            if (TryComp<MapComponent>(uid, out var map))
                mapIds.Add(map.MapId);
        }

        if (mapIds.Count == 0)
            mapIds.Add(mapId);
    }

    private void ApplyZLevelLightning(Entity<RMCWeatherCycleComponent> ent, RMCWeatherEvent weatherEvent)
    {
        var lightningEffect = _rmcLight.ProcessPrototype(_random.Pick(weatherEvent.LightningEffects));
        var sound = _audio.ResolveSound(weatherEvent.LightningSound);

        // Flash every level of the network with the same sequence so the storm looks synchronized.
        GetWeatherNetworkMapUids(Transform(ent).MapID, _networkMapUids);
        foreach (var mapUid in _networkMapUids)
        {
            EnsureComp<RMCAmbientLightComponent>(mapUid, out var lightComp);
            EnsureComp<MapLightComponent>(mapUid, out var mapLightComp);

            // The lightning color sequences animate black to black, so skip if something else is already driving light.
            if (lightComp.IsAnimating || mapLightComp.AmbientLightColor != Color.Black)
                continue;

            _rmcLight.SetColor((mapUid, lightComp), lightningEffect, weatherEvent.LightningDuration);

            if (TryComp<MapComponent>(mapUid, out var map))
                _audio.PlayGlobal(sound, Filter.BroadcastMap(map.MapId), true);
        }
    }

    private void SetWeatherNetwork(MapId mapId, WeatherPrototype weatherProto, TimeSpan? endTime)
    {
        GetWeatherNetworkMapUids(mapId, _networkMapUids);
        foreach (var uid in _networkMapUids)
        {
            if (TryComp<MapComponent>(uid, out var map))
                _weather.SetWeather(map.MapId, weatherProto, endTime);
        }
    }

    private void ClearWeatherNetwork(MapId mapId)
    {
        GetWeatherNetworkMapUids(mapId, _networkMapUids);
        foreach (var uid in _networkMapUids)
        {
            if (TryComp<MapComponent>(uid, out var map))
                _weather.SetWeather(map.MapId, null, null);
        }
    }

    private bool TryPlayPhysicalWeatherSirensOnNetwork(MapId mapId, RMCWeatherEvent weatherEvent)
    {
        GetWeatherNetworkMapIds(mapId, _networkMapIds);

        var played = false;
        foreach (var id in _networkMapIds)
            played |= TryPlayPhysicalWeatherSirens(id, weatherEvent);

        return played;
    }

    private void PlayWeatherWarningSoundOnNetwork(SoundSpecifier warningSound, MapId mapId)
    {
        GetWeatherNetworkMapIds(mapId, _networkMapIds);

        var sound = _audio.ResolveSound(warningSound);
        foreach (var id in _networkMapIds)
            _audio.PlayGlobal(sound, Filter.BroadcastMap(id), true);
    }
}
