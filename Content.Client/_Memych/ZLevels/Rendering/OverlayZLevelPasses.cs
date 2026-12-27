using Robust.Client.Graphics;

namespace Content.Client.Atmos.Overlays
{
    public sealed partial class GasTileOverlay
    {
        // Gas/fire belong to the map being rendered, so they are drawn on every stacked z-level pass.
        public override bool DrawOnAdditionalPasses => true;
    }
}

namespace Content.Client.Light
{
    public sealed partial class AfterLightTargetOverlay
    {
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class AmbientOcclusionOverlay
    {
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class BeforeLightTargetOverlay
    {
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class LightBlurOverlay
    {
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class RoofOverlay
    {
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class SunShadowOverlay
    {
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class TileEmissionOverlay
    {
        public override bool DrawOnAdditionalPasses => true;
    }
}

namespace Content.Client.Overlays
{
    public sealed partial class EntityHealthBarOverlay
    {
        // Health bars follow the entities on the map being rendered, including lower z-levels.
        public override bool DrawOnAdditionalPasses => true;
    }
}

namespace Content.Client.Parallax
{
    public sealed partial class ParallaxOverlay
    {
        // The lowest rendered level draws the parallax backdrop even when it is an additional pass.
        public override bool DrawOnAdditionalPasses => true;
    }
}

namespace Content.Client.Physics
{
    public sealed partial class JointVisualsOverlay
    {
        // Joints are map content, so they are drawn on every stacked z-level pass.
        public override bool DrawOnAdditionalPasses => true;
    }
}

namespace Content.Client.StatusIcon
{
    public sealed partial class StatusIconOverlay
    {
        // Status icons follow the entities on the map being rendered, including lower z-levels.
        public override bool DrawOnAdditionalPasses => true;
    }
}

namespace Content.Client._RMC14.NightVision
{
    public sealed partial class HalfNightVisionBrightnessOverlay
    {
        // Brightness must be applied to every stacked z-level pass, otherwise only the current
        // level is brightened and lower/upper levels stay dark.
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class ThreeQuartersVisionBrightnessOverlay
    {
        // Brightness must be applied to every stacked z-level pass, otherwise only the current
        // level is brightened and lower/upper levels stay dark.
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class NightVisionOverlay
    {
        // Draw each stacked z-level pass so night-vision-visible entities on lower/upper levels are
        // rendered too.
        public override bool DrawOnAdditionalPasses => true;
    }

    public sealed partial class NightVisionFilterOverlay
    {
        // The green tint is a fullscreen effect over the composed stack; draw it once on the final
        // z-level pass instead of skipping stacked passes or tinting them repeatedly.
        public override bool DrawOnAdditionalPasses => true;

        protected override bool BeforeDraw(in OverlayDrawArgs args)
        {
            return args.Viewport.IsFinalPass && base.BeforeDraw(in args);
        }
    }
}
