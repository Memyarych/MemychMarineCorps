using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Weapons.Ranged.Flamer;

public abstract partial class SharedRMCFlamerSystem
{
    [Dependency] private SharedZLevelsSystem _zLevels = default!;

    private bool TryResolveZLevelFireSpawn(MapCoordinates coordinates, out MapCoordinates spawnCoordinates)
    {
        spawnCoordinates = coordinates;
        if (!_zLevels.TryGetOpenSpaceDrop(coordinates, out var landing))
            return true;

        // The flame fell through an open-space tile; spawn it on the floor below instead.
        if (landing is not { } floorCoordinates)
            return false;

        spawnCoordinates = floorCoordinates;
        return true;
    }
}
