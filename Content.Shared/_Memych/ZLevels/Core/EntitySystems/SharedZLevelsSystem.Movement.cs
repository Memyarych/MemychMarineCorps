using System.Numerics;
using Robust.Shared.Analyzers;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using JetBrains.Annotations;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._Memych.ZLevels.Core.EntitySystems;

public abstract partial class SharedZLevelsSystem
{
    private TimeSpan _accumulatedTime = TimeSpan.Zero;
    private readonly List<EntityUid> _dirtyMovementBodies = new();

    /// <summary>
    /// Returns the last cached distance to the floor.
    /// </summary>
    /// <param name="target">The entity, the distance to the floor which we calculate</param>
    /// <returns></returns>
    [PublicAPI]
    public float DistanceToGround(Entity<ZPhysicsComponent?> target)
    {
        if (!Resolve(target, ref target.Comp, false))
            return 0;

        return target.Comp.LocalPosition - target.Comp.CachedGroundHeight;
    }

    private void OnTileChanged(Entity<ZLevelMapComponent> ent, ref TileChangedEvent args)
    {
        if (!TryComp<MapGridComponent>(args.Entity, out var grid))
            return;

        foreach (var change in args.Changes)
        {
            var mapCoords = _map.GridTileToWorld(args.Entity, grid, change.GridIndices);
            var half = grid.TileSizeHalfVector;
            var min = mapCoords.Position - half;
            var max = mapCoords.Position + half;
            var aabb = new Box2(min, max);

            var entities = _lookup.GetEntitiesIntersecting(mapCoords.MapId, aabb, LookupFlags.Uncontained);
            foreach (var uid in entities)
            {
                if (!ZPhysicsQuery.TryComp(uid, out var zComp))
                    continue;

                RequestCacheMovement((uid, zComp));
                RefreshBody((uid, zComp));
            }
        }
    }

    private void RequestCacheMovement(Entity<ZPhysicsComponent> entity, bool force = true)
    {
        var tile = _transform.GetGridOrMapTilePosition(entity);

        if (tile == entity.Comp.CachedTile && !force)
            return;

        entity.Comp.CachedTile = tile;
        entity.Comp.CachedGroundHeight = ComputeGroundHeightInternal((entity, entity), out var sticky);
        entity.Comp.CachedStickyGround = sticky;
    }

    private void OnMoveEvent(Entity<ZPhysicsComponent> entity, ref MoveEvent args)
    {
        if (_dirtyMovementBodies.Contains(entity))
            return;

        _dirtyMovementBodies.Add(entity);
    }

    private void OnZLevelMapMove(Entity<ZPhysicsComponent> ent, ref ZLevelMapMoveEvent args)
    {
        RequestCacheMovement(ent);
    }

    /// <summary>
    /// Computes the "ground height" relative to the entity's current Z-level.
    /// Returns values where 0 means ground on the same level, -1 means ground one level below,
    /// and intermediate values are possible for high ground entities (stairs).
    /// </summary>
    private float ComputeGroundHeightInternal(Entity<ZPhysicsComponent?> target, out bool stickyGround, int maxFloors = 1)
    {
        stickyGround = false;

        if (!Resolve(target, ref target.Comp, false))
            return 0;

        var xform = Transform(target);
        if (!_zMapQuery.TryComp(xform.MapUid, out var zMapComp))
            return 0;

        var worldPos = _transform.GetWorldPosition(target);

        Entity<ZLevelMapComponent> checkingMap = (xform.MapUid.Value, zMapComp);

        for (var floor = 0; floor <= maxFloors; floor++)
        {
            if (floor != 0)
            {
                if (!TryMapOffset((checkingMap.Owner, checkingMap.Comp), -floor, out var tempCheckingMap))
                    return -(floor - 1) - 0.1f;

                checkingMap = tempCheckingMap;
            }

            if (!_map.TryFindGridAt(checkingMap, worldPos, out var gridUid, out var grid))
                continue;

            var gridTile = _map.WorldToTile(gridUid, grid, worldPos);

            var query = _map.GetAnchoredEntities(gridUid, grid, gridTile);
            while (query.MoveNext(out var uid))
            {
                if (!_zHighGroundQuery.TryComp(uid, out var heightComp))
                    continue;

                var dir = Transform(uid.Value).LocalRotation.GetCardinalDir();

                var gridLocal = _map.WorldToLocal(gridUid, grid, worldPos);
                var local = new Vector2((gridLocal.X % 1 + 1) % 1, (gridLocal.Y % 1 + 1) % 1);

                var t = dir switch
                {
                    Direction.East => heightComp.Corner ? (local.X + 1f - local.Y) / 2f : local.X,
                    Direction.West => heightComp.Corner ? (1f - local.X + local.Y) / 2f : 1f - local.X,
                    Direction.North => heightComp.Corner ? (local.X + local.Y) / 2f : local.Y,
                    Direction.South => heightComp.Corner ? (1f - local.X + 1f - local.Y) / 2f : 1f - local.Y,
                    _ => 0.5f,
                };

                t = float.Clamp(t, 0f, 1f);

                var curve = heightComp.HeightCurve;
                if (curve.Count == 0)
                    continue;

                if (curve.Count == 1)
                {
                    var groundY = curve[0];
                    return -floor + groundY;
                }

                var step = 1f / (curve.Count - 1);
                var index = (int)(t / step);
                var frac = (t - index * step) / step;

                var y0 = curve[Math.Clamp(index, 0, curve.Count - 1)];
                var y1 = curve[Math.Clamp(index + 1, 0, curve.Count - 1)];

                var groundYInterp = MathHelper.Lerp(y0, y1, frac);

                if (target.Comp.Velocity < 0 && target.Comp.Velocity > -2f && heightComp.Stick)
                    stickyGround = true;

                return -floor + groundYInterp;
            }

            if (_map.TryGetTileRef(gridUid, grid, gridTile, out var tileRef) &&
                IsSolidTile(tileRef.Tile))
                return -floor;
        }

        return -maxFloors;
    }

    /// <summary>
    /// True when a tile blocks vertical z-level movement: it exists and is not an open-space hole.
    /// Open-space tiles are treated as if nothing were there, so entities fall through them.
    /// </summary>
    private bool IsSolidTile(Tile tile)
    {
        if (tile.IsEmpty)
            return false;

        return !((ContentTileDefinition) TilDefMan[tile.TypeId]).OpenSpace;
    }

    /// <summary>
    /// True when the tile at <paramref name="worldPos"/> on <paramref name="mapUid"/> is an opening
    /// (empty or an open-space tile), so anything falling from above passes through it.
    /// </summary>
    [PublicAPI]
    public bool IsOpenSpaceAt(EntityUid mapUid, Vector2 worldPos)
    {
        if (!_map.TryFindGridAt(mapUid, worldPos, out var gridUid, out var grid))
            return true;

        if (!_map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef))
            return true;

        return !IsSolidTile(tileRef.Tile);
    }

    /// <summary>
    /// If <paramref name="coordinates"/> is on an open-space tile, follows the opening downward
    /// through any further open-space tiles and returns the first floor below.
    /// </summary>
    /// <returns>
    /// True when the coordinates are over an open-space tile. <paramref name="landing"/> is then the
    /// floor below, or null when the opening leads out of the z-level network.
    /// False when the coordinates are already on a solid tile.
    /// </returns>
    [PublicAPI]
    public bool TryGetOpenSpaceDrop(MapCoordinates coordinates, out MapCoordinates? landing)
    {
        landing = null;

        if (!_map.TryGetMap(coordinates.MapId, out var mapUid) || mapUid is null)
            return false;

        if (!IsOpenSpaceAt(mapUid.Value, coordinates.Position))
            return false;

        var currentMap = mapUid.Value;
        while (TryMapDown((currentMap, null), out var belowMap))
        {
            currentMap = belowMap.Owner;
            if (!IsOpenSpaceAt(currentMap, coordinates.Position))
            {
                landing = new MapCoordinates(coordinates.Position, _transform.GetMapId(currentMap));
                return true;
            }
        }

        return true;
    }

    /// <summary>
    /// Checks whether there is a ceiling above the specified entity (tiles on the layer above).
    /// If there are no Z-levels above, false will be returned.
    /// </summary>
    [PublicAPI]
    public bool HasTileAbove(EntityUid ent, Entity<ZLevelMapComponent?>? currentMapUid = null)
    {
        currentMapUid ??= Transform(ent).MapUid;

        if (currentMapUid is null)
            return false;

        if (!TryMapUp(currentMapUid.Value, out var mapAboveUid))
            return false;

        var worldPos = _transform.GetWorldPosition(ent);
        if (!_map.TryFindGridAt(mapAboveUid, worldPos, out var gridUid, out var grid))
            return false;

        return _map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef) &&
               IsSolidTile(tileRef.Tile);
    }

    /// <summary>
    /// Checks whether there is a ceiling above the specified entity (tiles on the layer above).
    /// If there are no Z-levels above, false will be returned.
    /// </summary>
    [PublicAPI]
    public bool HasTileAbove(Vector2i indices, Entity<ZLevelMapComponent?> map)
    {
        if (!Resolve(map, ref map.Comp, false))
            return false;

        if (!TryMapUp(map, out var mapAboveUid))
            return false;

        if (!_gridQuery.TryComp(mapAboveUid, out var mapAboveGrid))
            return false;

        return _map.TryGetTileRef(mapAboveUid, mapAboveGrid, indices, out var tileRef) &&
               IsSolidTile(tileRef.Tile);
    }

    /// <summary>
    /// Checks whether any grid on the map above has a non-empty tile at the given world position.
    /// </summary>
    [PublicAPI]
    public bool HasTileAbove(Vector2 worldPos, Entity<ZLevelMapComponent?> currentMap)
    {
        if (!TryMapUp(currentMap, out var mapAboveUid))
            return false;

        if (!_map.TryFindGridAt(mapAboveUid, worldPos, out var gridUid, out var grid))
            return false;

        return _map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef) &&
               IsSolidTile(tileRef.Tile);
    }

    [PublicAPI]
    public void SetZPosition(Entity<ZPhysicsComponent?> ent, float newPosition)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        ent.Comp.LocalPosition = newPosition;
        DirtyField(ent, ent.Comp, nameof(ZPhysicsComponent.LocalPosition));
        WakeBody(ent);
    }

    [PublicAPI]
    public void UpdateGravityState(Entity<ZPhysicsComponent?> ent)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        var ev = new CheckGravityEvent();
        RaiseLocalEvent(ent.Owner, ev);

        SetZGravity(ent, ev.Gravity);
    }

    /// <summary>
    /// Recomputes <see cref="ZPhysicsComponent.VelocityRaiseEvent"/> by asking subscribers of
    /// <see cref="RefreshVelocityRaiseEvent"/> whether they need <see cref="GetZVelocityEvent"/>.
    /// Call it whenever such a subscriber may have started or stopped needing it.
    /// </summary>
    [PublicAPI]
    public void RefreshVelocityRaiseEvent(Entity<ZPhysicsComponent?> ent)
    {
        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        var ev = new RefreshVelocityRaiseEvent();
        RaiseLocalEvent(ent.Owner, ref ev);

        if (ent.Comp.VelocityRaiseEvent == ev.Raise)
            return;

        ent.Comp.VelocityRaiseEvent = ev.Raise;
        DirtyField(ent, ent.Comp, nameof(ZPhysicsComponent.VelocityRaiseEvent));
        WakeBody(ent);
    }

    private void SetZGravity(Entity<ZPhysicsComponent?> ent, float newGravityMultiplier)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        ent.Comp.GravityMultiplier = newGravityMultiplier;
        DirtyField(ent, ent.Comp, nameof(ZPhysicsComponent.GravityMultiplier));
        WakeBody(ent);
    }

    [PublicAPI]
    public void SetZVelocity(Entity<ZPhysicsComponent?> ent, float newVelocity)
    {
        if (!Resolve(ent.Owner, ref ent.Comp))
            return;

        ent.Comp.Velocity = newVelocity;
        DirtyField(ent, ent.Comp, nameof(ZPhysicsComponent.Velocity));
        WakeBody(ent);
    }

    [PublicAPI]
    public void AddZVelocity(Entity<ZPhysicsComponent?> ent, float newVelocity)
    {
        if (!Resolve(ent.Owner, ref ent.Comp, false))
            return;

        ent.Comp.Velocity += newVelocity;
        DirtyField(ent, ent.Comp, nameof(ZPhysicsComponent.Velocity));
        WakeBody(ent);
    }

    [PublicAPI]
    public bool TryMove(EntityUid ent, int offset, Entity<ZLevelMapComponent?>? map = null)
    {
        var xform = Transform(ent);

        if (xform.ParentUid != xform.GridUid)
            return false;

        map ??= xform.MapUid;

        if (map is null)
            return false;

        if (!TryMapOffset(map.Value, offset, out var targetMap))
            return false;

        if (!_mapQuery.TryComp(targetMap, out var targetMapComp))
            return false;

        var worldRot = _transform.GetWorldRotation(ent);

        var beforeEv = new ZLevelBeforeMapMoveEvent(offset, targetMap.Comp.Depth);
        RaiseLocalEvent(ent, ref beforeEv);

        _transform.SetMapCoordinates(ent, new MapCoordinates(_transform.GetWorldPosition(ent), targetMapComp.MapId));
        _transform.SetWorldRotation(ent, worldRot);

        var ev = new ZLevelMapMoveEvent(offset, targetMap.Comp.Depth);
        RaiseLocalEvent(ent, ref ev);

        return true;
    }

    [PublicAPI]
    public bool TryMoveUp(EntityUid ent) => TryMove(ent, 1);

    [PublicAPI]
    public bool TryMoveDown(EntityUid ent)
    {
        return TryMove(ent, -1);
    }

    [PublicAPI]
    public bool TryMoveDownOrChasm(EntityUid ent)
    {
        if (TryMoveDown(ent))
            return true;

        if (Transform(ent).MapUid is { } map)
        {
            var ev = new ZLevelFallOutOfBoundsEvent(ent);
            RaiseLocalEvent(map, ref ev);
        }

        return false;
    }

    private void UpdateDirtyMovement()
    {
        for (var i = _dirtyMovementBodies.Count - 1; i >= 0; i--)
        {
            var uid = _dirtyMovementBodies[i];

            if (!ZPhysicsQuery.TryComp(uid, out var component))
                continue;

            var entity = (uid, component);
            RequestCacheMovement(entity);
            RefreshBody(entity);
        }

        _dirtyMovementBodies.Clear();
    }
}

/// <summary>
/// Is called on an entity right before it moves between z-levels.
/// </summary>
[ByRefEvent]
public struct ZLevelBeforeMapMoveEvent(int offset, int level)
{
    public int Offset = offset;
    public int CurrentZLevel = level;
}

/// <summary>
/// Is called on an entity when it moves between z-levels.
/// </summary>
[ByRefEvent]
public struct ZLevelMapMoveEvent(int offset, int level)
{
    public int Offset = offset;
    public int CurrentZLevel = level;
}

/// <summary>
/// Is triggered when an entity falls to the lower z-levels under the force of gravity
/// </summary>
[ByRefEvent]
public struct ZLevelFallMapEvent;

/// <summary>
/// Called upon the entity before attempting to fall into the abyss.
/// </summary>
public sealed class ZLevelChasmAttempt(EntityUid falled) : CancellableEntityEventArgs, IInventoryRelayEvent
{
    public EntityUid Falled = falled;
    public SlotFlags TargetSlots => SlotFlags.All;
}

/// <summary>
/// Raised on a map entity when an entity standing on it fails to move one Z-level down (there's
/// nothing lower in the stack). Purely a notification — the core Z-level system has no opinion on
/// whether this is lethal. See <see cref="Content.Shared._Memych.ZLevels.Chasm.ZLevelChasmComponent"/>.
/// </summary>
[ByRefEvent]
public struct ZLevelFallOutOfBoundsEvent(EntityUid player)
{
    public EntityUid Player = player;
}

/// <summary>
/// It is called on an entity when it hits the floor or ceiling with force.
/// </summary>
[ByRefEvent]
public struct ZLevelHitEvent(float impactPower)
{
    public float ImpactPower = impactPower;
}

/// <summary>
/// Is called every frame to calculate the current vertical velocity of the active zphysics entities.
/// </summary>
[ByRefEvent]
public struct GetZVelocityEvent(Entity<ZPhysicsComponent> target, float frameTime) : IInventoryRelayEvent
{
    public SlotFlags TargetSlots => SlotFlags.All;

    public Entity<ZPhysicsComponent> Target = target;

    public float FrameTime = frameTime;

    public float VelocityDelta = 0;
}

/// <summary>
/// Raised by <see cref="SharedZLevelsSystem.RefreshVelocityRaiseEvent"/>. Set <see cref="Raise"/> to true if this
/// entity currently needs <see cref="GetZVelocityEvent"/> every z-physics step.
/// </summary>
[ByRefEvent]
public struct RefreshVelocityRaiseEvent : IInventoryRelayEvent
{
    public SlotFlags TargetSlots => SlotFlags.All;

    public bool Raise;
}

/// <summary>
/// Called when UpdateGravityState is used to update the current strength of the active z-level gravity. Various systems can subscribe to this to disable gravity.
/// </summary>
public sealed class CheckGravityEvent : EntityEventArgs
{
    public float Gravity = 1f;
}