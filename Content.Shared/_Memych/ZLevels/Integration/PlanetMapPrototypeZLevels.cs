using Robust.Shared.GameStates;
using Robust.Shared.Utility;

namespace Content.Shared._RMC14.Rules;

public sealed partial class RMCPlanetMapPrototypeComponent
{
    [DataField, AutoNetworkedField]
    public List<ResPath> MapsBelow = new();

    [DataField, AutoNetworkedField]
    public List<ResPath> MapsAbove = new();
}
