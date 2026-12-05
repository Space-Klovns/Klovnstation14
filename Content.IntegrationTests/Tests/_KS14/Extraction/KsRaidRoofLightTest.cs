#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared.Light.Components;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The light under a raid grid's roof comes from its theme: <see cref="KsRaidThemePrototype.RoofLight"/> is what the
///         generated grid's <see cref="ImplicitRoofComponent"/> says, which is what clients draw under it. Mechanism
///         test, on a test theme.
/// </summary>
[TestFixture]
public sealed class KsRaidRoofLightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _roofLitRule = KsRaidTestPrototypes.Ids.RoofLitRuleId;
    private readonly ProtoId<KsRaidThemePrototype> _roofLitTheme = "KsTestRaidThemeRoofLit";

    private const float GenerationCapSeconds = 120f;

    [Test]
    public async Task TheGridIsRoofedInTheThemesLight()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _roofLitRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitAssertion(() =>
        {
            var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
            var raidMap = SEntMan.GetComponent<KsRaidMapComponent>(rule.RaidMapUid!.Value);
            var expected = SProtoMan.Index(_roofLitTheme).RoofLight;

            Assert.That(SEntMan.TryGetComponent<ImplicitRoofComponent>(raidMap.GridUid, out var roofComponent), Is.True,
                "the raid grid should be roofed throughout");
            Assert.That(roofComponent!.Color, Is.EqualTo(expected), "the roof's light is the theme's");
            Assert.That(expected, Is.Not.EqualTo(Color.Black), "setup: the test theme's light is not the component's own default");

            Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, rule));
        });
    }
}
