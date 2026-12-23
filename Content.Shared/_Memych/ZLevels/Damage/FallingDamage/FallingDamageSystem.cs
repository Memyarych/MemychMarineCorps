using Content.Shared._Memych.ZLevels.Core;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage;
using Robust.Shared.Analyzers;

namespace Content.Shared._Memych.ZLevels.Damage.FallingDamage;

public sealed partial class FallingDamageSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damageable = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<FallingDamageComponent, ZFellOnMeEvent>(OnFallOnMe);
    }

    private void OnFallOnMe(Entity<FallingDamageComponent> ent, ref ZFellOnMeEvent args)
    {
        _damageable.TryChangeDamage(args.Fallen, ent.Comp.Damage * args.Speed);
    }
}