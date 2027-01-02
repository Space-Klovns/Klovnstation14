#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Speczones;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Hallucinations;
using Content.Shared.Random.Rules;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Speczones;

/// <summary>
///     The components a speczone prototype lists go on that zone's map, and reach the clients there.
/// </summary>
[TestFixture]
[TestOf(typeof(SpeczoneSystem))]
public sealed class KsSpeczoneComponentsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = true };

    private readonly ProtoId<SpeczonePrototype> _markedSpeczone = "KsTestMarkedSpeczone";
    private readonly ProtoId<SpeczonePrototype> _unmarkedSpeczone = "KsTestUnmarkedSpeczone";
    private readonly ProtoId<RulesPrototype> _markedRules = "KsTestInMarkedZone";

    [TestPrototypes]
    private const string RulesPrototypes = @"
- type: rules
  id: KsTestInMarkedZone
  rules:
  - !type:MapFitsWhitelistRule
    whitelist:
      components:
      - KsHallucinationZone
";

    /// <summary>
    ///     Not <c>[TestPrototypes]</c>, for the reason given on <see cref="KsSpeczoneTest"/>'s own.
    /// </summary>
    private const string SpeczonePrototypes = @"
- type: speczone
  id: KsTestMarkedSpeczone
  mapPath: /Maps/Test/_KS14/speczone_test.yml
  components:
  - type: KsHallucinationZone

- type: speczone
  id: KsTestUnmarkedSpeczone
  mapPath: /Maps/Test/_KS14/speczone_test.yml
";

    private SpeczoneSystem Speczones => SEntMan.System<SpeczoneSystem>();

    /// <summary>
    ///     Defining the zones is enough to load them: a prototype reload loads any speczone not loaded yet.
    /// </summary>
    private async Task LoadTestSpeczonesAsync()
    {
        await OverrideCVar(Side.Server, KsCCVars.SpeczonesEnabled, true);
        await Server.WaitPost(() =>
        {
            var changes = new Dictionary<Type, HashSet<string>>();
            SProtoMan.LoadString(SpeczonePrototypes, overwrite: true, changed: changes);
            SProtoMan.ResolveResults();
            SProtoMan.ReloadPrototypes(changes);
        });
        await Pair.RunTicksSync(5);
    }

    private EntityUid GetSpeczoneMap(ProtoId<SpeczonePrototype> id)
    {
        Assert.That(Speczones.TryGetSpeczoneEntity(id, out var speczone), Is.True, $"{id} is loaded");
        return speczone.Owner;
    }

    [Test]
    public async Task ListedComponentsGoOnThatZonesMapOnly()
    {
        await Pair.CreateTestMap(); // a map that is no speczone at all
        await LoadTestSpeczonesAsync();

        await Server.WaitAssertion(() =>
        {
            var marked = SEntMan.AllEntities<KsHallucinationZoneComponent>().Select(entity => entity.Owner);
            Assert.That(marked, Is.EquivalentTo(new[] { GetSpeczoneMap(_markedSpeczone) }), "the marker is on the marked zone's map and no other");
            Assert.That(SEntMan.HasComponent<KsHallucinationZoneComponent>(GetSpeczoneMap(_unmarkedSpeczone)), Is.False);
        });
    }

    /// <summary>
    ///     A rule whitelisting the marker, which is how per-zone ambient music is selected, is answered by the client.
    /// </summary>
    [Test]
    public async Task ClientRulesSeeTheMarkerOnlyInTheMarkedZone()
    {
        await LoadTestSpeczonesAsync();

        EntityUid player = default;
        await Server.WaitPost(() =>
        {
            player = SEntMan.SpawnEntity(null, Speczones.TryGetSpeczoneEntity(_markedSpeczone, out var speczone)
                ? speczone.Comp.EntryMarkers.Single().Comp.Coordinates
                : default);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, player);
        });

        await AssertClientRuleInZoneAsync(player, _markedSpeczone, expected: true);
        await AssertClientRuleInZoneAsync(player, _unmarkedSpeczone, expected: false);
    }

    private async Task AssertClientRuleInZoneAsync(EntityUid player, ProtoId<SpeczonePrototype> id, bool expected)
    {
        await Server.WaitAssertion(() => Assert.That(Speczones.TryInsertIntoSpeczone(player, id, out _), Is.True));
        await Pair.RunTicksSync(10);

        var netPlayer = SEntMan.GetNetEntity(player);
        var netMap = SEntMan.GetNetEntity(GetSpeczoneMap(id));
        await Client.WaitAssertion(() =>
        {
            var clientPlayer = CEntMan.GetEntity(netPlayer);
            var clientMap = CEntMan.GetEntity(netMap);
            Assert.That(CEntMan.GetComponent<TransformComponent>(clientPlayer).MapUid, Is.EqualTo(clientMap), "precondition: the client has the player in the zone");
            Assert.That(CEntMan.HasComponent<KsHallucinationZoneComponent>(clientMap), Is.EqualTo(expected), $"the client's copy of {id}'s map");

            var rules = CProtoMan.Index(_markedRules);
            Assert.That(CEntMan.System<RulesSystem>().IsTrue(clientPlayer, rules), Is.EqualTo(expected), $"the rule for the player in {id}");
        });
    }
}
