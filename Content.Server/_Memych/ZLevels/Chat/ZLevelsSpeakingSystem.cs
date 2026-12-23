using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Content.Shared.Chat;
using Content.Shared.IdentityManagement;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._Memych.ZLevels.Chat;

/// <summary>
/// Relays normal speech ("say") to the z-level above and below the speaker, so that voices carry
/// through openings in the floor/ceiling.
/// </summary>
public sealed partial class ZLevelsSpeakingSystem : EntitySystem
{
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private SharedZLevelsSystem _zLevel = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private EntityQuery<MapComponent> _mapQuery;

    private const float TransmitterLifetime = 3f;
    private const int MessageDelayMilliseconds = 333;

    public override void Initialize()
    {
        base.Initialize();

        _mapQuery = GetEntityQuery<MapComponent>();

        // Listen for every entity that speaks, not just players with a ZLevelViewerComponent:
        // NPCs, xenos, silicons and admins all have voices that should carry between floors.
        SubscribeLocalEvent<EntitySpokeEvent>(OnSpoke);
    }

    private void OnSpoke(EntitySpokeEvent args)
    {
        // Whispers, radio and emotes all come with a non-null obfuscated message. They are already
        // limited to their own level, and the relay copies below are whispers too, so this also
        // stops the relay from feeding back into itself.
        if (args.ObfuscatedMessage is not null)
            return;

        var source = args.Source;
        if (source == EntityUid.Invalid ||
            TerminatingOrDeleted(source) ||
            HasComp<ZLevelVoiceRelayComponent>(source))
        {
            return;
        }

        var xform = Transform(source);
        var sourceMap = xform.MapUid;
        if (sourceMap is null)
            return;

        var globalPosition = _transform.GetWorldPosition(xform);
        var message = args.Message;
        var name = Identity.Name(source, EntityManager);

        // Try transmit message to 1 zlevel down.
        if (_zLevel.TryMapDown(sourceMap.Value, out var belowMapUid) &&
            _mapQuery.TryComp(belowMapUid, out var belowMapComp))
        {
            TransmitMessageToZLevel(
                belowMapComp,
                globalPosition,
                message,
                Loc.GetString("zlevel-voice-from-up", ("name", name)));
        }

        // Try transmit message to 1 zlevel up.
        if (_zLevel.TryMapUp(sourceMap.Value, out var aboveMapUid) &&
            _mapQuery.TryComp(aboveMapUid, out var aboveMapComp))
        {
            TransmitMessageToZLevel(
                aboveMapComp,
                globalPosition,
                message,
                Loc.GetString("zlevel-voice-from-down", ("name", name)));
        }
    }

    private void TransmitMessageToZLevel(MapComponent mapComp, Vector2 position, string message, string nameOverride)
    {
        var targetPos = new MapCoordinates(position, mapComp.MapId);
        var transmit = Spawn(null, targetPos);
        EnsureComp<ZLevelVoiceRelayComponent>(transmit);
        EnsureComp<TimedDespawnComponent>(transmit).Lifetime = TransmitterLifetime;

        // It's not the most elegant solution, but as far as I understand, the entity doesn't have time
        // to enter the client's PVS after spawning, and we already start communicating through it.
        // A slight delay solves the problem.
        Timer.Spawn(MessageDelayMilliseconds,
            () =>
            {
                // Map or transmitter may be gone by now (round restart, z-level teardown).
                if (TerminatingOrDeleted(transmit))
                    return;

                _chat.TrySendInGameICMessage(
                    transmit,
                    message,
                    InGameICChatType.Whisper,
                    false,
                    nameOverride: nameOverride,
                    checkRadioPrefix: false,
                    ignoreActionBlocker: true);
            });
    }
}
