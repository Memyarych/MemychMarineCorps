using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Analyzers;

namespace Content.Shared._Memych.ZLevels.Damage.SoftLanding;

public sealed partial class SoftLandingStatusEffectSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private StandingStateSystem _standingState = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SoftLandingStatusEffectComponent, StatusEffectRelayedEvent<ZFallingDamageCalculateEvent>>(OnFallingDamageCalculate);
    }

    private void OnFallingDamageCalculate(Entity<SoftLandingStatusEffectComponent> ent, ref StatusEffectRelayedEvent<ZFallingDamageCalculateEvent> args)
    {
        var target = ent.Owner;
        var fallArgs = args.Args;

        if (_standingState.IsDown(target))
            return;

        if (fallArgs.Speed <= ent.Comp.MaxSpeedLimit)
        {
            fallArgs.DamageMultiplier *= ent.Comp.DamageMultiplier;
            fallArgs.StunMultiplier *= ent.Comp.StunMultiplier;

            _popup.PopupPredicted(Loc.GetString("ce-soft-landing"), target, target);
        }
        else
        {
            fallArgs.DamageMultiplier *= ent.Comp.DamageHardFallMultiplier;
            fallArgs.StunMultiplier *= ent.Comp.StunHardFallMultiplier;

            _popup.PopupPredicted(Loc.GetString("ce-soft-landing-too-high"), target, target, PopupType.SmallCaution);
        }
    }
}