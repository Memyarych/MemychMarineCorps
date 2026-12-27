using System.Collections.Generic;
using System.Numerics;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared.Maps;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._Memych.ZLevels.Core.EntitySystems;
using Robust.Client.GameStates;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.IntegrationTests._Memych;

[TestFixture]
public sealed class ZLevelsUpDiagTest
{
    [Test]
    public async Task DiagnoseUp()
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
        NetEntity netTopMarker = default;
        NetEntity netMiddleMarker = default;
        NetEntity netBottomMarker = default;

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
            // Hole in top floor above player; middle floor under player stays solid.
            mapSys.SetTile(topMap.Grid.Owner, topMap.Grid.Comp, new Vector2i(0, 0), new Tile(tileDef.TileId));

            player = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(middleMap.Grid.Owner, 0.5f, 0.5f));
            var topMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(topMap.Grid.Owner, new Vector2(1.5f, 0.5f)));
            var middleMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(middleMap.Grid.Owner, new Vector2(1.5f, 0.5f)));
            var bottomMarker = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(bottomMap.Grid.Owner, new Vector2(1.5f, 0.5f)));
            netTopMarker = sEntMan.GetNetEntity(topMarker);
            netMiddleMarker = sEntMan.GetNetEntity(middleMarker);
            netBottomMarker = sEntMan.GetNetEntity(bottomMarker);
        });

        await pair.RunTicksSync(10);
        await server.WaitAssertion(() =>
        {
            var serverSession = server.PlayerMan.GetSessionById(client.Session!.UserId);
            server.PlayerMan.SetAttachedEntity(serverSession, player);
        });
        await pair.RunTicksSync(10);

        var markerSet = new HashSet<NetEntity> { netTopMarker, netMiddleMarker, netBottomMarker };
        var pvsEvents = new List<string>();
        await client.WaitPost(() =>
        {
            var cGameState = client.ResolveDependency<IClientGameStateManager>();
            cGameState.PvsLeave += msg =>
            {
                foreach (var ent in msg.Entities)
                    if (markerSet.Contains(ent)) pvsEvents.Add($"LEAVE t{msg.Tick.Value} {ent}");
                foreach (var ent in msg.ChunkEntities)
                    if (markerSet.Contains(ent)) pvsEvents.Add($"CHUNKLEAVE t{msg.Tick.Value} {ent}");
            };
        });

        await server.WaitAssertion(() =>
        {
            var z = sEntMan.System<SharedZLevelsSystem>();
            z.SetZVelocity(player, 8f);
        });

        for (var i = 0; i < 50; i++)
        {
            await pair.RunTicksSync(1);
            var serverInfo = "";
            var clientInfo = "";
            await server.WaitPost(() =>
            {
                var map = sEntMan.GetComponent<TransformComponent>(player).MapUid;
                var zp = sEntMan.TryGetComponent<ZPhysicsComponent>(player, out var z) ? $"z={z.LocalPosition:F2} v={z.Velocity:F2}" : "noz";
                var eyes = "";
                if (sEntMan.TryGetComponent<ZLevelViewerComponent>(player, out var viewer))
                {
                    var parts = new List<string>();
                    foreach (var (off, eye) in viewer.Eyes)
                        if (sEntMan.TryGetComponent<TransformComponent>(eye, out var ex) && ex.MapUid is { } em)
                            parts.Add($"{off}->{sEntMan.GetNetEntity(em).Id}");
                    eyes = string.Join(",", parts);
                }
                serverInfo = $"t={timing.CurTick.Value} smap={(map is { } m ? sEntMan.GetNetEntity(m).Id.ToString() : "null")} {zp} eyes=[{eyes}]";
            });
            await client.WaitPost(() =>
            {
                var local = client.PlayerMan.LocalEntity;
                var cmap = local is { } le ? cEntMan.GetComponent<TransformComponent>(le).MapUid : null;
                var cz = local is { } l2 && cEntMan.TryGetComponent<ZPhysicsComponent>(l2, out var z2) ? $"z={z2.LocalPosition:F2} v={z2.Velocity:F2}" : "noz";
                var parts = new List<string>();
                foreach (var (name, net) in new[] { ("T", netTopMarker), ("M", netMiddleMarker), ("B", netBottomMarker) })
                {
                    if (cEntMan.TryGetEntity(net, out var e))
                    {
                        var em = cEntMan.GetComponent<TransformComponent>(e.Value).MapUid;
                        parts.Add($"{name}={(em is { } emm ? cEntMan.GetNetEntity(emm).Id.ToString() : "null")}");
                    }
                    else parts.Add($"{name}=MISSING");
                }
                clientInfo = $"cmap={(cmap is { } cm ? cEntMan.GetNetEntity(cm).Id.ToString() : "null")} {cz} {string.Join(" ", parts)} ev={pvsEvents.Count}";
            });
            TestContext.Out.WriteLine($"[up {i}] {serverInfo} | {clientInfo}");
        }

        TestContext.Out.WriteLine("PVS EVENTS: " + string.Join("; ", pvsEvents));
        await pair.CleanReturnAsync();
    }
}

