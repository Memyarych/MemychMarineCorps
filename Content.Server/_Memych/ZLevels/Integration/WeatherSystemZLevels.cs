using Content.Server._Memych.ZLevels.Core;
using Content.Shared.Weather;
using Robust.Shared.Map.Components;

namespace Content.Server.Weather;

public sealed partial class WeatherSystem
{
    [Dependency] private ZLevelsSystem _zLevels = default!;

    private readonly List<EntityUid> _weatherTargets = new();

    private void SetWeatherZLevels(EntityUid mapUid, WeatherPrototype? weather, TimeSpan? endTime)
    {
        // Apply to every z-level of the target's network in the same tick so the weather is
        // synchronized vertically (same start and end time on each level).
        _weatherTargets.Clear();
        _zLevels.CollectZNetworkMaps(mapUid, _weatherTargets);

        foreach (var target in _weatherTargets)
        {
            if (!TryComp<MapComponent>(target, out var mapComp))
                continue;

            SetWeather(mapComp.MapId, weather, endTime);
        }
    }
}
