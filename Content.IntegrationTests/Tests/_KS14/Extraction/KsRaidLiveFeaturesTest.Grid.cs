#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power.Bus;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared.Doors.Components;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The district power grid in the live themes (the module's themes that set <c>power.grid</c>): from a few fixed
///         seeds, a raid with a strip for every district, every district's bus live and its doors powered at the start,
///         and a sector's <see cref="KsRaidDoorPower.Plant"/> doors dying when that sector's lead is cut.
/// </summary>
public sealed partial class KsRaidLiveFeaturesTest
{
    [Test]
    public async Task LiveGridRaidsPowerEveryDistrictAndALeadCutKillsItsSector()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore($"{_moduleRule} is module data and the module is not here.");
            return;
        }

        var themes = KsRaidTestHelpers.GetRuleThemes(Pair, _moduleRule).FindAll(theme => theme.Power?.Grid != null);
        Assert.That(themes, Is.Not.Empty, "no live theme of the module sets power.grid");

        var raidsToMake = themes.SelectMany(theme => Seeds.Select(seed => (theme, seed))).ToList();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _moduleRule);
        await KsRaidTestHelpers.ReplaceRaids(Pair, ruleUid, raidsToMake);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();

        var cutsByTheme = new Dictionary<string, int>();
        for (var raid = 0; raid < raidsToMake.Count; raid++)
        {
            var (theme, seed) = raidsToMake[raid];
            var label = $"{theme.ID} seed {seed}";
            await Server.WaitPost(() => ruleSystem.SkipIntermission((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

            var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, mapUid));
            await CheckStripsAndStart(theme, mapUid, label);
            if (await CutALeadAndWatchItsDoorsDie(theme, mapUid, label))
                cutsByTheme[theme.ID] = cutsByTheme.GetValueOrDefault(theme.ID) + 1;

            await Server.WaitPost(() => ruleSystem.ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
            await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid,
                raid + 1 < raidsToMake.Count ? KsRaidPhase.Intermission : KsRaidPhase.Finished,
                (float) SComp<KsExtractionRuleComponent>(ruleUid).CollapseGrace.TotalSeconds * 2f + 5f);
        }

        foreach (var theme in themes)
        {
            Assert.That(cutsByTheme.GetValueOrDefault(theme.ID), Is.Positive,
                $"{theme.ID}: no seed of {Seeds.Length} had a sector with Plant doors to lose with its lead");
        }
    }

    /// <summary>
    ///     One strip per district (the core, the belt, each sector), the raid made within its attempts, every district's
    ///         bus live and every airlock powered once the chain has settled.
    /// </summary>
    private async Task CheckStripsAndStart(KsRaidThemePrototype theme, EntityUid mapUid, string label)
    {
        await WaitUntil(() => EveryStripBusLive(mapUid) && DoorPowerHolds(theme, mapUid, true, out _));
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            Assert.That(raidMap.Attempts, Is.InRange(1, theme.GenerationAttempts), $"{label}: attempts");

            var gridComponent = SComp<KsRaidPowerGridComponent>(mapUid);
            var expected = new HashSet<int> { KsRaidDistricts.Core, KsRaidDistricts.Belt };
            expected.UnionWith(Enumerable.Range(0, raidMap.Sectors.Count));
            Assert.That(gridComponent.Strips.Keys, Is.EquivalentTo(expected), $"{label}: a strip for each district");

            var busSystem = Server.System<KsPowerBusSystem>();
            foreach (var strip in gridComponent.Strips.Values)
            {
                Assert.That(busSystem.IsLive(mapUid, strip.Channel), Is.True, $"{label}: the {KsRaidDistricts.GetName(strip.District)}'s bus is dead at the start");
            }

            Assert.That(DoorPowerHolds(theme, mapUid, true, out var problem), Is.True, $"{label}: {problem}");
            WriteGridDraw(mapUid, gridComponent, label);
            CheckPowerRooms(theme, mapUid, label);
        });

        await AssertNoFlicker(theme, mapUid, label);
    }

    /// <summary>
    ///     Ticks a settled raid runs while every district's bus and every airlock is watched each tick: none may drop.
    /// </summary>
    private const int FlickerWatchTicks = 150;

    private async Task AssertNoFlicker(KsRaidThemePrototype theme, EntityUid mapUid, string label)
    {
        var dropped = 0;
        for (var tick = 0; tick < FlickerWatchTicks; tick++)
        {
            await Server.WaitPost(() =>
            {
                if (!EveryStripBusLive(mapUid) || !DoorPowerHolds(theme, mapUid, true, out _))
                    dropped++;
            });
            await Pair.RunTicksSync(1);
        }

        Assert.That(dropped, Is.Zero, $"{label}: a bus or a door lost power on {dropped} of {FlickerWatchTicks} ticks of a settled raid");
    }

    private bool EveryStripBusLive(EntityUid mapUid)
    {
        var busSystem = Server.System<KsPowerBusSystem>();
        return SComp<KsRaidPowerGridComponent>(mapUid).Strips.Values.All(strip => busSystem.IsLive(mapUid, strip.Channel));
    }

    /// <summary>
    ///     Cuts the lead of a sector with <see cref="KsRaidDoorPower.Plant"/> doors on its cable and waits for them to go
    ///         dark. False if no sector of the raid has any.
    /// </summary>
    private async Task<bool> CutALeadAndWatchItsDoorsDie(KsRaidThemePrototype theme, EntityUid mapUid, string label)
    {
        KsRaidStrip? strip = null;
        List<EntityUid> doors = [];
        await Server.WaitPost(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            var gridComponent = SComp<KsRaidPowerGridComponent>(mapUid);
            foreach (var candidate in gridComponent.Strips.Values.Where(candidate => candidate.District >= 0 && candidate.LeadTile != null && theme.Zones[raidMap.Sectors[candidate.District].Zone].DoorPower == KsRaidDoorPower.Plant).OrderBy(candidate => candidate.District))
            {
                var found = PlantDoorsOfDistrict(theme, mapUid, candidate.District);
                if (found.Count == 0)
                    continue;

                strip = candidate;
                doors = found;
                break;
            }

            if (strip == null)
                return;

            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            var anchored = Server.System<SharedMapSystem>().GetAnchoredEntitiesEnumerator(raidMap.GridUid, grid, strip.LeadTile!.Value);
            var leads = new List<EntityUid>();
            while (anchored.MoveNext(out var uid))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == theme.Power!.Grid!.LeadCable?.Id)
                    leads.Add(uid.Value);
            }

            Assert.That(leads, Is.Not.Empty, $"{label}: the lead tile {strip.LeadTile} holds no lead cable");
            leads.ForEach(lead => SEntMan.DeleteEntity(lead));
        });

        if (strip == null)
            return false;

        var cutTick = Server.ResolveDependency<IGameTiming>().CurTick;
        var receiverSystem = Server.System<SharedPowerReceiverSystem>();
        var dark = 0;
        await WaitUntil(() =>
        {
            dark = doors.Count(uid => !receiverSystem.IsPowered(uid));
            return dark == doors.Count;
        });

        var ticks = Server.ResolveDependency<IGameTiming>().CurTick.Value - cutTick.Value;
        Assert.That(dark, Is.EqualTo(doors.Count),
            $"{label}: after the lead of the {KsRaidDistricts.GetName(strip.District)} was cut, {doors.Count - dark} of its {doors.Count} Plant doors kept power");
        TestContext.Out.WriteLine($"{label}: lead of the {KsRaidDistricts.GetName(strip.District)} cut, its {doors.Count} Plant doors dark after {ticks} ticks ({ticks / (float) Server.ResolveDependency<IGameTiming>().TickRate:0.0} s)");
        return true;
    }

    private List<EntityUid> PlantDoorsOfDistrict(KsRaidThemePrototype theme, EntityUid mapUid, int district)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(mapUid);
        var gridSystem = Server.System<KsRaidPowerGridSystem>();
        var mapSystem = Server.System<SharedMapSystem>();
        var grid = new Entity<MapGridComponent>(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid));
        var found = new List<EntityUid>();
        foreach (var airlock in Server.System<KsRaidTileSystem>().GetAirlocks(raidMap, grid))
        {
            if (theme.Zones[airlock.Zone].DoorPower != KsRaidDoorPower.Plant
                || !SEntMan.TryGetComponent<ExtensionCableReceiverComponent>(airlock.Uid, out var receiverComponent)
                || receiverComponent.Provider is not { } provider)
            {
                continue;
            }

            var providerTile = mapSystem.TileIndicesFor(raidMap.GridUid, grid.Comp, SEntMan.GetComponent<TransformComponent>(provider.Owner).Coordinates);
            if (gridSystem.GetLowVoltageDistrict(gridComponent, providerTile) == district)
                found.Add(airlock.Uid);
        }

        return found;
    }

    /// <summary>
    ///     Writes each strip's area power receiver: what it supplies to its low-voltage network against what it can,
    ///         and its battery.
    /// </summary>
    private void WriteGridDraw(EntityUid mapUid, KsRaidPowerGridComponent gridComponent, string label)
    {
        var total = 0f;
        foreach (var strip in gridComponent.Strips.Values.OrderBy(strip => strip.District))
        {
            var network = SComp<PowerNetworkBatteryComponent>(strip.Apc);
            var battery = SComp<BatteryComponent>(strip.Apc);
            total += network.CurrentSupply;
            TestContext.Out.WriteLine($"{label}: {KsRaidDistricts.GetName(strip.District)} receiver supplies {network.CurrentSupply:0.0} W, battery {battery.LastCharge:0}/{battery.MaxCharge:0} J");
        }

        TestContext.Out.WriteLine($"{label}: all receivers supply {total:0.0} W");
    }
}
