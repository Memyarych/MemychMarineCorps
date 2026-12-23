using Robust.Client.Graphics;

namespace Content.Client._Memych.ZLevels.Light;

/// <summary>
/// Registers <see cref="ZLevelsLightOverlay"/>, which bleeds light between stacked z-levels through
/// openings in the floors that separate them, both downwards and upwards.
/// </summary>
public sealed partial class ZLevelsLightSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        _overlay.AddOverlay(new ZLevelsLightOverlay(EntityManager));
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlay.RemoveOverlay<ZLevelsLightOverlay>();
    }
}
