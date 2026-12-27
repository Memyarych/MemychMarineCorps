using Content.Shared._Memych.ZLevels.Core.EntitySystems;

namespace Content.Shared._RMC14.Power;

public abstract partial class SharedRMCPowerSystem
{
    [Dependency] private SharedZLevelsSystem _zLevels = default!;

    /// <summary>
    /// Returns the power network an entity on the given map belongs to. Maps inside a z-level network
    /// share one RMC power network, so reactors, APC charging and reactor-powered lights work across
    /// all levels of a ship or planet. Maps outside a network are their own network.
    /// </summary>
    protected EntityUid GetPowerNet(EntityUid? mapUid)
    {
        if (mapUid is not { } map)
            return EntityUid.Invalid;

        if (_zLevels.TryGetMapNetwork(map, out var network))
            return network.Owner;

        return map;
    }
}
