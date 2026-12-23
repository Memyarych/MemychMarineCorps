using Robust.Shared.GameStates;

namespace Content.Shared._Memych.ZLevels.Chasm;

/// <summary>
/// Marks a Z-level map as having a lethal abyss below it.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ZLevelChasmComponent : Component;