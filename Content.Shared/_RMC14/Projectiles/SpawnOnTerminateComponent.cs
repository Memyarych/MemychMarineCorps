using Content.Shared.Popups;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.Projectiles;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(RMCProjectileSystem))]
public sealed partial class SpawnOnTerminateComponent : Component
{
    // Server-only: used to clamp the spawn position. Not networked because the origin may be a
    // mob or grid that gets deleted while the projectile is still alive, which makes the PVS
    // state serializer log resolve errors for a stale entity reference.
    [DataField]
    public EntityCoordinates? Origin;

    [DataField(required: true), AutoNetworkedField]
    public EntProtoId Spawn;

    [DataField, AutoNetworkedField]
    public LocId? Popup;

    [DataField, AutoNetworkedField]
    public PopupType? PopupType;

    [DataField, AutoNetworkedField]
    public bool AdjustSpawn;

    [DataField, AutoNetworkedField]
    public float SpawnOffset;
}
