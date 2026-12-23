namespace Content.Shared._Memych.ZLevels.Core.EntitySystems;

public abstract partial class SharedZLevelsSystem
{
    /// <summary>
    /// How many z-levels below the current one may be rendered (and therefore have PVS eyes).
    /// Driven by <c>zlevels.rendering.max_zLevels_below_rendering</c>.
    /// </summary>
    public static int MaxZLevelsBelowRendering = 5;

    /// <summary>
    /// How many z-levels above the current one may be rendered when looking up.
    /// Driven by <c>zlevels.rendering.max_zLevels_above_rendering</c>.
    /// </summary>
    public static int MaxZLevelsAboveRendering = 3;
    public const float ZLevelOffset = 0;

    public const float ZGravityForce = 9.8f;
    private const float ZVelocityLimit = 20.0f;
    private const int MaxStepsPerFrame = 10;

    /// <summary>
    /// The minimum speed required to trigger LandEvent events.
    /// </summary>
    private const float ImpactVelocityLimit = 4.1f;

    /// <summary>
    /// Distance to ground above which an entity is considered airborne (synced to BodyStatus.InAir).
    /// </summary>
    public const float AirborneHeightThreshold = 0.15f;
}