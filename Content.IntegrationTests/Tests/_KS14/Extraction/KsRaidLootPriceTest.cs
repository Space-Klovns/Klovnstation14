#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.Cargo.Systems;
using Content.Shared._RMC14.Vendors;
using Content.Shared._KS14.Extraction;
using Content.Shared.EntityTable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: everything a raid's loot tables can drop is worth something, so it scores and the sell hatch pays for
///         it, and everything the fence sells for scrip has a price. Read off the live prototypes, from every theme
///         and every vendor that takes the ledger's scrip; the module's data is not static, so the YAML linter does not
///         demand it of public checkouts, and without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidLootPriceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _moduleRule = "KsExtractionRule";

    [Test]
    public async Task EveryDroppableItemHasAPrice()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var map = await Pair.CreateTestMap();
        var tableSystem = Server.System<EntityTableSystem>();
        var pricingSystem = Server.System<PricingSystem>();

        // What every zone of every theme the module's rule draws its raids from can drop.
        Assert.That(SProtoMan.Index(_moduleRule).TryGetComponent<KsExtractionRuleComponent>(out var rule, SEntMan.ComponentFactory), Is.True);
        var dropIds = new SortedSet<string>();
        foreach (var raidEntry in rule!.Raids)
        {
            foreach (var themeId in raidEntry.Themes)
            foreach (var zone in SProtoMan.Index(themeId).Zones)
            {
                if (zone.Loot is not { } lootTable)
                    continue;

                foreach (var (spawn, _) in tableSystem.ListSpawns(SProtoMan.Index(lootTable)))
                {
                    dropIds.Add(spawn.Id);
                }
            }
        }

        Assert.That(dropIds, Is.Not.Empty, "no theme has a loot table");

        await Server.WaitAssertion(() =>
        {
            // All of them at once: a table is long, and one item at a time makes a long fix.
            var unpriced = new List<string>();
            foreach (var dropId in dropIds)
            {
                var uid = SEntMan.SpawnAtPosition(dropId, map.GridCoords);
                // Scoring and the hatch price an item the way the loot system does: without what it holds.
                if (pricingSystem.GetPrice(uid, includeContents: false) <= 0)
                    unpriced.Add(dropId);

                SEntMan.DeleteEntity(uid);
            }

            Assert.That(unpriced, Is.Empty, "in a raid loot table with no price");
        });
    }

    [Test]
    public async Task EveryPaidFenceEntryHasAPrice()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        // The scrip the ledger pays out is the currency the fence sells for.
        Assert.That(SProtoMan.Index(_moduleRule).TryGetComponent<KsRaidLedgerComponent>(out var ledger, SEntMan.ComponentFactory), Is.True);
        var fences = 0;
        foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
        {
            if (prototype.Abstract || !prototype.TryGetComponent<CMAutomatedVendorComponent>(out var vendor, SEntMan.ComponentFactory) || vendor.PointsType != ledger!.PointsType)
                continue;

            fences++;
            var paidEntries = 0;
            foreach (var section in vendor.Sections)
            {
                // A section with a take-one or take-all rule is the free kit.
                if (section.TakeOne != null || section.TakeAll != null)
                    continue;

                foreach (var entry in section.Entries)
                {
                    paidEntries++;
                    Assert.That(entry.Points, Is.GreaterThan(0), $"{prototype.ID}: {entry.Id} in {section.Name} is sold for scrip at no price");
                }
            }

            Assert.That(paidEntries, Is.GreaterThan(0), $"{prototype.ID} sells nothing for scrip");
        }

        Assert.That(fences, Is.GreaterThan(0), "no vendor sells for the ledger's scrip");
    }
}
