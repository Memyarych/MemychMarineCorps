using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<float>
        BaseFallingDamage = CVarDef.Create("zlevels.base_falling_damage", 2.5f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float>
        BaseFallingOtherDamage = CVarDef.Create("zlevels.base_falling_other_damage", 0.4f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float>
        BaseFallingStunTime = CVarDef.Create("zlevels.base_falling_stun_time", 0.1f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float>
        BaseFallingOtherStunTime = CVarDef.Create("zlevels.base_falling_other_stun_time", 0.06f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<int> ZLevelsPhysicsTickRate =
        CVarDef.Create("zlevels.physics.tick_rate", 60, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> ZLevelsPhysicsClientSimulation =
        CVarDef.Create("zlevels.physics.client_simulation", true, CVar.SERVER | CVar.REPLICATED);

    /**
     * Loading
     */

    /// <summary>
    /// Whether z-level maps configured for planet prototypes are loaded at round start.
    /// </summary>
    public static readonly CVarDef<bool>
        ZLevelsLoadPlanet = CVarDef.Create("zlevels.loading.planet", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Whether z-level maps configured for ships/stations are loaded at round start.
    /// </summary>
    public static readonly CVarDef<bool>
        ZLevelsLoadShip = CVarDef.Create("zlevels.loading.ship", true, CVar.SERVER | CVar.REPLICATED);

    /**
     * Physics
     */

    public static readonly CVarDef<float>
        ZLevelsPhysicsGravityForce = CVarDef.Create("zlevels.physics.gravity_force", 9.8f, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<float>
        ZLevelsPhysicsVelocityLimit = CVarDef.Create("zlevels.physics.velocity_limit", 20f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// The minimum speed required to trigger LandEvent events.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsPhysicsImpactVelocity = CVarDef.Create("zlevels.physics.impact_velocity", 3f, CVar.SERVER | CVar.REPLICATED);

    /**
     * Rendering
     */

    /// <summary>
    /// How many z-levels below the current one may be rendered. Every rendered level costs a PVS eye
    /// on the server, so lowering this is the cheapest way to cut z-level network traffic.
    /// Defaults to the previous hardcoded value so visuals are unchanged.
    /// </summary>
    public static readonly CVarDef<int>
        ZLevelsRenderingMaxZLevelsBelowRendering = CVarDef.Create("zlevels.rendering.max_zLevels_below_rendering", 5, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// How many z-levels above the current one may be rendered while the viewer is looking up.
    /// Upper levels are loaded while the viewer's LookUp flag is enabled and the ceiling above is not
    /// opaque, and also without looking up when their floor has an opening close to the viewer, so light
    /// can bleed down through it.
    /// </summary>
    public static readonly CVarDef<int>
        ZLevelsRenderingMaxZLevelsAboveRendering = CVarDef.Create("zlevels.rendering.max_zLevels_above_rendering", 3, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// How many z-levels below the current one the client renders, clamped to 1..<see cref="ZLevelsRenderingMaxZLevelsBelowRendering"/>.
    /// </summary>
    public static readonly CVarDef<int>
        ZLevelsRenderingClientMaxZLevelsBelowRendering = CVarDef.Create("zlevels.rendering.client_max_zLevels_below_rendering", 5, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// How many z-levels above the current one the client renders, clamped to 1..<see cref="ZLevelsRenderingMaxZLevelsAboveRendering"/>.
    /// </summary>
    public static readonly CVarDef<int>
        ZLevelsRenderingClientMaxZLevelsAboveRendering = CVarDef.Create("zlevels.rendering.client_max_zLevels_above_rendering", 3, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Draws a lip under tile edges bordering an opening into the z-level below, giving floors visual thickness.
    /// </summary>
    public static readonly CVarDef<bool>
        ZLevelsRenderingTileVolume = CVarDef.Create("zlevels.rendering.tile_volume", true, CVar.SERVER | CVar.REPLICATED);

    /**
     * UI
     */

    /// <summary>
    /// Whether the local client shows the Look up / Look down action buttons in the action bar and menu.
    /// </summary>
    public static readonly CVarDef<bool>
        ZLevelsUiShowLookActions = CVarDef.Create("zlevels.ui.show_look_actions", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /**
     * Lighting
     */

    /// <summary>
    /// Whether lights on any z-level bleed through the openings that connect the levels, both downwards
    /// and upwards.
    /// </summary>
    public static readonly CVarDef<bool>
        ZLevelsLightEnabled = CVarDef.Create("zlevels.light.enabled", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Maximum number of z-levels above and below the rendered one that are scanned for lights.
    /// </summary>
    public static readonly CVarDef<int>
        ZLevelsLightMaxLevels = CVarDef.Create("zlevels.light.max_levels", 2, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Light transmission per z-level. Multiplied for every level the light travels through.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsLightTransmission = CVarDef.Create("zlevels.light.transmission", 0.55f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Whether walls block light from reaching openings.
    /// </summary>
    public static readonly CVarDef<bool>
        ZLevelsLightOcclusion = CVarDef.Create("zlevels.light.occlusion", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Maximum number of lights processed per z-level.
    /// </summary>
    public static readonly CVarDef<int>
        ZLevelsLightMaxLights = CVarDef.Create("zlevels.light.max_lights", 64, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// How far, in tiles, light that rose through an opening in the floor spreads over the floor around it.
    /// Light from above always lands on the tile directly under the opening.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsLightSpillRadius = CVarDef.Create("zlevels.light.spill_radius", 2f, CVar.SERVER | CVar.REPLICATED);


    /**
     * Audio
     */

    /// <summary>
    /// How many decibels of volume are subtracted from a PVS-positioned sound for every Z-level
    /// it is away from the listener.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsAudioPerLevelAttenuation = CVarDef.Create("zlevels.audio.per_level_attenuation_db", 2f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Occlusion added to a cross-Z-level sound when an opaque tile blocks the floor/ceiling between
    /// the source and the listener, on top of the flat per-level attenuation.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsAudioFloorOcclusion = CVarDef.Create("zlevels.audio.floor_occlusion", 3f, CVar.SERVER | CVar.REPLICATED);

    /**
     * Murk
     */

     /// <summary>
    /// Multiplier applied to SharedZLevelsSystem.ZLevelOffset to get how many tiles of murk
    /// radius one z-level costs. Murk sources are spheres, so this controls how far they punch
    /// through floors and ceilings. Replicated: the client renders the same border the server kills on.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsMurkZScale = CVarDef.Create("zlevels.murk.z_scale", 5f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Murk intensity above which an entity counts as being in the murk.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsMurkThreshold = CVarDef.Create("zlevels.murk.threshold", 0.5f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Opacity of a single murk layer. Full blackness is reached by stacking several murky z-levels.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsMurkMaxOpacity = CVarDef.Create("zlevels.murk.max_opacity", 0.5f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// Exponential smoothing rate for murk intensity changes, in units per second.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsMurkLerpRate = CVarDef.Create("zlevels.murk.lerp_rate", 6f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    /// How far, in tiles, noise is allowed to distort the murk border. Purely cosmetic - the
    /// gameplay border stays a clean circle, so this is also the size of that mismatch.
    /// </summary>
    public static readonly CVarDef<float>
        ZLevelsMurkNoiseStrength = CVarDef.Create("zlevels.murk.noise_strength", 1f, CVar.SERVER | CVar.REPLICATED);
}
