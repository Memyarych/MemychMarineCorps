using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Memych.ZLevels.Pulling;

/// <summary>
/// Component added to a pulled entity when the puller transitions to another z-level.
/// Handles smooth movement of the pulled entity towards the puller's position until
/// the pulled entity also transitions to the target z-level.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, UnsavedComponent, Access(typeof(ZLevelPullingSystem))]
public sealed partial class ZLevelPullingTransitionComponent : Component
{
    [DataField, AutoNetworkedField]
    public Vector2 StartPosition;

    [DataField, AutoNetworkedField]
    public Vector2 TargetPosition;

    [DataField, AutoNetworkedField]
    public EntityUid? TargetPuller;

    [DataField, AutoNetworkedField]
    public int TargetZLevel;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField]
    public TimeSpan? NextTransition;

    [DataField]
    public float TransitionSpeed = 5f;
}