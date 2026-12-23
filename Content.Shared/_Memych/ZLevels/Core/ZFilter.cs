using System.Numerics;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using JetBrains.Annotations;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

namespace Content.Shared._Memych.ZLevels.Core;

/// <summary>
/// Memych-specific filter factory methods that extend <see cref="Filter"/> functionality
/// for ZLevels support
/// </summary>
public static class ZFilter
{
    /// <summary>
    /// A filter with every player whose PVS overlaps this point, excluding the origin entity,
    /// plus players on adjacent z-levels who can visually see the origin's position:
    /// </summary>
    [PublicAPI]
    public static Filter ZPvsExcept(EntityUid origin, IEntityManager? entManager = null)
    {
        IoCManager.Resolve(ref entManager);

        var filter = Filter.PvsExcept(origin, entityManager: entManager);

        var zSystem = entManager.System<SharedZLevelsSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();

        var xform = entManager.GetComponent<TransformComponent>(origin);

        var worldPos = transformSystem.GetWorldPosition(origin);

        if (xform.MapUid is not { } currentMap)
            return filter;

        AddVisibleZLevelPvs(filter, entManager, zSystem, currentMap, worldPos);

        return filter;
    }

    /// <summary>
    /// A filter with every player whose PVS overlaps this point, plus players on adjacent z-levels who can visually see the origin's position:
    /// </summary>
    [PublicAPI]
    public static Filter ZPvs(EntityUid origin, IEntityManager? entManager = null)
    {
        IoCManager.Resolve(ref entManager);

        var filter = Filter.Pvs(origin, entityManager: entManager);

        var zSystem = entManager.System<SharedZLevelsSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();

        var xform = entManager.GetComponent<TransformComponent>(origin);

        var worldPos = transformSystem.GetWorldPosition(origin);

        if (xform.MapUid is not { } currentMap)
            return filter;

        AddVisibleZLevelPvs(filter, entManager, zSystem, currentMap, worldPos);

        return filter;
    }

    private static void AddVisibleZLevelPvs(
        Filter filter,
        IEntityManager entManager,
        SharedZLevelsSystem zSystem,
        EntityUid currentMap,
        Vector2 worldPos)
    {
        for (var direction = -1; direction <= 1; direction += 2)
        {
            var maxLevels = direction > 0
                ? SharedZLevelsSystem.MaxZLevelsAboveRendering
                : SharedZLevelsSystem.MaxZLevelsBelowRendering;

            for (var i = 1; i <= maxLevels; i++)
            {
                if (!zSystem.TryMapOffset(currentMap, direction * i, out var map))
                    continue;

                if (entManager.TryGetComponent<MapComponent>(map, out var mapComp))
                {
                    var mapCoord = new MapCoordinates(worldPos, mapComp.MapId);
                    filter.AddPlayersByPvs(mapCoord);
                }
            }
        }
    }

    /// <summary>
    /// Adds every player within <paramref name="range"/> tiles (horizontal / world distance) of
    /// <paramref name="position"/>, including players on other z-levels of the same network.
    /// </summary>
    [PublicAPI]
    public static Filter AddInRangeZLevels(this Filter filter, MapCoordinates position, float range,
        ISharedPlayerManager? playerMan = null, IEntityManager? entMan = null)
    {
        return AddOrRemoveInRangeZLevels(filter, position, range, playerMan, entMan, add: true);
    }

    /// <summary>
    /// Removes every player within <paramref name="range"/> tiles (horizontal / world distance) of
    /// <paramref name="position"/>, including players on other z-levels of the same network.
    /// </summary>
    [PublicAPI]
    public static Filter RemoveInRangeZLevels(this Filter filter, MapCoordinates position, float range,
        ISharedPlayerManager? playerMan = null, IEntityManager? entMan = null)
    {
        return AddOrRemoveInRangeZLevels(filter, position, range, playerMan, entMan, add: false);
    }

    /// <summary>
    /// Every map connected to <paramref name="mapUid"/>: its z-network when registered, plus any
    /// manually linked neighbours from <see cref="SharedZLevelsSystem.TryMapUp"/> and
    /// <see cref="SharedZLevelsSystem.TryMapDown"/> (used by map setups without a network entity).
    /// </summary>
    private static List<EntityUid> GetConnectedMaps(
        IEntityManager entMan,
        SharedZLevelsSystem zSystem,
        EntityUid mapUid)
    {
        var maps = new List<EntityUid> { mapUid };
        var seen = new HashSet<EntityUid> { mapUid };

        if (entMan.TryGetComponent<ZLevelMapComponent>(mapUid, out var zMap) &&
            zMap.NetworkUid.IsValid() &&
            entMan.EntityExists(zMap.NetworkUid))
        {
            zSystem.CollectZNetworkMaps(mapUid, maps);
            foreach (var map in maps)
                seen.Add(map);
        }

        var current = mapUid;
        for (var i = 0; i < 64 && zSystem.TryMapUp(current, out var above); i++)
        {
            if (seen.Add(above.Owner))
                maps.Add(above.Owner);
            current = above.Owner;
        }

        current = mapUid;
        for (var i = 0; i < 64 && zSystem.TryMapDown(current, out var below); i++)
        {
            if (seen.Add(below.Owner))
                maps.Add(below.Owner);
            current = below.Owner;
        }

        return maps;
    }

    private static Filter AddOrRemoveInRangeZLevels(Filter filter, MapCoordinates position, float range,
        ISharedPlayerManager? playerMan, IEntityManager? entMan, bool add)
    {
        IoCManager.Resolve(ref playerMan, ref entMan);

        var maps = entMan.System<SharedMapSystem>();
        if (!maps.TryGetMap(position.MapId, out var mapUid) || mapUid is null)
            return filter;

        var zSystem = entMan.System<SharedZLevelsSystem>();
        var connectedMaps = GetConnectedMaps(entMan, zSystem, mapUid.Value);

        var mapIds = new HashSet<MapId>();
        foreach (var map in connectedMaps)
        {
            if (entMan.TryGetComponent<MapComponent>(map, out var mapComp))
                mapIds.Add(mapComp.MapId);
        }

        mapIds.Add(position.MapId);

        var xformQuery = entMan.GetEntityQuery<TransformComponent>();
        var xformSystem = entMan.System<SharedTransformSystem>();

        Predicate<ICommonSession> predicate = session =>
            session.AttachedEntity is { } attached &&
            xformQuery.TryGetComponent(attached, out var xform) &&
            mapIds.Contains(xform.MapID) &&
            (xformSystem.GetWorldPosition(xform) - position.Position).LengthSquared() < range * range;

        return add
            ? filter.AddWhere(predicate, playerMan)
            : filter.RemoveWhere(predicate);
    }
}