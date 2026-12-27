using Content.Client.Viewport;
using Content.Shared._RMC14.Weather;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Map;

namespace Content.Client._RMC14.Weather
{
    public sealed partial class RMCWeatherFullscreenOverlay
    {
        // Z-levels render several maps into the viewport in stacked passes, so the weather blocker must
        // also draw in the final additional pass. Otherwise the upper floor is rendered on top of the
        // blocker and stays fully visible during weather.
        public override bool DrawOnAdditionalPasses => true;

        private bool ShouldDrawZLevelWeatherOverlay(in OverlayDrawArgs args)
        {
            if (!args.Viewport.IsFinalPass)
                return false;

            // The personal overlay only belongs to the local player's main viewport. Secondary viewports
            // (security cameras, monitors, ...) render their own eyes and must not inherit the player's
            // weather effect.
            return _player.LocalEntity is { } localPlayer &&
                   _entity.TryGetComponent(localPlayer, out EyeComponent? playerEye) &&
                   IsLocalPlayerViewport(args, playerEye.Eye);
        }

        private static bool IsLocalPlayerViewport(in OverlayDrawArgs args, IEye playerEye)
        {
            if (args.Viewport.Eye is ScalingViewport.ZEye zEye)
                return zEye.MainViewport;

            return args.Viewport.Eye == playerEye;
        }
    }

    public static partial class RMCWeatherOverlayHelpers
    {
        private static bool AreMapsInSameNetwork(IEntityManager entity, MapId mapA, MapId mapB)
        {
            return entity.System<RMCWeatherSystem>().AreMapsInSameNetwork(mapA, mapB);
        }
    }
}
