namespace Content.Shared._RMC14.Camera;

public sealed partial class RMCCameraWatcherComponent
{
    /// <summary>
    /// Server-side PVS eyes for adjacent z-levels around the watched camera, keyed by depth offset
    /// relative to the camera's map. Not networked or saved.
    /// </summary>
    public Dictionary<int, EntityUid> Eyes = new();
}
