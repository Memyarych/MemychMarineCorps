namespace Content.Server._Memych.ZLevels.Chat;

/// <summary>
/// Marks the short-lived entities that relay a spoken message to another z-level, so the relayed
/// message is never relayed again by <see cref="ZLevelsSpeakingSystem"/>.
/// </summary>
[RegisterComponent]
public sealed partial class ZLevelVoiceRelayComponent : Component
{
}
