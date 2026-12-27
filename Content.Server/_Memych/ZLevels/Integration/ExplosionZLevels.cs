using Content.Shared._Memych.ZLevels.Core;
using Robust.Shared;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    // Filter.Pvs only covers the explosion's own map. Mirror its range on the z-network so
    // players on other z-levels receive the audio entity; the client attenuates it per level.
    private void ApplyZLevelExplosionAudio(Filter filter, MapCoordinates position, float audioRange)
    {
        var zAudioRange = MathF.Max(audioRange, _cfg.GetCVar(CVars.NetMaxUpdateRange) * 2f);
        filter.AddInRangeZLevels(position, zAudioRange);
    }

    private static void ApplyZLevelFarExplosionAudio(
        Filter farFilter,
        MapCoordinates position,
        float audioRange,
        float farAudioRange)
    {
        farFilter.AddInRangeZLevels(position, farAudioRange).RemoveInRangeZLevels(position, audioRange);
    }
}
