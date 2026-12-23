using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Maths;

namespace Content.Client._RMC14.NightVision;

public sealed class ThreeQuartersVisionBrightnessOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.BeforeLighting;

    // Brightness must be applied to every stacked z-level pass, otherwise only the current
    // level is brightened and lower/upper levels stay dark.
    public override bool DrawOnAdditionalPasses => true;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.DrawingHandle is not DrawingHandleWorld worldHandle)
            return;

        var worldBounds = args.WorldAABB;
        var brightnessColor = new Color(0.75f, 0.75f, 0.75f, 1.0f);

        worldHandle.DrawRect(worldBounds, brightnessColor);
    }
}
