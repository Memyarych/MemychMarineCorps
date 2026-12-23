using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Camera;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedRMCCameraSystem))]
public sealed partial class RMCCameraWatcherComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Computer;

    [DataField, AutoNetworkedField]
    public HashSet<NetEntity> Overrides = new();

    /// <summary>
    /// Server-side PVS eyes for adjacent z-levels around the watched camera, keyed by depth offset
    /// relative to the camera's map. Not networked or saved.
    /// </summary>
    public Dictionary<int, EntityUid> Eyes = new();
}
