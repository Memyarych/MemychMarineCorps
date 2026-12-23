using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Memych.ZLevels.Core.Components;

/// <summary>
/// Allows entity to see through Z-levels
/// </summary>
[UnsavedComponent]
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(fieldDeltas: true)]
[Access(typeof(SharedZLevelsSystem))]
public sealed partial class ZLevelViewerComponent : Component
{
    /// <summary>
    /// Server-side PVS eyes, keyed by depth offset relative to the viewer's current map
    /// (negative = below, positive = above). Not networked or saved.
    /// </summary>
    public Dictionary<int, EntityUid> Eyes = new();

    /// <summary>
    /// We can look at 1 z-level up.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool LookUp;

    /// <summary>
    /// We can look at 1 z-level down. Purely an interaction/visual focus; lower levels are always
    /// rendered, but this lets the cursor target the level below.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool LookDown;

    #region Actions

    [DataField]
    public EntProtoId ActionId = "ActionToggleLookUp";

    [DataField]
    public EntProtoId LookDownActionId = "ActionToggleLookDown";

    [DataField, AutoNetworkedField]
    public EntityUid? ActionEntity;

    [DataField, AutoNetworkedField]
    public EntityUid? LookDownActionEntity;

    #endregion
}