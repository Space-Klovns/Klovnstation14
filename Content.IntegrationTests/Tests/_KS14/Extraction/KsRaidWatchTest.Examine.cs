#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Devices;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Radiation.Components;
using Content.Shared._KS14.Extraction;
using Content.Shared.CCVar;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What examining the watch tells: the time left, and the garbled dial in raw bluespace.
/// </summary>
public sealed partial class KsRaidWatchTest
{
    [Test]
    public async Task ExamineShowsTimeLeft()
    {
        await SetUp();

        Assert.That(await ExamineWatch(), Does.Contain(Message("ks-extraction-watch-examine-idle")), "no raid is open");

        await StartRaid(TimeSpan.FromMinutes(3), _raidMapUid);
        await Pair.RunTicksSync(10);

        // On the client, from what the server networked: the time left at that moment, up to the second.
        var text = "";
        var expected = "";
        await Client.WaitPost(() =>
        {
            var watchComponent = CEntMan.GetComponent<KsRaidWatchComponent>(Pair.ToClientUid(_watchUid));
            var totalSeconds = (int) Math.Ceiling((watchComponent.EndTime - Client.ResolveDependency<IGameTiming>().CurTime).TotalSeconds);
            expected = Message("ks-extraction-watch-examine-time", ("minutes", totalSeconds / 60), ("seconds", totalSeconds % 60));
            text = CEntMan.System<Content.Client.Examine.ExamineSystem>()
                .GetExamineText(Pair.ToClientUid(_watchUid), Pair.ToClientUid(_wearerUid)).ToMarkup();
        });

        Assert.That(text, Does.Contain(expected), "the dial counts down to the purge");

        await Server.WaitPost(() => Raise(new KsRaidPhaseChangedEvent(_ruleUid, KsRaidPhase.Intermission, TimeSpan.Zero, true)));
        await Pair.RunTicksSync(5);

        Assert.That(await ExamineWatch(), Does.Contain(Message("ks-extraction-watch-examine-idle")), "the raid is over");
    }

    /// <summary>
    ///     Raw bluespace is a real raid's void: a mob parented to the raid map outside the facility. A garbled watch
    ///         doesn't tick either, whatever radiation its wearer takes.
    /// </summary>
    [Test]
    public async Task RawBluespaceGarblesTheDial()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        MapCoordinates outside = default;
        EntityCoordinates inside = default;
        var sourceUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            _ruleUid = ruleUid;
            _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            var gridUid = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).GridUid;
            var bounds = Server.System<EntityLookupSystem>().GetWorldAABB(gridUid);
            outside = new MapCoordinates(new Vector2(bounds.Right + 5f, bounds.Center.Y), SEntMan.GetComponent<TransformComponent>(_raidMapUid).MapID);
            Assert.That(Server.System<KsRaidMapQuerySystem>().TryPickInsertionTile(_raidMapUid, out inside), Is.True, "precondition: the raid has an insertion tile");

            _wearerUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.HumanPrototype, inside);
            _watchUid = SEntMan.SpawnEntity(_watch, inside);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(_wearerUid, _watchUid, GlovesSlot, force: true), Is.True, "precondition: the wearer wears it");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _wearerUid);
            // On the wearer, so it goes where they go.
            sourceUid = SEntMan.SpawnEntity(_radiation, new EntityCoordinates(_wearerUid, Vector2.Zero));
            KsRaidTestHelpers.SleepNpcs(Pair, _raidMapUid);
        });

        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));
        Assert.That(await GetTickInterval(), Is.Not.Null, "precondition: inside, the watch ticks at its wearer's radiation");
        var garbledSuffix = TextAfterArguments("ks-extraction-watch-examine-garbled");
        var timeSuffix = TextAfterArguments("ks-extraction-watch-examine-time");

        Assert.That(await ExamineWatch(), Does.Contain(timeSuffix).And.Not.Contain(garbledSuffix), "precondition: inside, the dial tells the time");

        // Out into the void, for one radiation update and a little: not so long that the pocket puts the wearer back.
        var outSeconds = Server.CfgMan.GetCVar(CCVars.RadiationGridcastUpdateRate) + 0.2f;
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetMapCoordinates(_wearerUid, outside));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, outSeconds));

        Assert.That(await ExamineWatch(), Does.Contain(garbledSuffix).And.Not.Contain(timeSuffix), "out in raw bluespace, the dial reads nonsense");
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<RadiationReceiverComponent>(_wearerUid).CurrentRadiation,
            Is.GreaterThan(SEntMan.GetComponent<KsRaidWatchComponent>(_watchUid).TickThreshold), "precondition: out there the wearer still takes radiation"));
        Assert.That(await GetTickInterval(), Is.Null, "a garbled watch ticks");
        await Server.WaitPost(() => SEntMan.DeleteEntity(sourceUid));

        var warning = TimeSpan.FromSeconds(120);
        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, warning)));
        await Pair.RunTicksSync(5);

        Assert.That(await CountLabels(BuzzMessage(2, 0)), Is.Zero, "and a warning does not tell the time");
        Assert.That(await CountLabels(Message("ks-extraction-watch-static")), Is.EqualTo(1), "it crackles instead");

        // Back inside.
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(_wearerUid, inside));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 6f));
        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, TimeSpan.FromSeconds(60))));
        await Pair.RunTicksSync(5);

        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.EqualTo(1), "back inside, it tells the time again");
        Assert.That(await ExamineWatch(), Does.Contain(timeSuffix).And.Not.Contain(garbledSuffix), "and the dial reads true");
    }
}
