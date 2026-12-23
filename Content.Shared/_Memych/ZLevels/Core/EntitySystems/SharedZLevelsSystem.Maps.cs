using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared.CCVar;
using Content.Shared.Chasm;
using JetBrains.Annotations;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._Memych.ZLevels.Core.EntitySystems;

public abstract partial class SharedZLevelsSystem
{
    /// <summary>
    /// Checks whether the map is in the zLevels network. If so, returns true and the current depth + Entity of the current zLevels network.
    /// </summary>
    [PublicAPI]
    public bool TryGetMapNetwork(EntityUid mapUid, out Entity<ZLevelMapNetworkComponent> zLevel)
    {
        zLevel = default;
        if (!_zMapQuery.TryComp(mapUid, out var zMap))
            return false;

        var networkUid = zMap.NetworkUid;
        if (TerminatingOrDeleted(networkUid))
        {
            Log.Warning($"Trying access to terminated z-network, map: {mapUid}, outdated network uid: {networkUid}");
            return false;
        }

        if (!_zNetworkQuery.TryComp(networkUid, out var zNetworkComponent))
        {
            Log.Warning($"Trying access to z-network without component??? WHY?! map: {mapUid}, network uid: {networkUid}");
            return false;
        }

        zLevel = (networkUid, zNetworkComponent);
        return true;
    }

    /// <summary>
    /// Collects the given map and every other map that shares its z-level network.
    /// A map outside of any network is added on its own, so callers can treat the result as
    /// "the target and everything vertically connected to it".
    /// </summary>
    [PublicAPI]
    public void CollectZNetworkMaps(EntityUid mapUid, List<EntityUid> maps)
    {
        if (!TryGetMapNetwork(mapUid, out var network))
        {
            if (!maps.Contains(mapUid))
                maps.Add(mapUid);

            return;
        }

        foreach (var (other, _) in network.Comp.ZLevelByEntity)
        {
            if (other == EntityUid.Invalid || TerminatingOrDeleted(other) || maps.Contains(other))
                continue;

            maps.Add(other);
        }
    }

    [PublicAPI]
    public bool TryMapOffset(Entity<ZLevelMapComponent?> entity, int offset, out Entity<ZLevelMapComponent> output)
    {
        return TryMapOffset(entity, offset, out output, out _);
    }

    [PublicAPI]
    public bool TryMapOffset(Entity<ZLevelMapComponent?> entity, int offset, out Entity<ZLevelMapComponent> output, [NotNullWhen(true)] out MapComponent? mapComponent)
    {
        output = default;
        mapComponent = null;

        if (MapOffset(entity, offset) is not { } result)
            return false;

        if (!TryComp(result, out mapComponent))
            return false;

        output = result;
        return true;
    }

    [PublicAPI]
    public bool TryMapUp(Entity<ZLevelMapComponent?> inputMapUid, out Entity<ZLevelMapComponent> aboveMapUid) =>
        TryMapOffset(inputMapUid, 1, out aboveMapUid);

    [PublicAPI]
    public bool TryMapDown(Entity<ZLevelMapComponent?> inputMapUid, out Entity<ZLevelMapComponent> belowMapUid) =>
        TryMapOffset(inputMapUid, -1, out belowMapUid);

    /// <summary>
    /// Returns how many z-levels apart two maps in the same z-network are (positive if <paramref name="mapB"/>
    /// is above <paramref name="mapA"/>, negative if below). O(1) via <see cref="ZLevelMapComponent.Depth"/>,
    /// unlike walking <see cref="TryMapOffset"/> level by level.
    /// </summary>
    [PublicAPI]
    public bool TryGetZLevelOffset(Entity<ZLevelMapComponent?> mapA, Entity<ZLevelMapComponent?> mapB, out int offset)
    {
        offset = 0;

        if (mapA.Owner == mapB.Owner)
            return true;

        if (!Resolve(mapA, ref mapA.Comp, false) || !Resolve(mapB, ref mapB.Comp, false))
            return false;

        if (mapA.Comp.NetworkUid.IsValid() &&
            mapA.Comp.NetworkUid == mapB.Comp.NetworkUid)
        {
            offset = mapB.Comp.Depth - mapA.Comp.Depth;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns a list of all maps above the specified map. The closest map at the top is returned first.
    /// </summary>
    [PublicAPI]
    public List<EntityUid> GetAllMapsAbove(Entity<ZLevelMapComponent> entity)
    {
        if (!_zNetworkQuery.TryComp(entity.Comp.NetworkUid, out var network) || entity.Comp.Depth >= network.SortedMax)
            return new List<EntityUid>();

        var startIndex = entity.Comp.Depth < network.SortedMin ? 0 : entity.Comp.Depth - network.SortedMin + 1;
        var estimatedCount = network.SortedZLevels.Count - startIndex;
        var result = new List<EntityUid>(estimatedCount);
        var zLevels = network.SortedZLevels;

        for (var i = startIndex; i < zLevels.Count; i++)
        {
            var uid = zLevels[i];
            if (uid == EntityUid.Invalid)
                continue;

            if (_zMapQuery.HasComp(uid))
                result.Add(uid);
        }

        return result;
    }

    /// <summary>
    /// Returns a list of all maps above the specified map. The closest map at the top is returned first.
    /// </summary>
    [PublicAPI]
    public void GetAllMapsAbove(Entity<ZLevelMapComponent> entity, List<EntityUid> result)
    {
        result.Clear();

        if (!_zNetworkQuery.TryComp(entity.Comp.NetworkUid, out var network) || entity.Comp.Depth >= network.SortedMax)
            return;

        var startIndex = entity.Comp.Depth < network.SortedMin ? 0 : entity.Comp.Depth - network.SortedMin + 1;
        var zLevels = network.SortedZLevels;

        for (var i = startIndex; i < zLevels.Count; i++)
        {
            var uid = zLevels[i];

            if (uid.IsValid() && _zMapQuery.HasComp(uid))
                result.Add(uid);
        }
    }

    /// <summary>
    /// Returns a list of all maps below the specified map. The closest map at the bottom is returned first.
    /// </summary>
    [PublicAPI]
    public List<EntityUid> GetAllMapsBelow(Entity<ZLevelMapComponent> entity)
    {
        if (!_zNetworkQuery.TryComp(entity.Comp.NetworkUid, out var network) || entity.Comp.Depth <= network.SortedMin)
            return new List<EntityUid>();

        var endIndex = entity.Comp.Depth - network.SortedMin;
        var result = new List<EntityUid>(endIndex);
        var zLevels = network.SortedZLevels;

        for (var i = endIndex - 1; i >= 0; i--)
        {
            var uid = zLevels[i];
            if (uid == EntityUid.Invalid)
                continue;

            if (_zMapQuery.HasComp(uid))
                result.Add(uid);
        }

        return result;
    }

    /// <summary>
    /// Effective distance between two entities across z-levels: planar distance plus the vertical
    /// cost of their depth difference, using the same scale murk sources use to punch through
    /// floors (see <c>Content.Shared._Memych.Murk.SharedMurkSystem.ZDistancePerLevel</c>).
    /// Returns false if the entities aren't on connected z-levels.
    /// </summary>
    [PublicAPI]
    public bool TryGetEffectiveDistance(EntityUid a, EntityUid b, out float distance)
    {
        distance = 0f;

        if (!_transformQuery.TryComp(a, out var xformA) || !_transformQuery.TryComp(b, out var xformB))
            return false;

        if (xformA.MapUid is not { } mapA || xformB.MapUid is not { } mapB)
            return false;

        if (!TryGetZLevelOffset(mapA, mapB, out var zOffset))
            return false;

        var planar = Vector2.Distance(_transform.GetWorldPosition(a), _transform.GetWorldPosition(b));
        var vertical = zOffset * ZLevelOffset * _config.GetCVar(CCVars.ZLevelsMurkZScale);
        distance = MathF.Sqrt(planar * planar + vertical * vertical);
        return true;
    }

    private Entity<ZLevelMapComponent>? MapOffset(Entity<ZLevelMapComponent?> entity, int offset)
    {
        if (!Resolve(entity, ref entity.Comp, false))
            return null;

        var target = offset switch
        {
            1 => entity.Comp.MapAbove,
            -1 => entity.Comp.MapBelow,
            _ => null,
        };

        if (target is not null && _zMapQuery.TryComp(target.Value, out var component))
            return (target.Value, component);

        if (!_zNetworkQuery.TryComp(entity.Comp.NetworkUid, out var network))
            return null;

        if (!network.ZLevels.TryGetValue(entity.Comp.Depth + offset, out var targetId))
            return null;

        return _zMapQuery.TryComp(targetId, out var comp)
            ? (targetId.Value, comp)
            : null;
    }
}