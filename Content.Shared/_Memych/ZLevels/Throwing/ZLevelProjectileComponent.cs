using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._Memych.ZLevels.Throwing;

/// <summary>
/// Marks a projectile that should pass into an adjacent z-level once it reaches an opening
/// (a transparent/empty tile) between the levels. The direction is captured from the shooter's
/// look-up/look-down state at the moment the shot is fired.
/// </summary>
/// <remarks>
/// This component is intentionally not networked: the server simulates authoritative projectiles,
/// while the shooting client simulates its own predicted projectile and applies the same logic locally.
/// </remarks>
[RegisterComponent]
public sealed partial class ZLevelProjectileComponent : Component
{
    /// <summary>
    /// -1 to travel to the level below, 1 to travel to the level above, 0 to stay on the current level.
    /// </summary>
    public int Direction;

    /// <summary>
    /// The projectile already moved to another level and must not be moved again.
    /// </summary>
    public bool Transitioned;

    /// <summary>
    /// The projectile's world position on the previous tick, used to find openings crossed during that tick.
    /// </summary>
    public Vector2? LastPosition;
}
