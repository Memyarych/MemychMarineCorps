using System.Collections.Generic;
using System.Numerics;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;

namespace Content.IntegrationTests._Memych;

[TestFixture]
public sealed class ZLevelsMovementPvsTest
{
    [Test]
    public async Task MovingBetweenLevelsKeepsRenderedLevelInPvs()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var sEntMan = server.EntMan;
        var cEntMan = client.EntMan;

        await pair.RunTicksSync(5);
        await server.WaitPost(() => server.CfgMan.SetCVar(CVars.NetPVS, true));

        var bottomMap = await pair.CreateTestMap();
        var middleMap = await pair.CreateTestMap();
        var topMap = await pair.CreateTestMap();

        EntityUid player = default;
        NetEntity netBottomMarker = default;
        NetEntity netMiddleMarker = default;
        NetEntity netTopMarker = default;

        await server.WaitAssertion(() =>
        {
            var zLevels = sEntMan.System<ZLevelsSystem>();
            var network = zLevels.CreateMapNetwork();
            var maps = new Dictionary<EntityUid, int>
            {
                { bottomMap.MapUid, -1 },
                { middleMap.MapUid, 0 },
                { topMap.MapUid, 1 },
            };
            Assert.That(zLevels.TryAddMapsIntoNetwork(network, maps), Is.True);

            // Make the top level an opening directly above the player so moving down leaves the source
            // (upper) level visible both for rendering and through light openings.
            var tileDef = server.ResolveDependency<ITileDefinitionManager>()["OpenSpace"];
            var mapSys = sEntMan.System<SharedMapSystem>();
            mapSys.SetTile(topMap.Grid.Owner, topMap.Grid.Comp, new Vector2i(0, 0), new Tile(tileDef.TileId));

            player = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(middleMap.Grid.Owner, 0.5f, 0.5f));
            var bottomMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(bottomMap.MapUid, new Vector2(0.5f, 0.5f)));
            var middleMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(middleMap.MapUid, new Vector2(0.5f, 0.5f)));
            var topMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(topMap.MapUid, new Vector2(0.5f, 0.5f)));
            netBottomMarker = sEntMan.GetNetEntity(bottomMarker);
            netMiddleMarker = sEntMan.GetNetEntity(middleMarker);
            netTopMarker = sEntMan.GetNetEntity(topMarker);
        });

        await pair.RunTicksSync(10);

        ICommonSession? serverSession = null;
        await server.WaitAssertion(() =>
        {
            serverSession = server.PlayerMan.GetSessionById(client.Session!.UserId);
            server.PlayerMan.SetAttachedEntity(serverSession, player);
        });

        await pair.RunTicksSync(10);

        async Task AssertAllExpected(string phase, params NetEntity[] expected)
        {
            var missingTicks = new List<string>();
            for (var i = 0; i < 30; i++)
            {
                await pair.RunTicksSync(1);
                var tick = i;
                await client.WaitAssertion(() =>
                {
                    foreach (var net in expected)
                    {
                        if (!cEntMan.TryGetEntity(net, out _))
                            missingTicks.Add($"{tick}:{net}");
                    }
                });
            }

            Assert.That(missingTicks, Is.Empty, $"{phase}: entities left PVS during tick(s): {string.Join(", ", missingTicks)}");
        }

        // On middle level: both the lower level eye (always) and upper level (with LookUp) should be visible.
        await server.WaitAssertion(() =>
        {
            Assert.That(sEntMan.HasComponent<ZLevelViewerComponent>(player), Is.True);
            var z = sEntMan.System<ZLevelsSystem>();
            z.TryMoveUp(player);
            z.TryMoveDown(player);
        });
        await pair.RunTicksSync(20);

        await server.WaitAssertion(() =>
        {
            var viewer = sEntMan.GetComponent<ZLevelViewerComponent>(player);
            var actionEnt = viewer.ActionEntity!.Value;
            var action = sEntMan.GetComponent<Content.Shared.Actions.Components.ActionComponent>(actionEnt);
            sEntMan.EventBus.RaiseLocalEvent(player, new Content.Shared.Toggleable.ToggleActionEvent
            {
                Performer = player,
                Action = (actionEnt, action),
                Toggle = true,
            });
        });
        await pair.RunTicksSync(10);

        await AssertAllExpected("on middle, before up", netBottomMarker, netMiddleMarker, netTopMarker);

        await server.WaitAssertion(() =>
        {
            var zLevels = sEntMan.System<ZLevelsSystem>();
            Assert.That(zLevels.TryMoveUp(player), Is.True, "Player could not move up.");
        });
        await AssertAllExpected("after moving up (middle is source)", netBottomMarker, netMiddleMarker, netTopMarker);

        await server.WaitAssertion(() =>
        {
            var zLevels = sEntMan.System<ZLevelsSystem>();
            Assert.That(zLevels.TryMoveDown(player), Is.True, "Player could not move down.");
        });
        await AssertAllExpected("after moving down (top is source)", netBottomMarker, netMiddleMarker, netTopMarker);

        await pair.CleanReturnAsync();
    }
}
