using Content.Client._Memych.ZLevels.Light;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._Memych;

/// <summary>
/// Smoke test for the client-side z-level light. The overlay itself can only be exercised in a real
/// client (integration test clients do not spin up content client systems), but the CVars it reads and
/// the additive shader it draws with must exist, otherwise lights silently stop bleeding through the
/// floor.
/// </summary>
[TestFixture]
public sealed class ZLevelsLightTest
{
    private static readonly ProtoId<ShaderPrototype> AdditiveShader = "ZLevelLightAdditive";

    [Test]
    public async Task LightCvarsAndShaderAreConfigured()
    {
        await using var pair = await PoolManager.GetServerClient();

        var cfg = pair.Client.Resolve<IConfigurationManager>();
        var proto = pair.Client.Resolve<IPrototypeManager>();

        await pair.Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(cfg.GetCVar(CCVars.ZLevelsLightEnabled), Is.True);
                Assert.That(cfg.GetCVar(CCVars.ZLevelsLightMaxLevels), Is.EqualTo(2),
                    "Light should travel at most two z-levels.");
                Assert.That(cfg.GetCVar(CCVars.ZLevelsLightTransmission), Is.EqualTo(0.55f).Within(0.001f));
                Assert.That(cfg.GetCVar(CCVars.ZLevelsLightOcclusion), Is.True);
                Assert.That(cfg.GetCVar(CCVars.ZLevelsLightMaxLights), Is.EqualTo(64));
                Assert.That(cfg.GetCVar(CCVars.ZLevelsLightSpillRadius), Is.EqualTo(2f).Within(0.001f),
                    "Light from below should spread over the floor around an opening.");

                Assert.That(proto.HasIndex(AdditiveShader), Is.True,
                    "The z-level light additive shader prototype is missing.");

                Assert.That(typeof(ZLevelsLightOverlay).IsSubclassOf(typeof(Overlay)), Is.True);
            });
        });

        await pair.CleanReturnAsync();
    }
}
