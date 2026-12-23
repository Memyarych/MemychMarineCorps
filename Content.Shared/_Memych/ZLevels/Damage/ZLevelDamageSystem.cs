using Content.Shared._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.CCVar;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Effects;
using Content.Shared.Stunnable;
using Robust.Shared.Analyzers;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._Memych.ZLevels.Damage;

public sealed partial class ZLevelDamageSystem : EntitySystem
{
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedColorFlashEffectSystem _colorFlash = default!;

    public float BaseFallingDamage { get; private set; }
    public float BaseFallingOtherDamage { get; private set; }
    public float BaseFallingStunTime { get; private set; }
    public float BaseFallingOtherStunTime { get; private set; }

    private static readonly ProtoId<DamageTypePrototype> PhysicalDamageType = "Blunt";
    private static readonly EntProtoId FallVfx = "DustEffect";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PhysicsComponent, ZLevelHitEvent>(OnFallDamage);

        _config.OnValueChanged(CCVars.BaseFallingDamage, i => BaseFallingDamage = i, true);
        _config.OnValueChanged(CCVars.BaseFallingOtherDamage, i => BaseFallingOtherDamage = i, true);
        _config.OnValueChanged(CCVars.BaseFallingStunTime, i => BaseFallingStunTime = i, true);
        _config.OnValueChanged(CCVars.BaseFallingOtherStunTime, i => BaseFallingOtherStunTime = i, true);
    }

    private void OnFallDamage(Entity<PhysicsComponent> ent, ref ZLevelHitEvent args)
    {
        if (!_proto.Resolve(PhysicalDamageType, out var damageType))
            return;

        var damageModifier = 1f;
        var stunModifier = 1f;

        var flashTargets = new List<EntityUid>();

        var damageToOtherEv = new ZFallingOnTargetDamageCalculateEvent(args.ImpactPower);
        RaiseLocalEvent(ent, damageToOtherEv);
        var otherDamage = damageToOtherEv.DamageMultiplier * BaseFallingOtherDamage * args.ImpactPower *
                          args.ImpactPower;
        var otherStun = damageToOtherEv.StunMultiplier * BaseFallingOtherStunTime * args.ImpactPower * args.ImpactPower;

        var damageToSelfEv = new ZFallingDamageCalculateEvent(ent, args.ImpactPower);
        RaiseLocalEvent(ent, damageToSelfEv);
        damageModifier *= damageToSelfEv.DamageMultiplier;
        stunModifier *= damageToSelfEv.StunMultiplier;

        var entitiesAround = _lookup.GetEntitiesInRange(ent, 0.25f, LookupFlags.Uncontained);
        entitiesAround.Remove(ent);

        var imFallOnEv = new ZImFallOnEvent(entitiesAround, args.ImpactPower);
        RaiseLocalEvent(ent, imFallOnEv);

        var victimDamageModifier = 1f;
        var victimStunModifier = 1f;

        foreach (var victim in entitiesAround)
        {
            var editDamageToSelfEv = new ZFallingDamageCalculateEvent(ent, args.ImpactPower);
            RaiseLocalEvent(victim, editDamageToSelfEv);
            if (MathF.Abs(editDamageToSelfEv.DamageMultiplier - 1f) > MathF.Abs(victimDamageModifier - 1f))
                victimDamageModifier = editDamageToSelfEv.DamageMultiplier;
            if (MathF.Abs(editDamageToSelfEv.StunMultiplier - 1f) > MathF.Abs(victimStunModifier - 1f))
                victimStunModifier = editDamageToSelfEv.StunMultiplier;

            var fellOnMeEv = new ZFellOnMeEvent(ent, args.ImpactPower);
            RaiseLocalEvent(victim, fellOnMeEv);

            if (otherStun > 0)
                TryFallStun(victim, TimeSpan.FromSeconds(otherStun));
            if (otherDamage > 0)
            {
                var otherDmgSpec = new DamageSpecifier(damageType, otherDamage);
                _damageable.TryChangeDamage(victim, otherDmgSpec);
                flashTargets.Add(victim);
            }
        }

        damageModifier *= victimDamageModifier;
        stunModifier *= victimStunModifier;

        var damageAmount = args.ImpactPower * args.ImpactPower * BaseFallingDamage * damageModifier;
        if (damageAmount > 0)
        {
            var selfDmgSpec = new DamageSpecifier(damageType, damageAmount);
            _damageable.TryChangeDamage(ent.Owner, selfDmgSpec);
            flashTargets.Add(ent);
        }

        if (flashTargets.Count > 0)
            _colorFlash.RaiseEffect(Color.Red, flashTargets, ZFilter.ZPvsExcept(ent, EntityManager));

        var stunTime = MathF.Min(args.ImpactPower * args.ImpactPower * BaseFallingStunTime * stunModifier, 5f);
        if (stunTime > 0)
            TryFallStun(ent.Owner, TimeSpan.FromSeconds(stunTime));

        if (_net.IsClient && _timing.IsFirstTimePredicted)
            SpawnAtPosition(FallVfx, Transform(ent).Coordinates);
    }

    private void TryFallStun(EntityUid uid, TimeSpan duration)
    {
        // RMC stuns block movement via StunnedComponent; knockdown alone only changes the pose.
        // Apply both independently so an immunity to knockdown does not skip the stun.
        _stun.TryStun(uid, duration, true);
        _stun.TryKnockdown(uid, duration, true);
    }
}

/// <summary>
/// This event is triggered both on the entity that fell and on all entities that it fell on.
/// Together, they calculate the damage and the duration that should be applied to the fallen entity.
/// </summary>
public sealed partial class ZFallingDamageCalculateEvent(EntityUid fallen, float speed) : EntityEventArgs
{
    public EntityUid Fallen = fallen;

    public float DamageMultiplier = 1;
    public float StunMultiplier = 1;
    public float Speed = speed;
}

/// <summary>
/// Called on a falling entity to calculate how much damage it should inflict on everything it falls on.
/// </summary>
public sealed partial class ZFallingOnTargetDamageCalculateEvent(float speed) : EntityEventArgs
{
    public float DamageMultiplier = 1;
    public float StunMultiplier = 1;
    public float Speed = speed;
}

/// <summary>
/// Event raised on a falling entity to inform it about the entities it is landing on and the impact speed.
/// </summary>
public sealed partial class ZImFallOnEvent(HashSet<EntityUid> targets, float speed) : EntityEventArgs
{
    public HashSet<EntityUid> Targets = targets;
    public float Speed = speed;
}

/// <summary>
/// Event raised on an entity that is being fallen on to inform it about the falling entity and the impact speed.
/// </summary>
public sealed partial class ZFellOnMeEvent(EntityUid fallen, float speed) : EntityEventArgs
{
    public EntityUid Fallen = fallen;
    public float Speed = speed;
}