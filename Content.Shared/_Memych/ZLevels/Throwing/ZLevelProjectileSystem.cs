using System.Numerics;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared._RMC14.Projectiles;
using Content.Shared._RMC14.Weapons.Ranged.Prediction;
using Content.Shared.Projectiles;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._Memych.ZLevels.Throwing;

/// <summary>
/// Keeps z-physics out of the way of a shot physical projectile (arrows, bolts).
/// The gun system launches projectiles with BodyStatus.InAir so tile friction doesn't apply,
/// but z-physics would sync BodyStatus back to OnGround (the projectile is at ground height),
/// making it slide to a stop after a few tiles. Z-physics is resumed once the projectile embeds.
/// </summary>
/// <remarks>
/// It also moves RMC gun projectiles into the adjacent z-level when the shooter fired while
/// looking up/down and the projectile reaches an opening between the levels.
/// </remarks>
public sealed partial class ZLevelProjectileSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedZLevelsSystem _zLevels = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ZPhysicsComponent, ProjectileShotEvent>(OnShot);
        SubscribeLocalEvent<ZPhysicsComponent, EmbedEvent>(OnEmbed);
    }

    private void OnShot(Entity<ZPhysicsComponent> ent, ref ProjectileShotEvent args)
    {
        ent.Comp.Disabled = true;
        DirtyField(ent, ent.Comp, nameof(ZPhysicsComponent.Disabled));
    }

    private void OnEmbed(Entity<ZPhysicsComponent> ent, ref EmbedEvent args)
    {
        ent.Comp.Disabled = false;
        DirtyField(ent, ent.Comp, nameof(ZPhysicsComponent.Disabled));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ZLevelProjectileComponent, ProjectileComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var zProjectile, out _, out var xform))
        {
            if (zProjectile.Transitioned || zProjectile.Direction == 0)
                continue;

            // The server simulates authoritative projectiles. The client only simulates its own
            // predicted projectiles; plain replicas follow the transform updates sent by the server.
            if (_net.IsClient && !HasComp<PredictedProjectileClientComponent>(uid))
                continue;

            if (xform.MapUid is not { } sourceMap)
                continue;

            if (!_zLevels.TryMapOffset(sourceMap, zProjectile.Direction, out var targetMap))
                continue;

            var worldPosition = _transform.GetWorldPosition(xform);
            var previous = zProjectile.LastPosition ?? worldPosition;
            zProjectile.LastPosition = worldPosition;

            // Ignore teleport-sized jumps (e.g. after a reconciliation snap).
            if (Vector2.DistanceSquared(previous, worldPosition) > 16f)
                previous = worldPosition;

            if (!_zLevels.TryFindZShotOpening(sourceMap, targetMap, zProjectile.Direction, previous, worldPosition, out var opening))
                continue;

            zProjectile.Transitioned = true;

            var worldRotation = _transform.GetWorldRotation(xform);
            var velocity = Vector2.Zero;
            if (TryComp(uid, out PhysicsComponent? physics))
                velocity = physics.LinearVelocity;

            _transform.SetMapCoordinates(uid, new MapCoordinates(opening, _transform.GetMapId(targetMap.Owner)));
            _transform.SetWorldRotation(uid, worldRotation);

            if (physics != null)
                _physics.SetLinearVelocity(uid, velocity, body: physics);
        }
    }
}
