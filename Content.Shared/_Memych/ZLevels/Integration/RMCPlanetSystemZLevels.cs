using Content.Shared._Memych.ZLevels.Core.Components;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Rules;

public sealed partial class RMCPlanetSystem
{
    private bool TryPlanetToCoordinatesZLevel(Vector2i coordinates, out MapCoordinates mapCoordinates)
    {
        EntityUid? fallbackMap = null;
        var planets = EntityQueryEnumerator<RMCPlanetComponent>();
        while (planets.MoveNext(out var uid, out var planet))
        {
            if (TryComp(uid, out ZLevelMapComponent? zMap) && zMap.Depth != 0)
            {
                fallbackMap ??= uid;
                continue;
            }

            mapCoordinates = new MapCoordinates(coordinates - planet.Offset, _transform.GetMapId(uid));
            return true;
        }

        if (fallbackMap is { } map &&
            TryComp(map, out RMCPlanetComponent? fallbackPlanet))
        {
            mapCoordinates = new MapCoordinates(coordinates - fallbackPlanet.Offset, _transform.GetMapId(map));
            return true;
        }

        mapCoordinates = default;
        return false;
    }
}
