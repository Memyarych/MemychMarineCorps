using System.Numerics;
using Robust.Shared.Analyzers;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.ActionBlocker;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._Memych.ZLevels.Pulling;

public sealed partial class ZLevelPullingSystem : EntitySystem
{
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;

    private EntityQuery<ZLevelPullingTransitionComponent> _transitionQuery;
    private EntityQuery<ZPhysicsComponent> _zPhysicsQuery;

    public override void Initialize()
    {
        base.Initialize();

        _transitionQuery = GetEntityQuery<ZLevelPullingTransitionComponent>();
        _zPhysicsQuery = GetEntityQuery<ZPhysicsComponent>();

        SubscribeLocalEvent<ActivePullerComponent, ZLevelBeforeMapMoveEvent>(OnPullerMove);
        SubscribeLocalEvent<ZLevelPullingTransitionComponent, ZLevelMapMoveEvent>(OnPulledEntityMove);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted)
            return;

        var query = EntityQueryEnumerator<ZLevelPullingTransitionComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.NextTransition is null)
                continue;

            if (comp.TargetPuller is null)
                continue;

            if (comp.NextTransition < _timing.CurTime)
            {
                FinishTransition(uid, comp);
                continue;
            }

            var currentPos = _transform.GetWorldPosition(uid);
            var direction = (comp.TargetPosition - currentPos).Normalized();
            var distance = (comp.TargetPosition - currentPos).Length();
            var moveDistance = comp.TransitionSpeed * frameTime;

            if (moveDistance >= distance)
            {
                _transform.SetWorldPosition(uid, comp.TargetPosition);
            }
            else
            {
                _transform.SetWorldPosition(uid, currentPos + direction * moveDistance);
            }
        }
    }

    private void OnPullerMove(Entity<ActivePullerComponent> ent, ref ZLevelBeforeMapMoveEvent args)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        if (!TryComp<PullerComponent>(ent, out var puller) || puller.Pulling == null)
            return;

        var pulledEntity = puller.Pulling.Value;
        var pullerPos = _transform.GetWorldPosition(ent);

        var transComp = EnsureComp<ZLevelPullingTransitionComponent>(pulledEntity);
        transComp.TargetPuller = ent;
        transComp.StartPosition = _transform.GetWorldPosition(pulledEntity);
        transComp.TargetPosition = pullerPos;
        transComp.TargetZLevel = args.CurrentZLevel + args.Offset;

        var distance = Vector2.Distance(transComp.StartPosition, transComp.TargetPosition);
        var duration = TimeSpan.FromSeconds(distance / transComp.TransitionSpeed);
        transComp.NextTransition = _timing.CurTime + duration;

        Dirty(pulledEntity, transComp);
    }

    private void OnPulledEntityMove(Entity<ZLevelPullingTransitionComponent> ent, ref ZLevelMapMoveEvent args)
    {
        if (!_timing.IsFirstTimePredicted)
            return;

        if (args.CurrentZLevel != ent.Comp.TargetZLevel)
            return;

        TryResumePulling(ent, ent.Comp);
    }

    private void FinishTransition(EntityUid uid, ZLevelPullingTransitionComponent comp)
    {
        comp.NextTransition = null;
        Dirty(uid, comp);

        if (!Exists(uid) || !_transitionQuery.HasComp(uid))
            return;

        TryResumePulling(uid, comp);
    }

    private void TryResumePulling(EntityUid uid, ZLevelPullingTransitionComponent comp)
    {
        if (!Exists(comp.TargetPuller))
        {
            RemComp<ZLevelPullingTransitionComponent>(uid);
            return;
        }

        if (Transform(uid).MapUid != Transform(comp.TargetPuller.Value).MapUid)
        {
            RemComp<ZLevelPullingTransitionComponent>(uid);
            return;
        }

        if (!_actionBlocker.CanInteract(comp.TargetPuller.Value, uid))
        {
            RemComp<ZLevelPullingTransitionComponent>(uid);
            return;
        }

        _pulling.TryStartPull(comp.TargetPuller.Value, uid);
        RemComp<ZLevelPullingTransitionComponent>(uid);
    }
}