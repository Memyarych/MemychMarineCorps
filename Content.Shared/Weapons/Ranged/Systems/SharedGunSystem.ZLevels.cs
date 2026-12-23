using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Throwing;
using Content.Shared.Projectiles;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <summary>
    /// Returns the z-level direction this shot should travel:
    /// -1 for the level below (shooter is looking down), 1 for the level above (looking up),
    /// 0 to keep the projectile on the shooter's level.
    /// </summary>
    private int GetZLevelShotDirection(EntityUid? user)
    {
        if (user is not { } shooter || !TryComp<ZLevelViewerComponent>(shooter, out var viewer))
            return 0;

        if (viewer.LookDown)
            return -1;

        if (viewer.LookUp)
            return 1;

        return 0;
    }

    /// <summary>
    /// Tags freshly spawned projectiles so that <see cref="ZLevelProjectileSystem"/> can move
    /// them into an adjacent level when they cross an opening between the levels.
    /// </summary>
    private void TagZLevelProjectiles(List<EntityUid> projectiles, int direction)
    {
        if (direction == 0)
            return;

        foreach (var projectile in projectiles)
        {
            if (!HasComp<ProjectileComponent>(projectile))
                continue;

            var comp = EnsureComp<ZLevelProjectileComponent>(projectile);
            comp.Direction = direction;
            comp.Transitioned = false;
            comp.LastPosition = null;
        }
    }
}
