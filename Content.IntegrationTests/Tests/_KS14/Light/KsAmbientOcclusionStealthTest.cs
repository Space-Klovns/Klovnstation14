using System.Numerics;
using Content.Client._KS14.Light;
using Content.IntegrationTests.Fixtures;
using Content.Server.Stealth;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Light;

/// <summary>
///     A stealthed entity casts no ambient occlusion on any pass, and casts it again once stealth ends. Every pass (ordinary,
///         item, surface) takes its casters from the overlay's one filter, `CastsOcclusion`.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAmbientOcclusionCasterSystem))]
public sealed class KsAmbientOcclusionStealthTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestAoStealthBox
  components:
  - type: Sprite
    drawdepth: Objects
  - type: Stealth
";

    private readonly EntProtoId _boxPrototype = "KsTestAoStealthBox";

    private bool CastsOcclusion(EntityUid serverUid)
    {
        var clientUid = ToClientUid(serverUid);
        return CEntMan.System<KsAmbientOcclusionCasterSystem>()
            .CastsOcclusion((clientUid, CEntMan.GetComponent<SpriteComponent>(clientUid)));
    }

    [Test]
    public async Task StealthedEntityCastsNoAmbientOcclusion()
    {
        var map = await Pair.CreateTestMap();
        EntityUid box = default;
        await Server.WaitPost(() => box = SSpawnAtPosition(_boxPrototype, map.GridCoords.Offset(new Vector2(0.5f, 0.5f))));
        await Pair.RunTicksSync(10);

        var stealthSystem = SEntMan.System<StealthSystem>();

        await Client.WaitAssertion(() =>
        {
            var clientBox = ToClientUid(box);
            Assert.That(CEntMan.HasComponent<KsAmbientOcclusionCasterComponent>(clientBox), Is.True, "precondition: the box is a caster");
            Assert.That(CastsOcclusion(box), Is.False, "stealth on casts nothing");
        });

        await Server.WaitPost(() => stealthSystem.SetEnabled(box, false));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CastsOcclusion(box), Is.True, "stealth off casts again"));

        await Server.WaitPost(() => stealthSystem.SetEnabled(box, true));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CastsOcclusion(box), Is.False, "stealth back on casts nothing"));
    }
}
