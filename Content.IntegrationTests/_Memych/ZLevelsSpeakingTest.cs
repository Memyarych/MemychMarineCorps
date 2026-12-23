using Content.Server.Chat.Systems;
using Content.Server._Memych.ZLevels.Chat;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared.Chat;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;

namespace Content.IntegrationTests._Memych;

/// <summary>
/// Makes sure spoken messages are relayed to the z-level above and below the speaker.
/// </summary>
[TestFixture]
public sealed class ZLevelsSpeakingTest
{
    [Test]
    public async Task SpeechRelaysToNeighbouringZLevels()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;

        var belowMap = await pair.CreateTestMap();
        var aboveMap = await pair.CreateTestMap();

        EntityUid belowSpeaker = default;
        EntityUid aboveSpeaker = default;

        await server.WaitAssertion(() =>
        {
            var below = entMan.AddComponent<ZLevelMapComponent>(belowMap.MapUid);
            below.Depth = 0;
            below.MapAbove = aboveMap.MapUid;
            entMan.Dirty(belowMap.MapUid, below);

            var above = entMan.AddComponent<ZLevelMapComponent>(aboveMap.MapUid);
            above.Depth = 1;
            above.MapBelow = belowMap.MapUid;
            entMan.Dirty(aboveMap.MapUid, above);

            belowSpeaker = entMan.Spawn("MobHuman", belowMap.MapCoords);
            // A xeno on the other level: the relay must not depend on player-only components
            // such as ZLevelViewerComponent, which simple mobs and xenos do not have.
            aboveSpeaker = entMan.Spawn("MobXenoDrone", aboveMap.MapCoords);

            // Note: these entities are deliberately not players.
            var zLevels = entMan.System<ZLevelsSystem>();
            Assert.Multiple(() =>
            {
                Assert.That(zLevels.TryMapUp(belowMap.MapUid, out _), Is.True, "The lower map has no map above.");
                Assert.That(zLevels.TryMapDown(aboveMap.MapUid, out _), Is.True, "The upper map has no map below.");
            });
        });

        var chat = server.System<ChatSystem>();

        await server.WaitAssertion(() =>
        {
            chat.TrySendInGameICMessage(belowSpeaker, "Hello from below", InGameICChatType.Speak, ChatTransmitRange.Normal);
            chat.TrySendInGameICMessage(aboveSpeaker, "Hello from above", InGameICChatType.Speak, ChatTransmitRange.Normal);
        });

        // Relays are spawned after a short delay and live for a few seconds.
        await pair.RunSeconds(1);

        await server.WaitAssertion(() =>
        {
            var relaysBelow = CountRelaysOn(entMan, belowMap.MapUid);
            var relaysAbove = CountRelaysOn(entMan, aboveMap.MapUid);

            Assert.Multiple(() =>
            {
                Assert.That(relaysAbove, Is.GreaterThan(0), "Speech from the level below was not relayed up.");
                Assert.That(relaysBelow, Is.GreaterThan(0), "Speech from the level above was not relayed down.");
            });
        });

        // The relay's name override has to be localized, otherwise the chat shows a raw locale id.
        await server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Loc.GetString("zlevel-voice-from-up", ("name", "Bob")), Does.Contain("Bob"));
                Assert.That(Loc.GetString("zlevel-voice-from-down", ("name", "Bob")), Does.Contain("Bob"));
                Assert.That(Loc.TryGetString("zlevel-voice-from-up", out var up), Is.True, "zlevel-voice-from-up is missing from the locale.");
                Assert.That(up, Does.Not.StartWith("zlevel-voice-"), "zlevel-voice-from-up did not resolve.");
            });
        });

        await pair.CleanReturnAsync();
    }

    private static int CountRelaysOn(IEntityManager entMan, EntityUid mapUid)
    {
        var count = 0;
        var query = entMan.EntityQueryEnumerator<ZLevelVoiceRelayComponent, TransformComponent>();

        while (query.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapUid == mapUid)
                count++;
        }

        return count;
    }
}
