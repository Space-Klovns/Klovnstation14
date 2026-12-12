#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DoAfter;
using Content.Shared.Input;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The crate pad as a connected player's client sees it: the cradle and the crate's loot stamp are networked, so a use
///         with an empty cradle is refused there at once, with the pad's line shown once (the server's copy is matched to
///         it), and a use with a stamped crate loaded starts its do-after before the server hears of it. Mechanism test,
///         on a test pad and a crate stamped in its prototype.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedKsExtractionCratePadSystem))]
public sealed class KsExtractionCratePadPredictionTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidCratePadPredicted
  components:
  - type: ItemSlots
    slots:
      cradle:
        whitelist:
          components:
          - KsRaidManifestCrate
  - type: KsExtractionCratePad

- type: entity
  id: KsTestManifestCratePredicted
  components:
  - type: Sprite
    sprite: Objects/Specific/Cargo/mail_large.rsi
    state: icon
  - type: Item
  - type: KsRaidManifestCrate
  - type: KsRaidLoot
    unitPrice: 120
";

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _pad = "KsTestRaidCratePadPredicted";
    private readonly EntProtoId _crate = "KsTestManifestCratePredicted";

    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";

    private const float GenerationCapSeconds = 120f;
    private const int ClientOnlyTicks = 3;
    private const int WatchTicks = 20;

    private EntityUid _ruleUid;

    /// <summary>
    ///     An open raid with the player's mob standing on a pad spawned at its first extraction point.
    /// </summary>
    private async Task<(EntityUid MobUid, EntityUid PadUid)> SetUpPad()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default, padUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            mobUid = SEntMan.SpawnAtPosition(HumanPrototype, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        _ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, _ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(_ruleUid).RaidMapUid!.Value;

        await Server.WaitPost(() =>
        {
            var beaconUid = SComp<KsRaidMapComponent>(raidMapUid).ExtractionPoints[0];
            var coordinates = SComp<TransformComponent>(beaconUid).Coordinates;
            padUid = SEntMan.SpawnAtPosition(_pad, coordinates);
            Server.System<SharedTransformSystem>().SetCoordinates(mobUid, coordinates);
        });
        await Pair.RunTicksSync(10);
        return (mobUid, padUid);
    }

    [Test]
    public async Task ClientPredictsTheRefusalOnceAndTheStart()
    {
        var (mobUid, padUid) = await SetUpPad();

        var refusal = "";
        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsExtractionPointComponent>(ToClientUid(padUid)).Live, Is.True, "precondition: the client knows the raid is open");
            refusal = Client.ResolveDependency<ILocalizationManager>().GetString(CComp<KsExtractionCratePadComponent>(ToClientUid(padUid)).EmptyMessage);
        });

        // An empty cradle: refused on the client before the server ticks, and shown once in all.
        await ClientActivate(padUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.False, "the client should start nothing at an empty pad");
            Assert.That(PopupCount(refusal), Is.EqualTo(1), "the client should show the pad's refusal at once");
        });

        var seen = new HashSet<PopupSystem.WorldPopupLabel>();
        for (var tick = 0; tick < WatchTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => seen.UnionWith(CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Text == refusal)));
        }

        Assert.That(seen, Has.Count.EqualTo(1), "the server's copy of the refusal should be matched to the predicted one, not shown again");

        // A stamped crate in the cradle: the client starts the do-after before the server hears of the click.
        await Server.WaitPost(() =>
        {
            var crateUid = SEntMan.SpawnAtPosition(_crate, SComp<TransformComponent>(padUid).Coordinates);
            var slotId = SComp<KsExtractionCratePadComponent>(padUid).SlotId;
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(padUid, slotId, crateUid, user: null), Is.True);
        });
        await Pair.RunTicksSync(5);
        await ClientActivate(padUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() => Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.True, "the client should predict a loaded pad locking on"));
    }

    /// <summary>
    ///     A crate stamped in another raid than the one the pad serves: refused on the client before the server hears
    ///         of the click, shown once.
    /// </summary>
    [Test]
    public async Task ClientPredictsTheStaleCrateRefusal()
    {
        var (mobUid, padUid) = await SetUpPad();
        await Server.WaitPost(() =>
        {
            var padComponent = SComp<KsExtractionCratePadComponent>(padUid);
            var raidIndex = SComp<KsExtractionRuleComponent>(_ruleUid).RaidIndex;
            Server.System<Content.Server._KS14.Extraction.Exits.KsExtractionCratePadSystem>().SetRaidIndex((padUid, padComponent), raidIndex + 1);

            var crateUid = SEntMan.SpawnAtPosition(_crate, SComp<TransformComponent>(padUid).Coordinates);
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(padUid, padComponent.SlotId, crateUid, user: null), Is.True);
        });
        await Pair.RunTicksSync(5);

        var refusal = "";
        await Client.WaitAssertion(() =>
        {
            var padComponent = CComp<KsExtractionCratePadComponent>(ToClientUid(padUid));
            Assert.That(padComponent.RaidIndex, Is.Not.Null, "precondition: the client knows which raid the pad serves");
            refusal = Client.ResolveDependency<ILocalizationManager>().GetString(padComponent.StaleMessage);
        });

        await ClientActivate(padUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<ActiveDoAfterComponent>(ToClientUid(mobUid)), Is.False, "the client should start nothing for a stale crate");
            Assert.That(PopupCount(refusal), Is.EqualTo(1), "the client should show the stale crate refusal at once");
        });

        var seen = new HashSet<PopupSystem.WorldPopupLabel>();
        for (var tick = 0; tick < WatchTicks; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => seen.UnionWith(CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Text == refusal)));
        }

        Assert.That(seen, Has.Count.EqualTo(1), "the server's copy of the refusal should be matched to the predicted one, not shown again");
    }

    private int PopupCount(string text)
    {
        return CEntMan.System<PopupSystem>().WorldLabels.Count(label => label.Text == text);
    }

    private async Task ClientActivate(EntityUid targetUid)
    {
        var netCoordinates = SEntMan.GetNetCoordinates(SComp<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.WaitPost(() =>
            {
                var inputManager = Client.ResolveDependency<IInputManager>();
                var function = ContentKeyFunctions.ActivateItemInWorld;
                var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = CEntMan.GetCoordinates(netCoordinates),
                    Uid = ToClientUid(targetUid),
                };

                CEntMan.System<InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }
}
