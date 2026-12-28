using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Atmos;

public abstract partial class SharedRMCFlammableSystem
{
    [Dependency] private SharedZLevelsSystem _zLevels = default!;

    /// <summary>
    /// Resolves where a tile fire should spawn. Tile fires do not stay on z-level open space:
    /// they fall through to the first solid floor below, or are not spawned if the opening leads
    /// out of the z-level network.
    /// </summary>
    private bool TryResolveZLevelFireSpawn(EntityCoordinates coordinates, out EntityCoordinates spawnCoordinates)
    {
        spawnCoordinates = coordinates;

        var mapCoordinates = _transform.ToMapCoordinates(coordinates);
        if (!_zLevels.TryGetOpenSpaceDrop(mapCoordinates, out var landing))
            return true;

        // The tile fire fell through an open-space tile; spawn it on the floor below instead.
        if (landing is not { } floorCoordinates)
            return false;

        spawnCoordinates = _transform.ToCoordinates(floorCoordinates);
        return true;
    }
}
