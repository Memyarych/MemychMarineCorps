using Content.Server._Memych.ZLevels.Core;
using Content.Shared._RMC14.Light;
using Content.Shared._RMC14.Rules;

namespace Content.Server._RMC14.Rules.DistressSignal;

public sealed partial class CMDistressSignalRuleSystem
{
    [Dependency] private ZLevelsSystem _zLevels = default!;

    /// <summary>
    /// Spawns the configured z-levels of a planet map.
    /// </summary>
    private void SetupPlanetZLevels(EntityUid map, RMCPlanetMapPrototypeComponent planet, string planetId)
    {
        if (planet.MapsAbove.Count == 0 && planet.MapsBelow.Count == 0)
            return;

        if (!_zLevels.TrySetupPlanetZLevels(map, planet.MapsBelow, planet.MapsAbove))
            Log.Error($"Failed to set up z-levels for planet {planetId}!");
    }

    /// <summary>
    /// Applies an ambient light sequence to every map in the planet's z-network so all levels
    /// share the same lighting animation.
    /// </summary>
    private void ApplyPlanetAmbientLight(EntityUid xenoMap, bool sunrise, TimeSpan duration)
    {
        var effects = EnsureComp<RMCAmbientLightEffectsComponent>(xenoMap);
        var sequence = sunrise ? effects.Sunrise : effects.Sunset;
        var colorSequence = _rmcAmbientLight.ProcessPrototype(sequence);

        var maps = new List<EntityUid>();
        _zLevels.CollectZNetworkMaps(xenoMap, maps);

        foreach (var map in maps)
        {
            EnsureComp<RMCAmbientLightEffectsComponent>(map);
            var ambient = EnsureComp<RMCAmbientLightComponent>(map);
            _rmcAmbientLight.SetColor((map, ambient), colorSequence, duration);
        }
    }
}
