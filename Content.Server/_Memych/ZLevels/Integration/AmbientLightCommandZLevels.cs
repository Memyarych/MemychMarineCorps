using Content.Server._Memych.ZLevels.Core;
using Content.Shared._RMC14.Light;

namespace Content.Server._RMC14.Light;

public sealed partial class RMCAmbientLightCommand
{
    [Dependency] private ZLevelsSystem _zLevels = default!;

    private readonly List<EntityUid> _lightTargets = new();

    private void SetAmbientLightZLevels(
        EntityUid mapUid,
        RMCAmbientLightComponent mapLight,
        Color color,
        TimeSpan duration)
    {
        // Apply to every z-level of the target's network so lighting stays in sync vertically.
        _lightTargets.Clear();
        _zLevels.CollectZNetworkMaps(mapUid, _lightTargets);

        foreach (var target in _lightTargets)
        {
            var rmcLight = target == mapUid
                ? mapLight
                : EnsureComp<RMCAmbientLightComponent>(target);

            _lightSystem.SetColor((target, rmcLight), color, duration);
        }
    }

    private void SetAmbientLightSequenceZLevels(
        EntityUid mapUid,
        RMCAmbientLightComponent mapLight,
        List<Color> colors,
        TimeSpan duration)
    {
        // Apply to every z-level of the target's network so lighting stays in sync vertically.
        _lightTargets.Clear();
        _zLevels.CollectZNetworkMaps(mapUid, _lightTargets);

        foreach (var target in _lightTargets)
        {
            var rmcLight = target == mapUid
                ? mapLight
                : EnsureComp<RMCAmbientLightComponent>(target);

            _lightSystem.SetColor((target, rmcLight), colors, duration);
        }
    }
}
