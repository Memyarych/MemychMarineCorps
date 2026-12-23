using System.Collections.Generic;
using System.Numerics;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared._RMC14.Camera;
using Robust.Server.GameObjects;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;

namespace Content.IntegrationTests._Memych;

[TestFixture]
public sealed class ZLevelsCameraPvsTest
{
    [Test]
    public async Task CameraWatcherReceivesLowerZLevelEntities()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var sEntMan = server.EntMan;
        var cEntMan = client.EntMan;
        var sXform = sEntMan.System<SharedTransformSystem>();

        await pair.RunTicksSync(5);

        await server.WaitPost(() => server.CfgMan.SetCVar(CVars.NetPVS, true));
        Assert.That(server.CfgMan.GetCVar(CVars.NetPVS), Is.True);

        var lowerMap = await pair.CreateTestMap();
        var upperMap = await pair.CreateTestMap();

        var cameraPos = new Vector2(0.5f, 0.5f);
        var lowerPos = cameraPos + new Vector2(0.1f, 0.1f);
        var lowerMapPos = cameraPos + new Vector2(5f, 5f);

        EntityUid computer = default;
        EntityUid camera = default;
        EntityUid player = default;
        EntityUid lowerMapUid = default;
        EntityUid lowerGridUid = default;
        EntityUid lowerGridMob = default;
        NetEntity netLowerEnt = default;
        NetEntity netLowerGridEnt = default;
        NetEntity netControlEnt = default;
        NetEntity netLowerGridRoot = default;

        await server.WaitAssertion(() =>
        {
            lowerMapUid = lowerMap.MapUid;
            lowerGridUid = lowerMap.Grid.Owner;
            netLowerGridRoot = sEntMan.GetNetEntity(lowerGridUid);
            var zLevels = sEntMan.System<ZLevelsSystem>();
            var network = zLevels.CreateMapNetwork();
            var maps = new Dictionary<EntityUid, int>
            {
                { lowerMap.MapUid, 0 },
                { upperMap.MapUid, 1 },
            };
            Assert.That(zLevels.TryAddMapsIntoNetwork(network, maps), Is.True);

            var lowerEnt = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(lowerMap.MapUid, lowerMapPos));
            netLowerEnt = sEntMan.GetNetEntity(lowerEnt);
            Assert.That(sEntMan.GetComponent<TransformComponent>(lowerEnt).GridUid, Is.Null,
                "The map-spawned lower mob is unexpectedly attached to a grid.");

            lowerGridMob = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(lowerGridUid, lowerPos));
            netLowerGridEnt = sEntMan.GetNetEntity(lowerGridMob);
            Assert.That(sEntMan.GetComponent<TransformComponent>(lowerGridMob).GridUid,
                Is.EqualTo(lowerGridUid), "The grid-spawned lower mob is not attached to the lower grid.");

            var controlEnt = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(upperMap.MapUid, new Vector2(500f, 500f)));
            netControlEnt = sEntMan.GetNetEntity(controlEnt);

            camera = sEntMan.SpawnAtPosition("RMCSurveillanceCameraAlmayer", new EntityCoordinates(upperMap.MapUid, cameraPos));
            computer = sEntMan.SpawnAtPosition("RMCMonitorCameraAlmayer", new EntityCoordinates(upperMap.MapUid, Vector2.Zero));
            // Keep the player far from the watched camera so the player's own z-level eyes cannot
            // deliver the lower-level entities near the camera by accident.
            player = sEntMan.SpawnAtPosition("MobHuman", new EntityCoordinates(upperMap.MapUid, new Vector2(1000f, 1000f)));
        });

        // Let map init run so the camera console scans for cameras.
        await pair.RunTicksSync(10);

        ICommonSession? serverSession = null;
        await server.WaitAssertion(() =>
        {
            serverSession = server.PlayerMan.GetSessionById(client.Session!.UserId);
            server.PlayerMan.SetAttachedEntity(serverSession, player);
        });

        await pair.RunTicksSync(10);

        await client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(cEntMan.TryGetEntity(netLowerEnt, out _), Is.False,
                    "Lower-level map mob was already delivered before the camera PVS eyes existed.");
                Assert.That(cEntMan.TryGetEntity(netLowerGridEnt, out _), Is.False,
                    "Lower-level grid mob was already delivered before the camera PVS eyes existed.");
            });
        });

        await server.WaitAssertion(() =>
        {
            Assert.That(serverSession, Is.Not.Null);

            // Open the camera console and select the camera through the same events the UI uses.
            sEntMan.EventBus.RaiseLocalEvent(computer, new BoundUIOpenedEvent(RMCCameraUiKey.Key, computer, player));
            var watch = new RMCCameraWatchBuiMsg(sEntMan.GetNetEntity(camera))
            {
                UiKey = RMCCameraUiKey.Key,
                Actor = player,
                Entity = sEntMan.GetNetEntity(computer),
            };
            sEntMan.EventBus.RaiseLocalEvent(computer, watch);
        });

        await pair.RunSeconds(2);

        await server.WaitAssertion(() =>
        {
            Assert.That(serverSession, Is.Not.Null);
            Assert.That(serverSession!.ViewSubscriptions, Is.Not.Empty);

            // The camera watcher must have created a PVS eye on the lower z-level at the camera's
            // position, and that eye must be subscribed to the player's session.
            var hasLowerEye = false;
            foreach (var viewer in serverSession.ViewSubscriptions)
            {
                if (sEntMan.Deleted(viewer))
                    continue;

                var xform = sEntMan.GetComponent<TransformComponent>(viewer);
                if (xform.MapUid == lowerMap.MapUid &&
                    (sXform.GetWorldPosition(xform) - cameraPos).Length() < 0.1f)
                {
                    hasLowerEye = true;
                    break;
                }
            }

            Assert.That(hasLowerEye, Is.True,
                "Camera watcher has no PVS eye on the lower z-level at the camera position.");
        });

        await pair.RunTicksSync(10);

        await client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(cEntMan.TryGetEntity(netLowerEnt, out var mapMob), Is.True,
                    "Client did not receive the map-parented mob on the lower z-level from the camera eye.");
                Assert.That(cEntMan.TryGetEntity(netLowerGridEnt, out var gridMob), Is.True,
                    "Client did not receive the grid-parented mob on the lower z-level from the camera eye.");
                Assert.That(cEntMan.TryGetEntity(netLowerGridRoot, out var clientLowerGrid), Is.True,
                    "Client did not receive the lower z-level grid root.");
                Assert.That(cEntMan.TryGetEntity(netControlEnt, out _), Is.False,
                    "PVS is not actually culling the distant control entity.");

                if (cEntMan.TryGetEntity(netLowerEnt, out mapMob))
                {
                    var xform = cEntMan.GetComponent<TransformComponent>(mapMob.Value);
                    Assert.That(xform.MapUid, Is.Not.Null, "Lower map mob is not on a client map.");
                    Assert.That(cEntMan.HasComponent<MapComponent>(xform.MapUid!.Value), Is.True,
                        "Lower map mob's MapUid is not a MapComponent entity.");
                    Assert.That(cEntMan.GetComponent<MapComponent>(xform.MapUid!.Value).MapId,
                        Is.EqualTo(xform.MapID), "Lower map mob MapUid/MapId mismatch.");
                    Assert.That(xform.GridUid, Is.Null, "Map-spawned lower mob is unexpectedly on a grid.");

                    var sprite = cEntMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(mapMob.Value);
                    Assert.That(sprite.Visible, Is.True, "Lower map mob sprite is hidden.");
                    Assert.That(sprite.Tree, Is.Not.Null, "Lower map mob sprite is not in a sprite tree.");
                    Assert.That(sprite.TreeUid, Is.EqualTo(xform.MapUid),
                        "Lower map mob sprite is not in the lower map's sprite tree.");
                }

                if (cEntMan.TryGetEntity(netLowerGridEnt, out gridMob))
                {
                    var xform = cEntMan.GetComponent<TransformComponent>(gridMob.Value);
                    Assert.That(xform.MapUid, Is.Not.Null, "Lower grid mob is not on a client map.");
                    Assert.That(xform.GridUid, Is.Not.Null, "Lower grid mob has no client grid.");
                    Assert.That(xform.GridUid, Is.EqualTo(clientLowerGrid!.Value),
                        "Lower grid mob is attached to the wrong client grid.");
                    Assert.That(cEntMan.HasComponent<MapGridComponent>(xform.GridUid!.Value), Is.True,
                        "Lower grid mob's GridUid is not a MapGridComponent entity.");
                    Assert.That(xform.MapUid, Is.EqualTo(cEntMan.GetComponent<TransformComponent>(clientLowerGrid.Value).MapUid),
                        "Lower grid mob map and grid map mismatch.");

                    var sprite = cEntMan.GetComponent<Robust.Client.GameObjects.SpriteComponent>(gridMob.Value);
                    Assert.That(sprite.Visible, Is.True, "Lower grid mob sprite is hidden.");
                    Assert.That(sprite.Tree, Is.Not.Null, "Lower grid mob sprite is not in a sprite tree.");
                    Assert.That(sprite.TreeUid, Is.EqualTo(xform.GridUid),
                        "Lower grid mob sprite is not in the lower grid's sprite tree.");
                }

                var lowerMapId = cEntMan.GetComponent<MapComponent>(
                    cEntMan.GetComponent<TransformComponent>(clientLowerGrid!.Value).MapUid!.Value).MapId;
                var lowerSprites = new List<EntityUid>();
                var clientXforms = cEntMan.EntityQueryEnumerator<TransformComponent, Robust.Client.GameObjects.SpriteComponent>();
                while (clientXforms.MoveNext(out var uid, out var xform, out var sprite))
                {
                    if (sprite.Visible && sprite.TreeUid != null && xform.MapID == lowerMapId)
                        lowerSprites.Add(uid);
                }

                Assert.That(lowerSprites, Does.Contain(mapMob.Value),
                    "Lower map mob is missing from the visible lower-level sprites.");
                Assert.That(lowerSprites, Does.Contain(gridMob!.Value),
                    "Lower grid mob is missing from the visible lower-level sprites.");
            });
        });

        await pair.CleanReturnAsync();
    }
}
