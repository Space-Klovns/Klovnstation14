#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.McqDialogue;
using Content.Shared._KS14.OreVent;
using Content.Shared._KS14.OreVent.Drone;
using Content.Shared._KS14.OreWell;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.OreVent;

/// <summary>
///     Ore vents: the tapping process (start, success, the two ways to fail), the scanner interaction that starts it, and
///         the drone that watches over it.
/// </summary>
[TestFixture]
[TestOf(typeof(OreVentSystem))]
public sealed class KsOreVentTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _vent = "KsTestOreVent";
    private readonly EntProtoId _ventWithDrone = "KsTestOreVentWithDrone";
    private readonly EntProtoId _slowStartVent = "KsTestOreVentSlowStart";
    private readonly EntProtoId _undiscoveredVent = "KsTestOreVentUndiscovered";
    private readonly EntProtoId _scanner = "KsTestOreVentScanner";
    private readonly EntProtoId _notAScanner = "KsTestOreVentNotAScanner";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Wall = "WallSolid";
    private static readonly EntProtoId Rock = "WallRock";
    private static readonly EntProtoId Rubble = "KsRubble";

    [TestPrototypes]
    private const string Prototypes = @"
- type: oreWellSetting
  id: KsTestOreVentWell
  totalResourceRateRange: 0.5,0.5
  resourceCountRange: 1,1
  possibleResourceTypes:
  - SteelOre

# The process entity that exists while a vent is being tapped.
- type: entity
  id: KsTestOreVentProcess

- type: entity
  id: KsTestOreVentDrone
  components:
  - type: Appearance
  - type: OreVentDrone

- type: entity
  id: KsTestOreVent
  components:
  - type: Transform
    anchored: true
  - type: Appearance
  - type: DoAfter
  - type: OreVent
    rockRubbleChance: 1
    floorRubbleChance: 0
    preExtractionDuration: 0.3
    clearingDuration: 0.3
    clearingIterations: 3
    clearRadius: 3
    extractionDuration: 1
    tappingProcessEntityProto: KsTestOreVentProcess
    oreWellSettingId: KsTestOreVentWell

- type: entity
  parent: KsTestOreVent
  id: KsTestOreVentWithDrone
  components:
  - type: OreVent
    droneEntityProto: KsTestOreVentDrone

- type: entity
  parent: KsTestOreVent
  id: KsTestOreVentSlowStart
  components:
  - type: OreVent
    preExtractionDuration: 2

# Not scanned yet, so it cannot be tapped yet.
- type: entity
  parent: KsTestOreVent
  id: KsTestOreVentUndiscovered
  components:
  - type: KsScanDiscoverable
    trueName: ks-scan-discovered-thing

- type: entity
  id: KsTestOreVentScanner
  components:
  - type: Item
  - type: KsDiscoveringScanner

- type: entity
  id: KsTestOreVentNotAScanner
  components:
  - type: Item
";

    private EntityCoordinates _ventCoordinates;
    private EntityUid _grid;

    private async Task SetUpMapAsync()
    {
        var testMap = await Pair.CreateTestMap();
        _grid = testMap.Grid;
        _ventCoordinates = new EntityCoordinates(_grid, new Vector2(0.5f, 0.5f));
    }

    private async Task<EntityUid> SpawnVentAsync(EntProtoId prototype)
    {
        EntityUid vent = default;
        await Server.WaitPost(() => vent = SEntMan.SpawnEntity(prototype, _ventCoordinates));
        return vent;
    }

    private async Task RunSecondsAsync(float seconds)
    {
        var tickRate = (float)Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int)(tickRate * seconds));
    }

    private OreVentComponent Component(EntityUid vent) => SEntMan.GetComponent<OreVentComponent>(vent);

    private async Task StartTappingAsync(EntityUid vent)
    {
        await Server.WaitPost(() => SEntMan.System<OreVentSystem>().StartTapping(vent));
        await Pair.RunTicksSync(2);
    }

    /// <summary>
    ///     A human holding <paramref name="itemPrototype"/>, standing next to the vent. The clearing only destroys
    ///         rock, so it is safe there.
    /// </summary>
    private async Task<(EntityUid User, EntityUid Item)> SpawnUserHoldingAsync(EntProtoId itemPrototype)
    {
        EntityUid user = default;
        EntityUid item = default;
        await Server.WaitPost(() =>
        {
            user = SEntMan.SpawnEntity(Human, new EntityCoordinates(_grid, new Vector2(0.5f, 1.5f)));
            item = SEntMan.SpawnEntity(itemPrototype, new EntityCoordinates(_grid, new Vector2(0.5f, 1.5f)));
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(user, item), Is.True, "precondition: the user holds the item");
        });

        return (user, item);
    }

    /// <returns>Whether the interaction was handled, i.e. whether the vent took it.</returns>
    private async Task<bool> UseOnVentAsync(EntityUid user, EntityUid item, EntityUid vent)
    {
        var handled = false;
        await Server.WaitPost(() => handled = SEntMan.System<SharedInteractionSystem>().InteractUsing(user, item, vent, new EntityCoordinates(_grid, new Vector2(0.5f, 0.5f)), checkCanInteract: false, checkCanUse: false));
        await Pair.RunTicksSync(2);
        return handled;
    }

    /// <summary>
    ///     The excavation question the vent has open for <paramref name="user"/>, if any.
    /// </summary>
    private EntityUid? FindExcavateDialogue(EntityUid user, EntityUid vent)
    {
        var dialogueEnumerator = SEntMan.EntityQueryEnumerator<ActiveMcqDialogueComponent>();
        while (dialogueEnumerator.MoveNext(out var dialogueUid, out var dialogueComponent))
        {
            if (dialogueComponent.Source == vent && dialogueComponent.User == user && !SEntMan.IsQueuedForDeletion(dialogueUid))
                return dialogueUid;
        }

        return null;
    }

    /// <summary>
    ///     Answers the excavation question the vent asked <paramref name="user"/>, with the message picking an option in
    ///         the dialogue sends. Fails if the vent asked them nothing.
    /// </summary>
    private async Task AnswerExcavateAsync(EntityUid user, EntityUid vent, string answerId)
    {
        await Server.WaitPost(() =>
        {
            var dialogueUid = FindExcavateDialogue(user, vent);
            Assert.That(dialogueUid, Is.Not.Null, "precondition: the vent asked the user whether to excavate it");

            var message = new McqDialogueDataSelectedMessage(answerId) { Actor = user, UiKey = McqDialogueUiKey.Key };
            SEntMan.EventBus.RaiseLocalEvent(dialogueUid!.Value, message);
        });

        await Pair.RunTicksSync(2);
    }

    /// <summary>
    ///     Scans the vent, and answers yes.
    /// </summary>
    private async Task ScanAndConfirmAsync(EntityUid user, EntityUid item, EntityUid vent)
    {
        await UseOnVentAsync(user, item, vent);
        await AnswerExcavateAsync(user, vent, "yes");
    }

    [Test]
    public async Task StartingTheTappingMarksTheVentAndSpawnsItsProcessEntity()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);

        await StartTappingAsync(vent);

        await Server.WaitAssertion(() =>
        {
            var component = Component(vent);
            Assert.That(component.BeingTapped, Is.True);
            Assert.That(component.Tapped, Is.False, "tapping has only just started");
            Assert.That(component.TappingProcessEntityUid, Is.Not.Null);
            Assert.That(SEntMan.EntityExists(component.TappingProcessEntityUid), Is.True);
            Assert.That(SEntMan.HasComponent<ActiveOreWellComponent>(vent), Is.False, "no ore well until it succeeds");
        });
    }

    [Test]
    public async Task TappingThatRunsItsCourseSucceedsAndCreatesAnOreWell()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        await StartTappingAsync(vent);

        EntityUid process = default;
        await Server.WaitPost(() => process = Component(vent).TappingProcessEntityUid!.Value);

        // Not done yet: the extraction takes a second.
        await RunSecondsAsync(0.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Component(vent).Tapped, Is.False, "halfway through, it must not be tapped");
            Assert.That(Component(vent).BeingTapped, Is.True);
        });

        await RunSecondsAsync(1f);
        await Server.WaitAssertion(() =>
        {
            var component = Component(vent);
            Assert.That(component.Tapped, Is.True);
            Assert.That(component.BeingTapped, Is.False);
            Assert.That(component.TappingProcessEntityUid, Is.Null);
            Assert.That(SEntMan.Deleted(process), Is.True, "the process entity goes away once tapping is over");

            Assert.That(SEntMan.TryGetComponent<ActiveOreWellComponent>(vent, out var well), Is.True, "success makes an ore well");
            Assert.That(well!.ResourceTypes, Is.Not.Empty);
            Assert.That(well.SettingId.Id, Is.EqualTo("KsTestOreVentWell"), "and from the vent's own setting");
        });
    }

    [Test]
    public async Task CancellingTheTappingLeavesTheVentUntappedWithNoOreWell()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        await StartTappingAsync(vent);

        EntityUid process = default;
        await Server.WaitPost(() => process = Component(vent).TappingProcessEntityUid!.Value);

        await Server.WaitPost(() => SEntMan.System<OreVentSystem>().CancelTapping(vent));

        // Run past the time the extraction would have finished, as a do-after that kept going would succeed then.
        await RunSecondsAsync(2f);

        await Server.WaitAssertion(() =>
        {
            var component = Component(vent);
            Assert.That(component.BeingTapped, Is.False);
            Assert.That(component.Tapped, Is.False, "cancelled, so it must never become tapped");
            Assert.That(SEntMan.HasComponent<ActiveOreWellComponent>(vent), Is.False);
            Assert.That(SEntMan.Deleted(process), Is.True);
        });
    }

    [Test]
    public async Task ADroneArrivesAndLeavesWhenTappingSucceeds()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_ventWithDrone);
        await StartTappingAsync(vent);

        EntityUid drone = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Component(vent).DroneEntityUid, Is.Not.Null, "tapping brings a drone");
            drone = Component(vent).DroneEntityUid!.Value;
            Assert.That(SEntMan.GetComponent<OreVentDroneComponent>(drone).VentUid, Is.EqualTo(vent));
        });

        await RunSecondsAsync(1.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Component(vent).Tapped, Is.True);
            Assert.That(Component(vent).DroneEntityUid, Is.Null);
            Assert.That(SEntMan.GetComponent<OreVentDroneComponent>(drone).VentUid, Is.Null, "the drone lets go of the vent");
            Assert.That(SEntMan.HasComponent<TimedDespawnComponent>(drone), Is.True, "and is on its way out");
        });
    }

    [Test]
    public async Task DestroyingTheDroneMidTappingFailsTheTapping()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_ventWithDrone);
        await StartTappingAsync(vent);

        EntityUid process = default;
        await Server.WaitPost(() =>
        {
            process = Component(vent).TappingProcessEntityUid!.Value;
            SEntMan.DeleteEntity(Component(vent).DroneEntityUid!.Value);
        });

        await RunSecondsAsync(2f);

        await Server.WaitAssertion(() =>
        {
            var component = Component(vent);
            Assert.That(component.BeingTapped, Is.False);
            Assert.That(component.Tapped, Is.False, "without the drone the tapping fails");
            Assert.That(SEntMan.HasComponent<ActiveOreWellComponent>(vent), Is.False);
            Assert.That(SEntMan.Deleted(process), Is.True);
        });
    }

    [Test]
    public async Task ScanningADiscoveredVentClearsTheAreaThenTapsIt()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);

        EntityUid nearRock = default;
        EntityUid farRock = default;
        EntityUid wall = default;
        await Server.WaitPost(() =>
        {
            nearRock = SEntMan.SpawnEntity(Rock, new EntityCoordinates(_grid, new Vector2(1.5f, 0.5f)));
            // Outside the vent's clearRadius of 3
            farRock = SEntMan.SpawnEntity(Rock, new EntityCoordinates(_grid, new Vector2(5.5f, 0.5f)));
            wall = SEntMan.SpawnEntity(Wall, new EntityCoordinates(_grid, new Vector2(-0.5f, 0.5f)));
        });

        await ScanAndConfirmAsync(user, scanner, vent);

        // The do-after takes 0.3 seconds and then the three iterations of the clearing run for 0.2 more.
        await RunSecondsAsync(0.35f);
        await Server.WaitAssertion(() => Assert.That(Component(vent).DoingClearing, Is.True, "precondition: clearing started"));

        await RunSecondsAsync(1f);
        await Server.WaitAssertion(() =>
        {
            var component = Component(vent);
            Assert.That(component.DoingClearing, Is.False, "clearing is over");
            Assert.That(component.BeingTapped || component.Tapped, Is.True, "and the tapping followed it");
            Assert.That(SEntMan.Deleted(nearRock), Is.True, "the clearing destroys the rock around the vent");
            Assert.That(SEntMan.Deleted(farRock), Is.False, "but only within its radius");
            Assert.That(SEntMan.Deleted(wall), Is.False, "and only rock: a built wall is left alone");
            Assert.That(RubbleAt(new Vector2(1.5f, 0.5f)), "the cleared rock leaves rubble (rockRubbleChance 1)");
        });

        await RunSecondsAsync(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Component(vent).Tapped, Is.True);
            Assert.That(SEntMan.HasComponent<ActiveOreWellComponent>(vent), Is.True);
        });
    }

    /// <summary>
    ///     The user's do-after takes the vent's time for it, not that of the clearing after it.
    /// </summary>
    [Test]
    public async Task ExcavatingTakesTheVentsPreExtractionTime()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_slowStartVent);
        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);

        await ScanAndConfirmAsync(user, scanner, vent);

        await Server.WaitAssertion(() =>
        {
            var doAfters = SEntMan.GetComponent<DoAfterComponent>(user).DoAfters.Values;
            Assert.That(doAfters, Has.Count.EqualTo(1), "precondition: the user is at work on the vent");
            Assert.That(doAfters.Single().Args.Delay, Is.EqualTo(Component(vent).PreExtractionDuration));
            Assert.That(Component(vent).PreExtractionDuration, Is.Not.EqualTo(Component(vent).ClearingDuration), "precondition: the two differ");
        });
    }

    private bool RubbleAt(Vector2 position)
    {
        var lookupSystem = SEntMan.System<EntityLookupSystem>();
        foreach (var nearbyUid in lookupSystem.GetEntitiesInRange(new EntityCoordinates(_grid, position), 0.2f))
        {
            if (SEntMan.GetComponent<MetaDataComponent>(nearbyUid).EntityPrototype?.ID == Rubble.Id)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Scanning a discovered vent only asks, as tgstation does. Nothing starts until the answer is yes.
    /// </summary>
    [Test]
    public async Task ScanningAsksBeforeClearing()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);

        Assert.That(await UseOnVentAsync(user, scanner, vent), "the vent takes the scan");
        await RunSecondsAsync(0.5f);
        await Server.WaitAssertion(() => Assert.That(Component(vent).DoingClearing, Is.False, "scanning alone starts nothing"));

        await AnswerExcavateAsync(user, vent, "no");
        await RunSecondsAsync(0.5f);

        await Server.WaitAssertion(() =>
        {
            var component = Component(vent);
            Assert.That(component.DoingClearing || component.BeingTapped || component.Tapped, Is.False, "answering no starts nothing");
        });
    }

    /// <summary>
    ///     The question is only open while the scanner it was asked with is in hand, so it can't be answered yes once
    ///         it's been put down.
    /// </summary>
    [Test]
    public async Task PuttingTheScannerDownClosesTheQuestion()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);

        await UseOnVentAsync(user, scanner, vent);
        await RunSecondsAsync(0.5f);
        await Server.WaitAssertion(() => Assert.That(FindExcavateDialogue(user, vent), Is.Not.Null, "precondition: the vent asks while the scanner is held"));

        await Server.WaitPost(() => SEntMan.System<SharedHandsSystem>().TryDrop(user, scanner));
        await RunSecondsAsync(0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(FindExcavateDialogue(user, vent), Is.Null, "putting the scanner down closes the question");
            Assert.That(Component(vent).DoingClearing, Is.False, "and nothing started");
        });
    }

    [Test]
    public async Task ScanningFromFarAwayStillClearsOnlyWhatIsNearTheVent()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);

        // Well outside the clear radius of 3.
        EntityUid farWall = default;
        await Server.WaitPost(() => farWall = SEntMan.SpawnEntity(Wall, new EntityCoordinates(_grid, new Vector2(9.5f, 0.5f))));

        await ScanAndConfirmAsync(user, scanner, vent);
        await RunSecondsAsync(2f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Component(vent).BeingTapped || Component(vent).Tapped, Is.True, "precondition: the clearing happened");
            Assert.That(SEntMan.Deleted(farWall), Is.False, "the control: a wall beyond the radius survives");
        });
    }

    [Test]
    public async Task ScanningWithSomethingThatIsNotAScannerDoesNothing()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        var (user, notScanner) = await SpawnUserHoldingAsync(_notAScanner);

        await UseOnVentAsync(user, notScanner, vent);
        await RunSecondsAsync(1.5f);

        await Server.WaitAssertion(() =>
        {
            var component = Component(vent);
            Assert.That(component.DoingClearing, Is.False);
            Assert.That(component.BeingTapped, Is.False);
            Assert.That(component.Tapped, Is.False);
        });
    }

    [Test]
    public async Task AnUndiscoveredVentCannotBeTappedUntilItIsScannedOnce()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_undiscoveredVent);
        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);

        // The first scan only discovers it.
        await UseOnVentAsync(user, scanner, vent);
        await RunSecondsAsync(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<Content.Shared._KS14.ScanDiscoverable.Base.KsScanDiscoverableComponent>(vent), Is.False, "precondition: now discovered");
            Assert.That(Component(vent).DoingClearing || Component(vent).BeingTapped || Component(vent).Tapped, Is.False, "discovering is not tapping");
        });

        // The second one starts the work, once confirmed.
        await ScanAndConfirmAsync(user, scanner, vent);
        await RunSecondsAsync(0.5f);
        await Server.WaitAssertion(() => Assert.That(Component(vent).DoingClearing, Is.True));
    }

    [Test]
    public async Task AnAlreadyTappedVentIsNotTappedAgain()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        await StartTappingAsync(vent);
        await RunSecondsAsync(1.5f);
        await Server.WaitAssertion(() => Assert.That(Component(vent).Tapped, Is.True, "precondition"));

        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);
        var handled = await UseOnVentAsync(user, scanner, vent);
        await RunSecondsAsync(1f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(handled, Is.False, "the vent does not take the interaction");
            Assert.That(Component(vent).DoingClearing, Is.False, "no second clearing");
            Assert.That(Component(vent).BeingTapped, Is.False, "no second tapping");
        });
    }

    [Test]
    public async Task AVentThatIsBeingTappedRefusesAnotherScan()
    {
        await SetUpMapAsync();
        var vent = await SpawnVentAsync(_vent);
        await StartTappingAsync(vent);

        var (user, scanner) = await SpawnUserHoldingAsync(_scanner);
        var handled = await UseOnVentAsync(user, scanner, vent);
        await RunSecondsAsync(0.5f);

        await Server.WaitAssertion(() =>
        {
            Assert.That(handled, Is.False, "the vent does not take the interaction");
            Assert.That(Component(vent).DoingClearing, Is.False, "a vent that is already being tapped does not start clearing");
            Assert.That(Component(vent).BeingTapped, Is.True);
        });
    }
}
