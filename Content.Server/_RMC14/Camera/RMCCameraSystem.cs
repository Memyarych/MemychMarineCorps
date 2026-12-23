using Content.Server._Memych.ZLevels.Core;
using Content.Shared._RMC14.Camera;
using Robust.Server.GameObjects;
using Robust.Shared.Player;

namespace Content.Server._RMC14.Camera;

public sealed partial class RMCCameraSystem : SharedRMCCameraSystem
{
    [Dependency] private ViewSubscriberSystem _viewSubscriber = default!;

    private EntityQuery<ActorComponent> _actorQuery;

    public override void Initialize()
    {
        base.Initialize();

        _actorQuery = GetEntityQuery<ActorComponent>();

        SubscribeLocalEvent<RMCCameraWatcherComponent, PlayerAttachedEvent>(OnWatcherPlayerAttached);
        SubscribeLocalEvent<RMCCameraWatcherComponent, PlayerDetachedEvent>(OnWatcherPlayerDetached);
        SubscribeLocalEvent<ZLevelMapNetworkUpdatedEvent>(OnZLevelNetworkUpdated);
    }

    private void OnWatcherPlayerAttached(Entity<RMCCameraWatcherComponent> ent, ref PlayerAttachedEvent args)
    {
        foreach (var netOverride in ent.Comp.Overrides)
        {
            if (TryGetEntity(netOverride, out var over))
                _viewSubscriber.AddViewSubscriber(over.Value, args.Player);
        }

        foreach (var eye in ent.Comp.Eyes.Values)
        {
            if (!TerminatingOrDeleted(eye))
                _viewSubscriber.AddViewSubscriber(eye, args.Player);
        }
    }

    private void OnWatcherPlayerDetached(Entity<RMCCameraWatcherComponent> ent, ref PlayerDetachedEvent args)
    {
        foreach (var netOverride in ent.Comp.Overrides)
        {
            if (TryGetEntity(netOverride, out var over))
                _viewSubscriber.RemoveViewSubscriber(over.Value, args.Player);
        }

        foreach (var eye in ent.Comp.Eyes.Values)
        {
            if (TerminatingOrDeleted(eye))
                continue;

            _viewSubscriber.RemoveViewSubscriber(eye, args.Player);
            QueueDel(eye);
        }

        ent.Comp.Eyes.Clear();
    }

    protected override void Refresh(Entity<RMCCameraComputerComponent> ent, EntityUid? old)
    {
        base.Refresh(ent, old);

        for (var i = ent.Comp.Watchers.Count - 1; i >= 0; i--)
        {
            var watcher = ent.Comp.Watchers[i];
            if (TerminatingOrDeleted(watcher))
            {
                ent.Comp.Watchers.RemoveAt(i);
                continue;
            }

            if (!_actorQuery.TryComp(watcher, out var actor))
            {
                if (TryComp(watcher, out RMCCameraWatcherComponent? detachedWatcher))
                    ClearWatcherEyes((watcher, detachedWatcher), null);

                continue;
            }

            RMCCameraWatcherComponent? watcherComp = null;
            if (old != null && TryComp(watcher, out watcherComp))
                RemoveOverrides((watcher, watcherComp, actor));

            if (ent.Comp.CurrentCamera is not { } current)
            {
                if (TryComp(watcher, out watcherComp) && (watcherComp.Overrides.Count > 0 || watcherComp.Eyes.Count > 0))
                    RemoveOverrides((watcher, watcherComp, actor));

                continue;
            }

            _viewSubscriber.AddViewSubscriber(current, actor.PlayerSession);

            watcherComp ??= EnsureComp<RMCCameraWatcherComponent>(watcher);
            watcherComp.Overrides.Add(GetNetEntity(current));
            Dirty(watcher, watcherComp);

            UpdateWatcherEyes((watcher, watcherComp), actor, current);
        }
    }

    protected override void OnWatcherRemoved(Entity<RMCCameraWatcherComponent> watcher)
    {
        base.OnWatcherRemoved(watcher);
        RemoveOverrides(watcher);
    }

    private void RemoveOverrides(Entity<RMCCameraWatcherComponent, ActorComponent?> watcher)
    {
        if (!_actorQuery.Resolve(watcher, ref watcher.Comp2, false))
        {
            watcher.Comp1.Overrides.Clear();
            ClearWatcherEyes((watcher.Owner, watcher.Comp1), null);
            return;
        }

        foreach (var compOverride in watcher.Comp1.Overrides)
        {
            if (!TryGetEntity(compOverride, out var over))
                continue;

            _viewSubscriber.RemoveViewSubscriber(over.Value, watcher.Comp2.PlayerSession);
        }

        watcher.Comp1.Overrides.Clear();
        ClearWatcherEyes((watcher.Owner, watcher.Comp1), watcher.Comp2);
        Dirty(watcher, watcher.Comp1);
    }
}
