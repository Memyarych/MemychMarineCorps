using Content.Shared._Memych.ZLevels.Core.Components;

namespace Content.Shared.Movement.Systems;

public abstract partial class SharedMoverController
{
    /// <summary>
    /// Z-levels: true when both maps belong to the same z-level network, so moving between them
    /// is a vertical transition rather than a regular map change.
    /// </summary>
    private bool AreMapsInSameZLevelNetwork(EntityUid? mapA, EntityUid? mapB)
    {
        if (mapA is not { } a || mapB is not { } b)
            return false;

        if (a == b)
            return true;

        return TryComp<ZLevelMapComponent>(a, out var zMapA) &&
               TryComp<ZLevelMapComponent>(b, out var zMapB) &&
               zMapA.NetworkUid.IsValid() &&
               zMapA.NetworkUid == zMapB.NetworkUid;
    }
}
