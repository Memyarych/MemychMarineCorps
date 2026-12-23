using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Maps;
using Content.Server._Memych.ZLevels.Core;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._RMC14.Rules;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._Memych;

/// <summary>
/// Makes sure z-levels actually spawn, both for a station map (<c>StationZLevels</c> overrides on a
/// game map) and for a planet prototype (<c>mapsAbove</c>/<c>mapsBelow</c> on
/// <see cref="RMCPlanetMapPrototypeComponent"/>). A map that silently "loads without z-levels" should
/// fail here instead of being found by hand in game.
/// </summary>
[TestFixture]
public sealed class ZLevelsStationZNetworkTest
{
    private const string StationMapProto = "MemychAlmayer";
    private const string PlanetProto = "RMCPlanetLV624";

    [Test]
    public async Task StationMapSpawnsZNetwork()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var protoMan = server.ProtoMan;
        var ticker = entMan.System<GameTicker>();

        await server.WaitAssertion(() =>
        {
            Assert.That(protoMan.TryIndex<GameMapPrototype>(StationMapProto, out var mapProto), Is.True,
                $"Game map prototype {StationMapProto} is missing.");

            var opts = DeserializationOptions.Default with { InitializeMaps = true };
            ticker.LoadGameMap(mapProto, out _, opts);
        });

        await server.WaitAssertion(() =>
        {
            var networks = 0;
            ZLevelMapNetworkComponent? network = null;
            var query = entMan.EntityQueryEnumerator<ZLevelMapNetworkComponent>();
            while (query.MoveNext(out _, out var found))
            {
                networks++;
                network = found;
            }

            Assert.That(networks, Is.EqualTo(1),
                "Loading the station map should create exactly one z-level network.");
            Assert.That(network, Is.Not.Null);
            Assert.That(network!.ZLevels.Count, Is.EqualTo(4),
                "The station map lists one map below and two above, so the network must hold four levels.");

            var zLevels = entMan.System<ZLevelsSystem>();
            foreach (var (depth, mapUid) in network.ZLevels)
            {
                Assert.That(mapUid, Is.Not.Null, $"Depth {depth} of the station network is empty.");
                var uid = mapUid!.Value;

                Assert.That(entMan.TryGetComponent<ZLevelMapComponent>(uid, out var zMap), Is.True,
                    $"Map {uid} at depth {depth} has no ZLevelMapComponent.");
                Assert.That(zMap!.Depth, Is.EqualTo(depth),
                    $"Map {uid} is registered at depth {zMap.Depth} instead of {depth}.");

                Assert.That(zLevels.TryGetMapNetwork(uid, out var mapNetwork), Is.True,
                    $"Map {uid} at depth {depth} is not registered in a network.");
                Assert.That(mapNetwork.Owner, Is.EqualTo(network.Owner),
                    $"Map {uid} is registered in a different network.");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PlanetPrototypeSpawnsZNetwork()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entMan = server.EntMan;
        var protoMan = server.ProtoMan;
        var compFactory = server.Resolve<IComponentFactory>();
        var mapLoader = entMan.System<MapLoaderSystem>();
        var mapSystem = entMan.System<SharedMapSystem>();
        var zLevels = entMan.System<ZLevelsSystem>();

        await server.WaitAssertion(() =>
        {
            Assert.That(protoMan.TryIndex<EntityPrototype>(PlanetProto, out var planetProto), Is.True,
                $"Planet entity prototype {PlanetProto} is missing.");

            Assert.That(planetProto.TryComp<RMCPlanetMapPrototypeComponent>(out var planet, compFactory),
                Is.True, $"Planet prototype {PlanetProto} has no RMCPlanetMapPrototype component.");
            Assert.That(planet.MapsAbove.Count + planet.MapsBelow.Count, Is.GreaterThan(0),
                $"Planet prototype {PlanetProto} lists no z-levels.");

            Assert.That(mapLoader.TryLoadMap(planet.Map, out var map, out _), Is.True,
                $"Failed to load planet map {planet.Map}.");

            if (!mapSystem.IsInitialized(map.Value.Comp.MapId))
                mapSystem.InitializeMap(map.Value.Comp.MapId);

            Assert.That(zLevels.TrySetupPlanetZLevels(map.Value.Owner, planet.MapsBelow, planet.MapsAbove),
                Is.True, "Failed to set up the planet z-network.");

            Assert.That(zLevels.TryGetMapNetwork(map.Value.Owner, out var network), Is.True,
                "The planet map itself was not added to its z-network.");

            var expectedLevels = 1 + planet.MapsAbove.Count + planet.MapsBelow.Count;
            Assert.That(network.Comp.ZLevels.Count, Is.EqualTo(expectedLevels),
                "Every map listed on the planet prototype must be loaded into the network.");
        });

        await server.WaitRunTicks(1);
        await pair.CleanReturnAsync();
    }
}
