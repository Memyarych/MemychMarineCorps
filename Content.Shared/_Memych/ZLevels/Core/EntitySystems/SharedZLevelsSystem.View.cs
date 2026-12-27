using System.Numerics;
using Robust.Shared.Analyzers;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Content.Shared.Toggleable;
using JetBrains.Annotations;
using Robust.Shared.Map;

namespace Content.Shared._Memych.ZLevels.Core.EntitySystems;

public abstract partial class SharedZLevelsSystem
{
    [Dependency] protected ITileDefinitionManager TilDefMan = null!;

    private void OnToggleLook(Entity<ZLevelViewerComponent> entity, ref ToggleActionEvent args)
    {
        if (args.Handled)
            return;

        if (args.Action.Owner == entity.Comp.ActionEntity)
        {
            args.Handled = true;
            SetLookDirection(entity, up: !entity.Comp.LookUp, down: false);
            return;
        }

        if (args.Action.Owner == entity.Comp.LookDownActionEntity)
        {
            args.Handled = true;
            SetLookDirection(entity, up: false, down: !entity.Comp.LookDown);
        }
    }

    private void SetLookDirection(Entity<ZLevelViewerComponent> entity, bool up, bool down)
    {
        var wasUp = entity.Comp.LookUp;
        var wasDown = entity.Comp.LookDown;
        if (wasUp == up && wasDown == down)
            return;

        entity.Comp.LookUp = up;
        entity.Comp.LookDown = down;
        DirtyField(entity, entity.Comp, nameof(ZLevelViewerComponent.LookUp));
        DirtyField(entity, entity.Comp, nameof(ZLevelViewerComponent.LookDown));

        if (entity.Comp.ActionEntity is { } upAction)
            _actions.SetToggled(upAction, up);

        if (entity.Comp.LookDownActionEntity is { } downAction)
            _actions.SetToggled(downAction, down);

        if (up)
            _popup.PopupClient(Loc.GetString("zlevel-watching-up"), entity.Owner, entity.Owner, PopupType.Medium);
        else if (down)
            _popup.PopupClient(Loc.GetString("zlevel-watching-down"), entity.Owner, entity.Owner, PopupType.Medium);
        else if (wasUp)
            _popup.PopupClient(Loc.GetString("zlevel-stopped-watching-up"), entity.Owner, entity.Owner, PopupType.Medium);
        else if (wasDown)
            _popup.PopupClient(Loc.GetString("zlevel-stopped-watching-down"), entity.Owner, entity.Owner, PopupType.Medium);

        // The server uses this to add/remove upper z-level PVS eyes immediately instead of waiting
        // for the periodic reconciliation pass. Lower eyes exist regardless of the look state.
        var lookChanged = new ZLevelViewerLookChangedEvent(up, down);
        RaiseLocalEvent(entity, ref lookChanged);
    }

    /// <summary>
    /// True when <paramref name="viewer"/> is intentionally peeking at <paramref name="targetMapId"/>,
    /// meaning the target is the adjacent level above (while looking up) or below (while looking down).
    /// Used to let examine/context-menu interactions reach the level the cursor is focused on.
    /// </summary>
    [PublicAPI]
    public bool IsPeekingAtLevel(EntityUid viewer, MapId targetMapId)
    {
        if (!TryComp<ZLevelViewerComponent>(viewer, out var viewerComp) ||
            !TryComp<TransformComponent>(viewer, out var xform) ||
            xform.MapUid is not { } viewerMapUid)
        {
            return false;
        }

        if (!_map.TryGetMap(targetMapId, out var targetMapUid) || targetMapUid is null)
            return false;

        if (!TryGetZLevelOffset(viewerMapUid, targetMapUid.Value, out var offset) || offset == 0)
            return false;

        if (offset == 1)
            return viewerComp.LookUp && GetVisibleZLevelsAbove(viewer) > 0;

        if (offset == -1)
            return viewerComp.LookDown;

        return false;
    }

    /// <summary>
    /// Position-aware variant of <see cref="IsPeekingAtLevel(EntityUid,MapId)"/>. In addition to the
    /// viewer actually peeking at the target's level, the floor/ceiling that separates the two levels
    /// must be open at the target's position, so entities cannot be targeted through a solid floor.
    /// </summary>
    [PublicAPI]
    public bool IsPeekingAtLevel(EntityUid viewer, MapCoordinates target)
    {
        return IsPeekingAtLevel(viewer, target.MapId) && IsOpeningBetween(viewer, target);
    }

    /// <summary>
    /// True when the surface separating <paramref name="viewer"/> from <paramref name="target"/> is an
    /// opening (empty or transparent tile) at the target's position, so the target can actually be seen.
    /// </summary>
    [PublicAPI]
    public bool IsOpeningBetween(EntityUid viewer, MapCoordinates target)
    {
        if (!TryComp<TransformComponent>(viewer, out var viewerXform) ||
            viewerXform.MapUid is not { } viewerMapUid)
        {
            return false;
        }

        if (!_map.TryGetMap(target.MapId, out var targetMapUid) || targetMapUid is null)
            return false;

        if (!TryGetZLevelOffset(viewerMapUid, targetMapUid.Value, out var offset) || offset == 0)
            return false;

        // Looking down, the viewer's own floor separates the levels. Looking up, it is the floor of the
        // level above (the target's map) that we have to see through.
        var separatingMap = offset < 0 ? viewerMapUid : targetMapUid.Value;
        return IsOpeningAt(separatingMap, target.Position);
    }

    /// <summary>
    /// True when the tile of <paramref name="mapUid"/> at <paramref name="worldPos"/> is empty or
    /// transparent, i.e. something on the level on the other side can be seen through it.
    /// </summary>
    [PublicAPI]
    public bool IsOpeningAt(EntityUid mapUid, Vector2 worldPos)
    {
        if (!_map.TryFindGridAt(mapUid, worldPos, out var gridUid, out var grid))
            return true;

        if (!_map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef))
            return true;

        return tileRef.Tile.IsEmpty || ((ContentTileDefinition) TilDefMan[tileRef.Tile.TypeId]).Transparent;
    }


    /// <summary>
    /// Calculates how many z-levels above the entity's current position are visible (i.e. not blocked by an opaque tile),
    /// up to <see cref="MaxZLevelsAboveRendering"/>.
    /// </summary>
    public int GetVisibleZLevelsAbove(EntityUid ent, Entity<ZLevelMapComponent?>? currentMapUid = null)
    {
        currentMapUid ??= Transform(ent).MapUid;

        if (currentMapUid is null)
            return 0;

        if (!TryMapUp(currentMapUid.Value, out var checkingMap))
            return 0;

        var worldPos = _transform.GetWorldPosition(ent);
        var visibleLevels = 0;

        for (var i = 1; i <= MaxZLevelsAboveRendering; i++)
        {
            if (_map.TryFindGridAt(checkingMap, worldPos, out var gridUid, out var grid) &&
                _map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef))
            {
                var tileDef = (ContentTileDefinition)TilDefMan[tileRef.Tile.TypeId];
                if (!tileDef.Transparent)
                    break;
            }

            visibleLevels++;

            if (i == MaxZLevelsAboveRendering || !TryMapUp(checkingMap.AsNullable(), out checkingMap))
                break;
        }

        return visibleLevels;
    }

    /// <summary>
    /// Checks whether any grid on the map above has an opaque (non-transparent) tile at the given world position.
    /// </summary>
    [PublicAPI]
    public bool HasOpaqueAbove(Vector2 worldPos, Entity<ZLevelMapComponent?> currentMap)
    {
        if (!TryMapUp(currentMap, out var mapAboveUid))
            return false;

        if (!_map.TryFindGridAt(mapAboveUid, worldPos, out var gridUid, out var grid))
            return false;

        if (!_map.TryGetTileRef(gridUid, grid, worldPos, out var tileRef))
            return false;

        return !((ContentTileDefinition)TilDefMan[tileRef.Tile.TypeId]).Transparent;
    }

    public bool TryFindZShotOpening(
        EntityUid sourceMap,
        EntityUid targetMap,
        int offset,
        Vector2 from,
        Vector2 to,
        out Vector2 opening,
        bool preferOpeningAwayFromSource = false,
        float maxSourceDistanceFromOpeningEdgeTiles = float.PositiveInfinity)
    {
        opening = default;
        if (offset == 0)
            return false;

        var openingMap = offset < 0 ? sourceMap : targetMap;
        if (!_gridQuery.TryComp(openingMap, out var grid))
            return false;

        var sourceTile = preferOpeningAwayFromSource
            ? _map.WorldToTile(openingMap, grid, from)
            : default;

        var fallbackOpening = Vector2.Zero;
        var hasFallbackOpening = false;

        var maxSourceDistanceFromOpeningCenter = float.IsPositiveInfinity(maxSourceDistanceFromOpeningEdgeTiles)
            ? float.PositiveInfinity
            : grid.TileSize * (0.5f + Math.Max(0f, maxSourceDistanceFromOpeningEdgeTiles));

        var maxSourceDistanceSquared = maxSourceDistanceFromOpeningCenter * maxSourceDistanceFromOpeningCenter;
        var selectedOpening = Vector2.Zero;

        var localFrom = _map.WorldToLocal(openingMap, grid, from) / grid.TileSize;
        var localTo = _map.WorldToLocal(openingMap, grid, to) / grid.TileSize;

        var localDelta = localTo - localFrom;

        var currentTile = new Vector2i((int)MathF.Floor(localFrom.X), (int) MathF.Floor(localFrom.Y));
        var endTile = new Vector2i((int)MathF.Floor(localTo.X), (int) MathF.Floor(localTo.Y));

        var stepX = Math.Sign(localDelta.X);
        var stepY = Math.Sign(localDelta.Y);

        var tDeltaX = stepX == 0 ? float.PositiveInfinity : MathF.Abs(1f / localDelta.X);
        var tDeltaY = stepY == 0 ? float.PositiveInfinity : MathF.Abs(1f / localDelta.Y);

        var nextBoundaryX = stepX > 0 ? currentTile.X + 1f : currentTile.X;
        var nextBoundaryY = stepY > 0 ? currentTile.Y + 1f : currentTile.Y;

        var tMaxX = stepX == 0 ? float.PositiveInfinity : (nextBoundaryX - localFrom.X) / localDelta.X;
        var tMaxY = stepY == 0 ? float.PositiveInfinity : (nextBoundaryY - localFrom.Y) / localDelta.Y;

        while (true)
        {
            if (TryUseOpeningTile(currentTile))
            {
                opening = selectedOpening;
                return true;
            }

            if (currentTile == endTile)
                break;

            if (tMaxX < tMaxY)
            {
                currentTile += new Vector2i(stepX, 0);
                tMaxX += tDeltaX;
                continue;
            }

            if (tMaxY < tMaxX)
            {
                currentTile += new Vector2i(0, stepY);
                tMaxY += tDeltaY;
                continue;
            }

            currentTile += new Vector2i(stepX, stepY);
            tMaxX += tDeltaX;
            tMaxY += tDeltaY;
        }

        if (!hasFallbackOpening)
            return false;

        opening = fallbackOpening;
        return true;

        bool TryUseOpeningTile(Vector2i tile)
        {
            if (_map.TryGetTileRef(openingMap, grid, tile, out var tileRef) && !ZLevelOpeningCache.IsOpeningTile(tileRef.Tile, TilDefMan))
                return false;

            var openingCenter = _map.ToCenterCoordinates(openingMap, tile, grid).Position;
            if (Vector2.DistanceSquared(from, openingCenter) > maxSourceDistanceSquared)
                return false;

            if (preferOpeningAwayFromSource && tile == sourceTile)
            {
                if (hasFallbackOpening)
                    return false;

                fallbackOpening = openingCenter;
                hasFallbackOpening = true;

                return false;
            }

            selectedOpening = openingCenter;
            return true;
        }
    }
}

/// <summary>
/// Raised locally on a z-level viewer when its look-up/look-down state changes.
/// </summary>
[ByRefEvent]
public readonly record struct ZLevelViewerLookChangedEvent(bool LookUp, bool LookDown);