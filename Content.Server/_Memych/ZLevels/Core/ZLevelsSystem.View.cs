using System.Numerics;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.Actions;
using JetBrains.Annotations;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Memych.ZLevels.Core;

public sealed partial class ZLevelsSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private ViewSubscriberSystem _viewSubscriber = default!;

    private readonly EntProtoId _zEyeProto = "ZLevelEye";

    private readonly TimeSpan _zLevelViewerUpdateRate = TimeSpan.FromSeconds(1f);
    private TimeSpan _nextZLevelViewerUpdate = TimeSpan.Zero;

    /// <summary>
    /// How far a viewer has to move (in tiles²) before we bother moving its PVS eyes.
    /// Idle players are the majority, and their eyes never need to move.
    /// </summary>
    private const float EyePositionMoveThresholdSquared = 0.5f * 0.5f;

    private readonly Dictionary<EntityUid, Vector2> _lastViewerEyePositions = new();
    private readonly HashSet<int> _desiredEyeOffsets = new();
    private readonly List<int> _staleEyeOffsets = new();

    private int _lastMaxBelow = -1;
    private int _lastMaxAbove = -1;

    /// <summary>
    /// Radius (in tiles) around a viewer that is scanned for openings into the levels above. Chunks are
    /// only shared within the PVS range, so loading an upper level further away would be wasted.
    /// </summary>
    private const float UpperLevelOpeningSearchRadius = 14f;

    private readonly ZLevelOpeningCache _viewOpeningCache = new();
    private List<Entity<MapGridComponent>> _viewGridScratch = new();

    private void InitView()
    {
        SubscribeLocalEvent<ZLevelMapNetworkComponent, ZLevelMapNetworkUpdatedEvent>(OnMapNetworkUpdated);
        SubscribeLocalEvent<ZLevelViewerComponent, MapInitEvent>(OnViewerInit);
        SubscribeLocalEvent<ZLevelViewerComponent, ComponentRemove>(OnCompRemove);
        SubscribeLocalEvent<ZLevelViewerComponent, ZLevelViewerLookChangedEvent>(OnViewerLookChanged);
        SubscribeLocalEvent<PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<ZLevelViewerComponent, MapUidChangedEvent>(OnViewerMapUidChanged);
    }

    /// <summary>
    /// A viewer's eye stack is built from the maps surrounding it, so it goes stale the moment
    /// the network gains or loses a level. Rebuild it for everyone inside that network.
    /// </summary>
    private void OnMapNetworkUpdated(Entity<ZLevelMapNetworkComponent> ent, ref ZLevelMapNetworkUpdatedEvent args)
    {
        var query = EntityQueryEnumerator<ZLevelViewerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewer, out var xform))
        {
            if (xform.MapUid is not { } mapUid ||
                !TryComp<ZLevelMapComponent>(mapUid, out var zMap) ||
                zMap.NetworkUid != ent.Owner)
                continue;

            UpdateViewer((uid, viewer));
        }
    }

    private void UpdateView(float frameTime)
    {
        // Render limits are CVar-driven and replicated. React to changes immediately instead of
        // waiting for the next periodic pass.
        RefreshViewersIfLimitsChanged();

        if (_timing.CurTime < _nextZLevelViewerUpdate)
            return;
        _nextZLevelViewerUpdate = _timing.CurTime + _zLevelViewerUpdateRate;

        var query = EntityQueryEnumerator<ZLevelViewerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewer, out var xform))
        {
            // Cheap reconciliation: reuses existing eyes and only adds/removes what changed.
            // This also catches map/ceiling changes the events might miss.
            UpdateViewer((uid, viewer));

            var worldPosition = _transform.GetWorldPosition(xform);

            if (_lastViewerEyePositions.TryGetValue(uid, out var lastPosition) &&
                Vector2.DistanceSquared(lastPosition, worldPosition) < EyePositionMoveThresholdSquared)
                continue;

            _lastViewerEyePositions[uid] = worldPosition;
            SyncEyePositions(viewer, worldPosition);
        }
    }

    private void OnViewerInit(Entity<ZLevelViewerComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.ActionId);
        _actions.AddAction(ent, ref ent.Comp.LookDownActionEntity, ent.Comp.LookDownActionId);
        _meta.AddFlag(ent, MetaDataFlags.ExtraTransformEvents);
    }

    private void OnCompRemove(Entity<ZLevelViewerComponent> ent, ref ComponentRemove args)
    {
        _actions.RemoveAction(ent.Comp.ActionEntity);
        _actions.RemoveAction(ent.Comp.LookDownActionEntity);
        _meta.RemoveFlag(ent, MetaDataFlags.ExtraTransformEvents);

        ClearEyes(ent);
        _lastViewerEyePositions.Remove(ent.Owner);
    }

    private void OnPlayerAttached(PlayerAttachedEvent ev)
    {
        var viewer = EnsureComp<ZLevelViewerComponent>(ev.Entity);
        // The component is usually added after the mob's map init, so make sure both actions exist.
        _actions.AddAction(ev.Entity, ref viewer.ActionEntity, viewer.ActionId);
        _actions.AddAction(ev.Entity, ref viewer.LookDownActionEntity, viewer.LookDownActionId);
        UpdateViewer((ev.Entity, viewer));
        _lastViewerEyePositions.Remove(ev.Entity);
    }

    private void OnPlayerDetached(PlayerDetachedEvent ev)
    {
        RemComp<ZLevelViewerComponent>(ev.Entity);
    }

    private void OnViewerMapUidChanged(Entity<ZLevelViewerComponent> ent, ref MapUidChangedEvent args)
    {
        UpdateViewer(ent);
        _lastViewerEyePositions.Remove(ent.Owner);
    }

    private void OnViewerLookChanged(Entity<ZLevelViewerComponent> ent, ref ZLevelViewerLookChangedEvent args)
    {
        UpdateViewer(ent);
        _lastViewerEyePositions.Remove(ent.Owner);
    }

    /// <summary>
    /// Rebuilds every viewer's eye stack when the replicated render limits change, so we neither
    /// keep eyes for levels that are no longer rendered nor miss newly allowed ones.
    /// </summary>
    private void RefreshViewersIfLimitsChanged()
    {
        if (_lastMaxBelow == MaxZLevelsBelowRendering && _lastMaxAbove == MaxZLevelsAboveRendering)
            return;

        _lastMaxBelow = MaxZLevelsBelowRendering;
        _lastMaxAbove = MaxZLevelsAboveRendering;
        RefreshAllViewers();
    }

    private void RefreshAllViewers()
    {
        var query = EntityQueryEnumerator<ZLevelViewerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewer, out _))
        {
            UpdateViewer((uid, viewer));
        }
    }

    /// <summary>
    /// Reconciles the viewer's eyes against the levels that are actually rendered: lower levels up to
    /// <see cref="SharedZLevelsSystem.MaxZLevelsBelowRendering"/>, and upper levels while looking up (not
    /// blocked by an opaque ceiling) or as long as they have an opening near the viewer that light can
    /// pass through.
    /// </summary>
    private void UpdateViewer(Entity<ZLevelViewerComponent> ent)
    {
        var eyes = ent.Comp.Eyes;

        if (!TryComp<ActorComponent>(ent, out var actor) || Transform(ent).MapUid is not { } mapUid)
        {
            ClearEyes(ent);
            _lastViewerEyePositions.Remove(ent.Owner);
            return;
        }

        var worldPosition = _transform.GetWorldPosition(ent);
        _desiredEyeOffsets.Clear();

        for (var i = 1; i <= MaxZLevelsBelowRendering; i++)
        {
            if (!TryMapOffset(mapUid, -i, out var belowMap))
                continue;

            EnsureEye(actor, eyes, -i, belowMap.Owner, worldPosition);
        }

        if (ent.Comp.LookUp && MaxZLevelsAboveRendering > 0)
        {
            var visibleAbove = GetVisibleZLevelsAbove(ent.Owner);
            var maxAbove = Math.Min(visibleAbove, MaxZLevelsAboveRendering);

            for (var i = 1; i <= maxAbove; i++)
            {
                if (!TryMapOffset(mapUid, i, out var aboveMap))
                    continue;

                EnsureEye(actor, eyes, i, aboveMap.Owner, worldPosition);
            }
        }

        // Light travels between the levels through openings alone, and the client can only bleed light
        // from an upper level it actually has. Keep those levels loaded even when the viewer is not
        // looking up, as long as their floor is open somewhere close to the viewer.
        for (var i = 1; i <= MaxZLevelsAboveRendering; i++)
        {
            if (!TryMapOffset(mapUid, i, out var aboveMap))
                continue;

            if (!HasOpeningNear(aboveMap, worldPosition))
                continue;

            EnsureEye(actor, eyes, i, aboveMap.Owner, worldPosition);
        }

        if (eyes.Count == 0)
            return;

        _staleEyeOffsets.Clear();
        foreach (var offset in eyes.Keys)
        {
            if (!_desiredEyeOffsets.Contains(offset))
                _staleEyeOffsets.Add(offset);
        }

        foreach (var offset in _staleEyeOffsets)
        {
            if (eyes.Remove(offset, out var eye) && !TerminatingOrDeleted(eye))
                QueueDel(eye);
        }
    }

    private void EnsureEye(
        ActorComponent actor,
        Dictionary<int, EntityUid> eyes,
        int offset,
        EntityUid mapUid,
        Vector2 worldPosition)
    {
        _desiredEyeOffsets.Add(offset);

        if (eyes.TryGetValue(offset, out var existing) &&
            !TerminatingOrDeleted(existing) &&
            Transform(existing).MapUid == mapUid)
        {
            return;
        }

        if (existing != default && !TerminatingOrDeleted(existing))
            QueueDel(existing);

        var eye = SpawnAtPosition(_zEyeProto, new EntityCoordinates(mapUid, worldPosition));
        Transform(eye).GridTraversal = false;
        _viewSubscriber.AddViewSubscriber(eye, actor.PlayerSession);
        eyes[offset] = eye;
    }

    private void SyncEyePositions(ZLevelViewerComponent viewer, Vector2 worldPosition)
    {
        foreach (var eye in viewer.Eyes.Values)
        {
            if (!TerminatingOrDeleted(eye))
                _transform.SetWorldPosition(eye, worldPosition);
        }
    }

    private void ClearEyes(Entity<ZLevelViewerComponent> ent)
    {
        foreach (var eye in ent.Comp.Eyes.Values)
        {
            if (!TerminatingOrDeleted(eye))
                QueueDel(eye);
        }

        ent.Comp.Eyes.Clear();
    }

    /// <summary>
    /// True when the floor of <paramref name="level"/> is open somewhere close to
    /// <paramref name="worldPosition"/>, i.e. light may actually get from that level (or from a level
    /// above it) down to the viewer's level there.
    /// </summary>
    [PublicAPI]
    public bool HasOpeningNear(Entity<ZLevelMapComponent> level, Vector2 worldPosition)
    {
        if (!TryComp<MapComponent>(level.Owner, out var map))
            return false;

        var bounds = Box2.CenteredAround(
            worldPosition,
            new Vector2(UpperLevelOpeningSearchRadius * 2f, UpperLevelOpeningSearchRadius * 2f));

        _viewGridScratch.Clear();
        _map.FindGridsIntersecting(map.MapId, bounds, ref _viewGridScratch, approx: true, includeMap: true);

        var bottomLeft = new MapCoordinates(bounds.BottomLeft, map.MapId);
        var topRight = new MapCoordinates(bounds.TopRight, map.MapId);

        foreach (var grid in _viewGridScratch)
        {
            var start = _map.TileIndicesFor(grid.Owner, grid.Comp, bottomLeft);
            var end = _map.TileIndicesFor(grid.Owner, grid.Comp, topRight);

            if (_viewOpeningCache.HasOpeningInTileBounds(grid, start, end, _map, TilDefMan))
                return true;
        }

        return false;
    }
}
