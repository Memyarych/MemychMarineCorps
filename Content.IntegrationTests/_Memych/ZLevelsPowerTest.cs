using System.Collections.Generic;
using System.Reflection;
using Content.Server._Memych.ZLevels.Core;
using Content.Server._RMC14.Power;
using Content.Shared._Memych.ZLevels.Core.Components;
using Content.Shared._RMC14.Power;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._Memych;

/// <summary>
/// Makes sure RMC power treats every map of a z-level network as one power network, so reactors,
/// APCs and reactor-powered lights keep working across levels of a ship or planet.
/// </summary>
[TestFixture]
public sealed class ZLevelsPowerTest
{
    [Test]
    public async Task ZNetworkMapsSharePowerNet()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entMan = server.EntMan;

        var lowerMap = await pair.CreateTestMap();
        var upperMap = await pair.CreateTestMap();
        var standaloneMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var zLevels = entMan.System<ZLevelsSystem>();
            var power = entMan.System<RMCPowerSystem>();

            var network = zLevels.CreateMapNetwork();
            var maps = new Dictionary<EntityUid, int>
            {
                { lowerMap.MapUid, 0 },
                { upperMap.MapUid, 1 },
            };

            Assert.That(zLevels.TryAddMapsIntoNetwork(network, maps), Is.True,
                "Failed to register the test maps into a z-level network.");

            var getPowerNet = typeof(SharedRMCPowerSystem).GetMethod(
                "GetPowerNet",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(getPowerNet, Is.Not.Null, "SharedRMCPowerSystem.GetPowerNet was renamed.");

            EntityUid ResolvePowerNet(EntityUid map)
            {
                return (EntityUid) getPowerNet!.Invoke(power, new object?[] { map })!;
            }

            Assert.Multiple(() =>
            {
                Assert.That(ResolvePowerNet(lowerMap.MapUid), Is.EqualTo(network.Owner),
                    "The lower map does not resolve to its z-level network's power net.");
                Assert.That(ResolvePowerNet(upperMap.MapUid), Is.EqualTo(network.Owner),
                    "All levels of a z-level network must share one power net.");
                Assert.That(ResolvePowerNet(standaloneMap.MapUid), Is.EqualTo(standaloneMap.MapUid),
                    "A map outside a z-level network must be its own power net.");
            });
        });

        await pair.CleanReturnAsync();
    }
}
