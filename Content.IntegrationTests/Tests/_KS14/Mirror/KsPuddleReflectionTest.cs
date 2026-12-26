#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.Mirror;
using Content.Shared._KS14.TileEffects.Effects;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Mirror;

/// <summary>
///     Puddles reflect by what is in them, which the client works out by itself.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMirrorReflectorComponent))]
public sealed class KsPuddleReflectionTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestMirrorShiny
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent
  ksReflectivity: 0.75

- type: reagent
  id: KsTestMirrorDull
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent
  ksReflectivity: 0

- type: reagent
  id: KsTestMirrorPlain
  name: reagent-name-water
  desc: reagent-desc-water
  physicalDesc: reagent-physical-desc-translucent
";

    private readonly ProtoId<ReagentPrototype> _shiny = "KsTestMirrorShiny";
    private readonly ProtoId<ReagentPrototype> _dull = "KsTestMirrorDull";
    private readonly ProtoId<ReagentPrototype> _plain = "KsTestMirrorPlain";
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly ProtoId<ReagentPrototype> BloodReagent = "Blood";
    private static readonly ProtoId<ReagentPrototype> InsectBloodReagent = "InsectBlood";
    private static readonly ProtoId<ReagentPrototype> AshReagent = "Ash";

    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task PuddleReflectsByItsMixture()
    {
        var testMap = await Pair.CreateTestMap();

        // Dull first: it has nothing to reflect with until something shiny is mixed in.
        var puddleUid = await Spill(testMap.GridCoords, _dull, 10f);
        var clientUid = Pair.ToClientUid(puddleUid);
        Assert.That(Pair.Client.EntMan.EntityExists(clientUid), "the puddle never reached the client");
        Assert.That(GetReflectivity(clientUid), Is.Zero);

        Assert.That(await Spill(testMap.GridCoords, _shiny, 10f), Is.EqualTo(puddleUid));
        Assert.That(GetReflectivity(clientUid), Is.EqualTo(0.375f).Within(0.01f), "half and half");

        await Spill(testMap.GridCoords, _shiny, 20f);
        Assert.That(GetReflectivity(clientUid), Is.EqualTo(0.5625f).Within(0.01f), "three parts to one");

        // It is the client's own, so states and prediction must leave it be, and the server have none.
        await Pair.RunTicksSync(30);
        Assert.That(GetReflectivity(clientUid), Is.EqualTo(0.5625f).Within(0.01f), "lost later on");
        Assert.That(Pair.Server.EntMan.HasComponent<KsMirrorReflectorComponent>(puddleUid), Is.False);
    }

    /// <summary>
    ///     The values in <c>Reagents/Partials/reflectivity.yml</c> are merged into upstream's reagents, not put in their place.
    /// </summary>
    [Test]
    public async Task PartialKeepsUpstreamReagents()
    {
        await Pair.Server.WaitAssertion(() =>
        {
            var defaultReflectivity = SProtoMan.Index(_plain).KsReflectivity;
            var water = SProtoMan.Index(WaterReagent);
            var blood = SProtoMan.Index(BloodReagent);

            Assert.That(water.KsReflectivity, Is.GreaterThan(defaultReflectivity));
            Assert.That(blood.KsReflectivity, Is.Positive.And.LessThan(defaultReflectivity));
            Assert.That(SProtoMan.Index(InsectBloodReagent).KsReflectivity, Is.EqualTo(blood.KsReflectivity), "a partial has to reach what inherits from it");
            Assert.That(SProtoMan.Index(AshReagent).KsReflectivity, Is.Zero);

            Assert.That(water.Recognizable, "upstream's data");
            Assert.That(blood.Standsout, "upstream's data");
            Assert.That(water.KsTileEffects.OfType<BoilTileEffect>().Any(), "another partial's data");
        });
    }

    private async Task<EntityUid> Spill(Robust.Shared.Map.EntityCoordinates coordinates, ProtoId<ReagentPrototype> reagent, float volume)
    {
        var puddleUid = EntityUid.Invalid;
        await Pair.Server.WaitPost(() =>
        {
            var solution = new Solution(reagent.Id, FixedPoint2.New(volume));
            Assert.That(Pair.Server.System<PuddleSystem>().TrySpillAt(coordinates, solution, out puddleUid, sound: false));
        });
        await Pair.RunTicksSync(10);
        return puddleUid;
    }

    private float GetReflectivity(EntityUid clientUid)
        => Pair.Client.EntMan.TryGetComponent<KsMirrorReflectorComponent>(clientUid, out var reflectorComponent)
            ? reflectorComponent.Reflectivity
            : 0f;
}
