using System.Collections.Generic;
using System.Numerics;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Client.GameStates;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Network.Messages;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.IntegrationTests._Memych;

[TestFixture]
public sealed class ZLevelsMovementDiagTest
{
    [Test]
    public async Task DiagnoseMove()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var sEntMan = server.EntMan;
        var cEntMan = client.EntMan;
        var timing = server.ResolveDependency<IGameTiming>();

        await pair.RunTicksSync(5);
        await server.WaitPost(() => server.CfgMan.SetCVar(CVars.NetPVS, true));

        var bottomMap = await pair.CreateTestMap();
        var middleMap = await pair.CreateTestMap();
        var topMap = await pair.CreateTestMap();

        EntityUid player = default;
        EntityUid bottomMarker = default;
        EntityUid middleMarker = default;
        EntityUid topMarker = default;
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

            var tileDef = server.ResolveDependency<ITileDefinitionManager>()["OpenSpace"];
            var mapSys = sEntMan.System<SharedMapSystem>();
            mapSys.SetTile(topMap.Grid.Owner, topMap.Grid.Comp, new Vector2i(0, 0), new Tile(tileDef.TileId));

            player = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(middleMap.Grid.Owner, 0.5f, 0.5f));
            bottomMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(bottomMap.Grid.Owner, new Vector2(0.5f, 0.5f)));
            middleMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(middleMap.Grid.Owner, new Vector2(0.5f, 0.5f)));
            topMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(topMap.Grid.Owner, new Vector2(0.5f, 0.5f)));
            netBottomMarker = sEntMan.GetNetEntity(bottomMarker);
            netMiddleMarker = sEntMan.GetNetEntity(middleMarker);
            netTopMarker = sEntMan.GetNetEntity(topMarker);

            TestContext.Out.WriteLine($"maps: bottom={bottomMap.MapUid} middle={middleMap.MapUid} top={topMap.MapUid}");
            TestContext.Out.WriteLine($"markers: bottom={netBottomMarker} middle={netMiddleMarker} top={netTopMarker}");
            TestContext.Out.WriteLine($"map nets: bottom={sEntMan.GetNetEntity(bottomMap.MapUid)} middle={sEntMan.GetNetEntity(middleMap.MapUid)} top={sEntMan.GetNetEntity(topMap.MapUid)}");
        });

        await pair.RunTicksSync(10);

        ICommonSession? serverSession = null;
        await server.WaitAssertion(() =>
        {
            serverSession = server.PlayerMan.GetSessionById(client.Session!.UserId);
            server.PlayerMan.SetAttachedEntity(serverSession, player);
        });

        await pair.RunTicksSync(10);

        var markerSet = new HashSet<NetEntity> { netBottomMarker, netMiddleMarker, netTopMarker };
        var leaveLog = new List<string>();
        var clientDeletedLog = new List<string>();
        var allLeaveCount = 0;
        var clientEntMan = cEntMan;
        var cGameState = client.ResolveDependency<IClientGameStateManager>();
        await client.WaitPost(() =>
        {
            var local = client.PlayerMan.LocalEntity;
            TestContext.Out.WriteLine($"client local entity = {local}");
            cGameState.PvsLeave += msg =>
            {
                allLeaveCount++;
                TestContext.Out.WriteLine($"PVSLEAVE tick={msg.Tick} entities=[{string.Join(",", msg.Entities)}] chunks=[{string.Join(",", msg.ChunkEntities)}]");
                foreach (var ent in msg.Entities)
                {
                    if (markerSet.Contains(ent))
                        leaveLog.Add($"t{msg.Tick}:{ent}");
                }
                foreach (var ent in msg.ChunkEntities)
                {
                    if (markerSet.Contains(ent))
                        leaveLog.Add($"chunk t{msg.Tick}:{ent}");
                }
            };
            clientEntMan.EntityDeleted += ent =>
            {
                if (markerSet.Contains(ent.Comp.NetEntity))
                    clientDeletedLog.Add($"{ent.Comp.NetEntity}");
            };
        });

        async Task TickAndDump(string phase)
        {
            await pair.RunTicksSync(1);
            var serverInfo = "";
            var clientInfo = "";
            await server.WaitPost(() =>
            {
                serverInfo = $"tick={timing.CurTick} playerMap={(sEntMan.GetComponent<TransformComponent>(player).MapUid is { } pm ? pm.ToString() : "null")} eyes=[";
                if (sEntMan.TryGetComponent<ZLevelViewerComponent>(player, out var viewer))
                {
                    var parts = new List<string>();
                    foreach (var (offset, eye) in viewer.Eyes)
                    {
                        if (sEntMan.GetComponent<TransformComponent>(eye).MapUid is { } eyeMap)
                        {
                            sEntMan.TryGetComponent<ZLevelMapComponent>(eyeMap, out var zm);
                            parts.Add($"{offset}->{eyeMap}/d{zm?.Depth}");
                        }
                    }
                    serverInfo += string.Join(", ", parts);
                }
                serverInfo += "]";
            });
            await client.WaitPost(() =>
            {
                var parts = new List<string>();
                foreach (var (name, net) in new[] { ("B", netBottomMarker), ("M", netMiddleMarker), ("T", netTopMarker) })
                {
                    if (clientEntMan.TryGetEntity(net, out var ent))
                    {
                        var map = clientEntMan.GetComponent<TransformComponent>(ent.Value).MapUid;
                        parts.Add($"{name}={map}/net{(map is { } m ? clientEntMan.GetNetEntity(m) : default)}");
                    }
                    else
                    {
                        parts.Add($"{name}=MISSING");
                    }
                }
                clientInfo = $"client: {string.Join(" ", parts)} totalLeaveMsgs={allLeaveCount}";
            });
            TestContext.Out.WriteLine($"[{phase}] {serverInfo} | {clientInfo}");
        }

        await TickAndDump("initial");

        await server.WaitAssertion(() =>
        {
            var zLevels = sEntMan.System<ZLevelsSystem>();
            Assert.That(zLevels.TryMoveUp(player), Is.True);
            // Prevent falling back through the opening: make the landing tile solid now that the move happened.
            var tileDef = server.ResolveDependency<ITileDefinitionManager>()["Plating"];
            var mapSys = sEntMan.System<SharedMapSystem>();
            mapSys.SetTile(topMap.Grid.Owner, topMap.Grid.Comp, new Vector2i(0, 0), new Tile(tileDef.TileId));
            TestContext.Out.WriteLine("moved UP to top, set top tile solid");
        });
        for (var i = 0; i < 6; i++)
            await TickAndDump($"up+{i + 1}");

        await server.WaitAssertion(() =>
        {
            var zLevels = sEntMan.System<ZLevelsSystem>();
            Assert.That(zLevels.TryMoveDown(player), Is.True);
            TestContext.Out.WriteLine("moved DOWN to middle");
        });
        for (var i = 0; i < 6; i++)
            await TickAndDump($"down+{i + 1}");

        TestContext.Out.WriteLine($"PvsLeave markers: [{string.Join(", ", leaveLog)}]");
        TestContext.Out.WriteLine($"Client deleted markers: [{string.Join(", ", clientDeletedLog)}]");

        await pair.CleanReturnAsync();
    }
}

