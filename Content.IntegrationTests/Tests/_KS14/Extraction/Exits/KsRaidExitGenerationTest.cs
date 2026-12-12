#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Containers.ItemSlots;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     A generated raid with an exit mix: the mix's kind stands on its share of the extraction tiles and the rule's plain
///         point on the rest (a mix asking for more than it may still leaves one plain), each crate pad has its crates
///         laid on the map before the raid opens, so they are stamped as loot of that raid, and the pad serves that
///         raid. Mechanism test, on its own theme, pad and crate.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExitCargoSystem))]
public sealed class KsRaidExitGenerationTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestExitGenPad
  components:
  - type: ItemSlots
    slots:
      cradle:
        whitelist:
          components:
          - KsRaidManifestCrate
  - type: KsExtractionCratePad
    cargo: KsTestExitGenCrate
    cargoCount: 2
    minCargoDistance: 4

- type: entity
  id: KsTestExitGenCrate
  components:
  - type: Item
  - type: KsRaidManifestCrate

# More conditional exits than the theme may have: one plain is kept anyway.
- type: ksRaidTheme
  parent: KsTestRaidTheme
  id: KsTestRaidThemeExitGen
  exits:
    minUnconditional: 0
    conditional: 5
    kinds:
    - prototype: KsTestExitGenPad

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleExitGen
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeExitGen
";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleExitGen";
    private readonly EntProtoId _pad = "KsTestExitGenPad";
    private readonly EntProtoId _plain = "KsTestRaidBeacon";
    private readonly EntProtoId _crate = "KsTestExitGenCrate";

    private const float GenerationCapSeconds = 120f;

    [Test]
    public async Task GeneratedRaidHasTheMixAndEachPadsCargoStamped()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitAssertion(() =>
        {
            var rule = SComp<KsExtractionRuleComponent>(ruleUid);
            var raidMapUid = rule.RaidMapUid!.Value;
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var gridComponent = SComp<MapGridComponent>(raidMap.GridUid);
            var mapSystem = Server.System<SharedMapSystem>();
            var lootSystem = Server.System<KsRaidLootSystem>();

            var pads = new List<EntityUid>();
            var plain = 0;
            foreach (var pointUid in raidMap.ExtractionPoints)
            {
                var prototype = SComp<MetaDataComponent>(pointUid).EntityPrototype?.ID;
                if (prototype == _pad.Id)
                    pads.Add(pointUid);
                else if (prototype == _plain.Id)
                    plain++;
            }

            Assert.That(raidMap.ExtractionPoints, Has.Count.EqualTo(2), "precondition: the theme has two extraction tiles");
            Assert.That(pads, Has.Count.EqualTo(1), "all the mix may draw should be its kind");
            Assert.That(plain, Is.EqualTo(1), "one plain way out should be kept");

            var padComponent = SComp<KsExtractionCratePadComponent>(pads[0]);
            Assert.That(padComponent.RaidIndex, Is.EqualTo(rule.RaidIndex), "the pad should serve the raid that opened");

            var crates = new List<EntityUid>();
            var query = SEntMan.AllEntityQueryEnumerator<KsRaidManifestCrateComponent, TransformComponent>();
            while (query.MoveNext(out var crateUid, out _, out var transformComponent))
            {
                if (transformComponent.MapUid == raidMapUid)
                    crates.Add(crateUid);
            }

            Assert.That(crates, Has.Count.EqualTo(padComponent.CargoCount), "the pad's crates should be laid on the raid map");
            foreach (var crateUid in crates)
            {
                Assert.That(SComp<MetaDataComponent>(crateUid).EntityPrototype?.ID, Is.EqualTo(_crate.Id));
                Assert.That(lootSystem.GetLoot(crateUid), Is.GreaterThan(0), "a laid crate should be stamped when the raid opens");
                Assert.That(lootSystem.GetRaidIndex(crateUid), Is.EqualTo(rule.RaidIndex), "stamped as this raid's loot");

                var tile = mapSystem.TileIndicesFor(raidMap.GridUid, gridComponent, SComp<TransformComponent>(crateUid).Coordinates);
                Assert.That(raidMap.ExtractionTiles, Does.Not.Contain(tile), "no crate on an extraction tile");
                Assert.That(raidMap.InsertionTiles, Does.Not.Contain(tile), "no crate on an insertion tile");
            }

            // One of them in the cradle opens its pad.
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(pads[0], padComponent.SlotId, crates[0], user: null), Is.True);
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(pads[0], pads[0], out _), Is.True, "a laid crate should open its own pad");
        });
    }
}
