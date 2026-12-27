using System.Numerics;
using Content.Client._Memych.ZLevels.Core;
using Content.Client.Viewport;
using Content.Shared._Memych.ZLevels.Core.Components;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Client._Memych.ZLevels.Core.Overlays;

public sealed partial class ZLevelBlurOverlay : Overlay
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IEntityManager _entity = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    private ClientZLevelsSystem? _zLevels;
    private readonly ShaderInstance? _blurShader;

    public override bool RequestScreenTexture => true;
    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool DrawOnAdditionalPasses => true;

    private readonly ProtoId<ShaderPrototype> _zBlurShader = "ZBlur";

    public ZLevelBlurOverlay()
    {
        IoCManager.InjectDependencies(this);
        _blurShader = _proto.Index(_zBlurShader).InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (args.MapId == MapId.Nullspace)
            return false;

        if (args.Viewport.Eye is ScalingViewport.ZEye zeye)
        {
            if (zeye.Depth < 0)
                return true;

            // While looking up, everything below the topmost watched level is blurred:
            // the player's current level and any intermediate levels between it and the watched one.
            return zeye.MainViewport && zeye.HighestDepth > 0 && zeye.Depth < zeye.HighestDepth;
        }

        // The player's current level (depth 0) renders with the regular eye instead of a ZEye.
        // Blur it too when the local player is looking up at a visible level above.
        if (args.Viewport.Eye != _eyeManager.CurrentEye)
            return false;

        if (_player.LocalEntity is not { } player ||
            !_entity.TryGetComponent<ZLevelViewerComponent>(player, out var viewer) ||
            !viewer.LookUp)
        {
            return false;
        }

        _zLevels ??= _entity.System<ClientZLevelsSystem>();
        return _zLevels.GetVisibleZLevelsAbove(player) > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || args.Viewport.Eye == null)
            return;

        var ambientColor = new Vector3(0, 0, 1);

        if (_entity.TryGetComponent<MapLightComponent>(args.MapUid, out var mapLight))
        {
            ambientColor = new Vector3(
                mapLight.AmbientLightColor.R,
                mapLight.AmbientLightColor.G,
                mapLight.AmbientLightColor.B);
        }

        _blurShader?.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _blurShader?.SetParameter("BLUR_COLOR", ambientColor);

        var worldHandle = args.WorldHandle;
        worldHandle.UseShader(_blurShader);
        worldHandle.DrawRect(args.WorldBounds, Color.White);
        worldHandle.UseShader(null);
    }
}