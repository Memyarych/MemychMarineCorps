using System.Numerics;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared._RMC14.Camera;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._RMC14.Camera;

public sealed partial class RMCCameraSystem
{
    [Dependency] private ZLevelsSystem _zLevels = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _cameraTiming = default!;

    private readonly EntProtoId _zEyeProto = "ZLevelEye";
    private readonly TimeSpan _cameraEyeUpdateRate = TimeSpan.FromSeconds(1f);
    private TimeSpan _nextCameraEyeUpdate = TimeSpan.Zero;
    private int _lastCameraMaxBelow = -1;
    private int _lastCameraMaxAbove = -1;

    private readonly HashSet<int> _desiredCameraEyeOffsets = new();
    private readonly List<int> _staleCameraEyeOffsets = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // Rebuild immediately when the replicated render limits change instead of waiting for the
        // next periodic reconciliation.
        if (_lastCameraMaxBelow != SharedZLevelsSystem.MaxZLevelsBelowRendering ||
            _lastCameraMaxAbove != SharedZLevelsSystem.MaxZLevelsAboveRendering)
        {
            _lastCameraMaxBelow = SharedZLevelsSystem.MaxZLevelsBelowRendering;
            _lastCameraMaxAbove = SharedZLevelsSystem.MaxZLevelsAboveRendering;
            _nextCameraEyeUpdate = TimeSpan.Zero;
        }

        if (_cameraTiming.CurTime < _nextCameraEyeUpdate)
            return;

        _nextCameraEyeUpdate = _cameraTiming.CurTime + _cameraEyeUpdateRate;

        var query = EntityQueryEnumerator<RMCCameraWatcherComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out var watcher, out var actor))
        {
            if (!TryGetWatcherCamera(watcher, out var camera))
            {
                if (watcher.Eyes.Count > 0)
                    ClearWatcherEyes((uid, watcher), actor);

                continue;
            }

            UpdateWatcherEyes((uid, watcher), actor, camera);
        }
    }

    private void SubscribeZLevelCameraEvents()
    {
        SubscribeLocalEvent<ZLevelMapNetworkUpdatedEvent>(OnZLevelNetworkUpdated);
    }

    private void AttachZLevelWatcherEyes(Entity<RMCCameraWatcherComponent> watcher, ICommonSession player)
    {
        foreach (var eye in watcher.Comp.Eyes.Values)
        {
            if (!TerminatingOrDeleted(eye))
                _viewSubscriber.AddViewSubscriber(eye, player);
        }
    }

    private void DetachZLevelWatcherEyes(Entity<RMCCameraWatcherComponent> watcher, ICommonSession player)
    {
        foreach (var eye in watcher.Comp.Eyes.Values)
        {
            if (TerminatingOrDeleted(eye))
                continue;

            _viewSubscriber.RemoveViewSubscriber(eye, player);
            QueueDel(eye);
        }

        watcher.Comp.Eyes.Clear();
    }

    private void ClearDetachedWatcherEyes(EntityUid watcher)
    {
        if (TryComp(watcher, out RMCCameraWatcherComponent? detachedWatcher))
            ClearWatcherEyes((watcher, detachedWatcher), null);
    }

    private void ClearWatcherZLevelState(EntityUid watcher, ActorComponent actor)
    {
        if (TryComp(watcher, out RMCCameraWatcherComponent? watcherComp) &&
            (watcherComp.Overrides.Count > 0 || watcherComp.Eyes.Count > 0))
        {
            RemoveOverrides((watcher, watcherComp, actor));
        }
    }

    private void OnZLevelNetworkUpdated(ref ZLevelMapNetworkUpdatedEvent args)
    {
        var query = EntityQueryEnumerator<RMCCameraWatcherComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out var watcher, out var actor))
        {
            if (!TryGetWatcherCamera(watcher, out var camera) ||
                !TryComp(camera, out TransformComponent? cameraXform) ||
                cameraXform.MapUid is not { } mapUid ||
                !_zLevels.TryGetMapNetwork(mapUid, out var network) ||
                network.Owner != args.Network)
            {
                continue;
            }

            UpdateWatcherEyes((uid, watcher), actor, camera);
        }
    }

    private bool TryGetWatcherCamera(RMCCameraWatcherComponent watcher, out EntityUid camera)
    {
        foreach (var netCamera in watcher.Overrides)
        {
            if (TryGetEntity(netCamera, out var cam) && !TerminatingOrDeleted(cam.Value))
            {
                camera = cam.Value;
                return true;
            }
        }

        camera = default;
        return false;
    }

    /// <summary>
    /// Keeps PVS eyes around the watched camera on adjacent z-levels, mirroring the eyes created for
    /// a player in <see cref="ZLevelsSystem"/>. Lower levels always get an eye so camera viewports can
    /// render the stack below the camera; upper levels are loaded where openings let their light bleed
    /// onto the camera's level.
    /// </summary>
    private void UpdateWatcherEyes(Entity<RMCCameraWatcherComponent> watcher, ActorComponent actor, EntityUid camera)
    {
        if (TerminatingOrDeleted(camera) ||
            !TryComp(camera, out TransformComponent? cameraXform) ||
            cameraXform.MapUid is not { } mapUid)
        {
            ClearWatcherEyes(watcher, actor);
            return;
        }

        var worldPosition = _transform.GetWorldPosition(cameraXform);
        var eyes = watcher.Comp.Eyes;
        _desiredCameraEyeOffsets.Clear();

        for (var i = 1; i <= SharedZLevelsSystem.MaxZLevelsBelowRendering; i++)
        {
            if (!_zLevels.TryMapOffset(mapUid, -i, out var belowMap))
                continue;

            EnsureCameraEye(watcher, actor, eyes, -i, belowMap.Owner, worldPosition);
        }

        for (var i = 1; i <= SharedZLevelsSystem.MaxZLevelsAboveRendering; i++)
        {
            if (!_zLevels.TryMapOffset(mapUid, i, out var aboveMap))
                continue;

            if (!_zLevels.HasOpeningNear(aboveMap, worldPosition))
                continue;

            EnsureCameraEye(watcher, actor, eyes, i, aboveMap.Owner, worldPosition);
        }

        _staleCameraEyeOffsets.Clear();
        foreach (var offset in eyes.Keys)
        {
            if (!_desiredCameraEyeOffsets.Contains(offset))
                _staleCameraEyeOffsets.Add(offset);
        }

        foreach (var offset in _staleCameraEyeOffsets)
        {
            if (eyes.Remove(offset, out var eye) && !TerminatingOrDeleted(eye))
            {
                _viewSubscriber.RemoveViewSubscriber(eye, actor.PlayerSession);
                QueueDel(eye);
            }
        }

        SyncWatcherEyePositions(watcher, worldPosition);
    }

    private void EnsureCameraEye(
        Entity<RMCCameraWatcherComponent> watcher,
        ActorComponent actor,
        Dictionary<int, EntityUid> eyes,
        int offset,
        EntityUid mapUid,
        Vector2 worldPosition)
    {
        _desiredCameraEyeOffsets.Add(offset);

        var hasExisting = eyes.TryGetValue(offset, out var existing) &&
                          !TerminatingOrDeleted(existing) &&
                          Transform(existing).MapUid == mapUid;

        if (!hasExisting)
        {
            if (existing != default && !TerminatingOrDeleted(existing))
            {
                _viewSubscriber.RemoveViewSubscriber(existing, actor.PlayerSession);
                QueueDel(existing);
            }

            var eye = SpawnAtPosition(_zEyeProto, new EntityCoordinates(mapUid, worldPosition));
            Transform(eye).GridTraversal = false;
            _viewSubscriber.AddViewSubscriber(eye, actor.PlayerSession);
            eyes[offset] = eye;
            return;
        }

        // Keep the eye subscribed even if attach/detach events raced with a reconciliation pass.
        _viewSubscriber.AddViewSubscriber(existing, actor.PlayerSession);
    }

    private void SyncWatcherEyePositions(Entity<RMCCameraWatcherComponent> watcher, Vector2 worldPosition)
    {
        foreach (var eye in watcher.Comp.Eyes.Values)
        {
            if (!TerminatingOrDeleted(eye))
                _transform.SetWorldPosition(eye, worldPosition);
        }
    }

    private void ClearWatcherEyes(Entity<RMCCameraWatcherComponent> watcher, ActorComponent? actor)
    {
        if (watcher.Comp.Eyes.Count == 0)
            return;

        foreach (var eye in watcher.Comp.Eyes.Values)
        {
            if (TerminatingOrDeleted(eye))
                continue;

            if (actor != null)
                _viewSubscriber.RemoveViewSubscriber(eye, actor.PlayerSession);

            QueueDel(eye);
        }

        watcher.Comp.Eyes.Clear();
    }
}
