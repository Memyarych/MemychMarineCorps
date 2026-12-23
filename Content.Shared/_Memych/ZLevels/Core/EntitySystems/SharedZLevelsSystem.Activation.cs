using Content.Shared._Memych.ZLevels.Core.Components;
using JetBrains.Annotations;
using Robust.Shared.Analyzers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;

namespace Content.Shared._Memych.ZLevels.Core.EntitySystems;

public abstract partial class SharedZLevelsSystem
{
    private readonly List<EntityUid> _activeBodies = new();

    public IReadOnlyList<EntityUid> ActiveBodies => _activeBodies;

    private void OnMapInit(Entity<ZPhysicsComponent> entity, ref MapInitEvent args)
    {
        RefreshBody(entity);
        SyncCurrentZLevel(entity);
    }

    private void OnShutdown(Entity<ZPhysicsComponent> entity, ref ComponentShutdown args)
    {
        SleepBody((entity, entity));
    }

    private void OnAnchorStateChanged(Entity<ZPhysicsComponent> entity, ref AnchorStateChangedEvent args)
    {
        RefreshBody(entity);
    }

    private void OnPhysicsBodyTypeChanged(Entity<ZPhysicsComponent> entity, ref PhysicsBodyTypeChangedEvent args)
    {
        RefreshBody(entity);
    }

    private void OnParentChanged(Entity<ZPhysicsComponent> entity, ref EntParentChangedMessage args)
    {
        RefreshBody(entity);
        SyncCurrentZLevel(entity);

        if (ZPhysicsQuery.TryComp(args.OldParent, out var oldParentPhysics))
        {
            SetZPosition((entity, entity), oldParentPhysics.LocalPosition);
            return;
        }

        var xform = Transform(entity);
        if (xform.ParentUid != xform.GridUid)
            ResetZState(entity);
    }

    /// <summary>
    /// Clears height and velocity without waking the body: nested bodies are moved by their parent.
    /// </summary>
    private void ResetZState(Entity<ZPhysicsComponent> entity)
    {
        if (entity.Comp.LocalPosition != 0)
        {
            entity.Comp.LocalPosition = 0;
            DirtyField(entity, entity.Comp, nameof(ZPhysicsComponent.LocalPosition));
        }

        if (entity.Comp.Velocity != 0)
        {
            entity.Comp.Velocity = 0;
            DirtyField(entity, entity.Comp, nameof(ZPhysicsComponent.Velocity));
        }
    }

    /// <summary>
    /// Only unanchored, non-static bodies parented directly to the grid simulate z-physics.
    /// </summary>
    private bool CanBeActive(EntityUid uid, TransformComponent xform)
    {
        if (xform.ParentUid != xform.GridUid || xform.Anchored)
            return false;

        return !_physicsQuery.TryComp(uid, out var physics) || physics.BodyType != BodyType.Static;
    }

    private void SyncCurrentZLevel(Entity<ZPhysicsComponent> entity)
    {
        if (!_zMapQuery.TryComp(Transform(entity).MapUid, out var zLevel))
            return;

        if (entity.Comp.CurrentZLevel == zLevel.Depth)
            return;

        entity.Comp.CurrentZLevel = zLevel.Depth;
        DirtyField(entity, entity.Comp, nameof(ZPhysicsComponent.CurrentZLevel));
    }

    [PublicAPI]
    public void WakeBody(Entity<ZPhysicsComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp, false))
            return;

        if (_activeBodies.Contains(entity))
            return;

        if (!_transformQuery.TryComp(entity, out var xform) || !CanBeActive(entity, xform))
            return;

        entity.Comp.Sleeping = false;
        entity.Comp.SleepTimer = 0f;

        _activeBodies.Add(entity);
    }

    [PublicAPI]
    public void SleepBody(Entity<ZPhysicsComponent?> entity)
    {
        if (!Resolve(entity, ref entity.Comp, false))
            return;

        entity.Comp.Sleeping = true;
        entity.Comp.SleepTimer = 0f;

        _activeBodies.Remove(entity);
    }

    [PublicAPI]
    public void RefreshBody(Entity<ZPhysicsComponent> entity)
    {
        if (TerminatingOrDeleted(entity))
        {
            SleepBody((entity, entity));
            return;
        }

        if (!CanBeActive(entity, Transform(entity)))
        {
            SleepBody((entity, entity));
            return;
        }

        WakeBody((entity, entity));
    }
}