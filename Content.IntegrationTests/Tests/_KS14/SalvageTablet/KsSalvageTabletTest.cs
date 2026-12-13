#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.SalvageTablet;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.SalvageTablet;

[TestFixture]
[TestOf(typeof(KsSalvageTabletSystem))]
public sealed class KsSalvageTabletTest : KsSalvageTabletTestBase
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly EntProtoId PassengerId = "PassengerIDCard";
    private readonly EntProtoId _tablet = "KsTestSalvageTablet";
    private readonly EntProtoId _allDealtTablet = "KsTestSalvageTabletAllDealt";
    private readonly EntProtoId _fauna = "KsTestSalvageTabletFauna";
    private const string ScanTask = "KsTestSalvageTabletScanTask";
    private const string SecondTask = "KsTestSalvageTabletSecondTask";
    private const string HighRankTask = "KsTestSalvageTabletHighRankTask";
    private const int ScanTaskPoints = 70;
    private const int ScanTaskReputation = 4;

    // The scan task outweighs every real task, so an account is always dealt it.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsSalvageTablet
  id: KsTestSalvageTablet
  components:
  - type: KsSalvageTablet
    dropCooldown: 5

# More slots than there are tasks, so every task on offer is dealt: what a new salvager has, at rank 0.
- type: entity
  parent: KsTestSalvageTablet
  id: KsTestSalvageTabletAllDealt
  components:
  - type: KsSalvageTablet
    taskSlots: 50

- type: entity
  parent: MobGoliath
  id: KsTestSalvageTabletFauna

- type: ksSalvageTask
  id: KsTestSalvageTabletScanTask
  name: ks-salvage-tablet-task-goliath
  icon: MobGoliath
  objective: !type:KsSalvageCorpseObjective
    prototypes: [ KsTestSalvageTabletFauna ]
  minAmount: 2
  maxAmount: 2
  pointsPerUnit: 35
  reputation: 4
  duration: 20
  weight: 1000000000

# Any task will do for the tests that track, drop and expire: it is a corpse task, so no stack is needed.
- type: ksSalvageTask
  id: KsTestSalvageTabletSecondTask
  name: ks-salvage-tablet-task-goliath
  icon: MobGoliath
  objective: !type:KsSalvageCorpseObjective
    prototypes: [ KsTestSalvageTabletFauna ]
  minAmount: 100
  maxAmount: 100
  duration: 5
  weight: 1000000000

- type: ksSalvageTask
  id: KsTestSalvageTabletHighRankTask
  name: ks-salvage-tablet-task-goliath
  icon: MobGoliath
  objective: !type:KsSalvageCorpseObjective
    prototypes: [ KsTestSalvageTabletFauna ]
  minRank: 99
  weight: 1000000000
";

    /// <summary>
    ///     A human holding a tablet in one hand and an ID in the other.
    /// </summary>
    private Task<Scene> SetUpAsync(EntProtoId card, EntProtoId? tablet = null) => SetUpSceneAsync(card, tablet ?? _tablet);

    private readonly ProtoId<KsSalvageTaskPrototype> _scanTaskId = ScanTask;
    private readonly ProtoId<KsSalvageTaskPrototype> _secondTaskId = SecondTask;

    private int TicksFor(float seconds) => (int)(seconds * (float)Server.ResolveDependency<IGameTiming>().TickRate);

    private async Task<EntityUid> SpawnFaunaAsync(Scene scene, bool dead)
    {
        var faunaUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            faunaUid = SEntMan.SpawnEntity(_fauna, scene.Coordinates);
            if (dead)
                SEntMan.System<MobStateSystem>().ChangeMobState(faunaUid, MobState.Dead);
        });
        await Pair.RunTicksSync(2);
        return faunaUid;
    }

    /// <summary>
    ///     Uses the tablet on a target and waits out the scan.
    /// </summary>
    private async Task ScanAsync(Scene scene, EntityUid targetUid)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedInteractionSystem>().InteractUsing(scene.UserUid, scene.TabletUid, targetUid, scene.Coordinates);
        });
        await Pair.RunTicksSync(TicksFor(3f));
    }

    [Test]
    public async Task LoginTakesASalvageIdAndDealsTasks()
    {
        var scene = await SetUpAsync(SalvageId);

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            Assert.That(salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid), Is.True, "A salvage ID must log in.");
            Assert.That(Tablet(scene).Comp.BoundCard, Is.EqualTo(scene.CardUid));

            var tasks = Account(scene).Comp.Tasks;
            Assert.That(Tablet(scene).Comp.TaskSlots, Is.EqualTo(6), "A tablet offers six tasks.");
            Assert.That(tasks, Has.Count.EqualTo(Tablet(scene).Comp.TaskSlots), "Every task slot must be dealt.");
            Assert.That(tasks.Any(task => task.Tracked || task.EndTime != null), Is.False, "A dealt task must wait to be tracked before its time runs.");
            Assert.That(tasks.Select(task => task.Task.Id).Distinct().Count(), Is.EqualTo(tasks.Count), "No task may be dealt twice.");
            Assert.That(tasks.Any(task => task.Task.Id == ScanTask), Is.True, "The heavy test task was not dealt, so weights do nothing.");
            Assert.That(tasks.Any(task => task.Task.Id == HighRankTask), Is.False, "A task above the account's rank must not be dealt.");
        });
    }

    [Test]
    public async Task LoginRefusesAnIdWithoutSalvageAccess()
    {
        var scene = await SetUpAsync(PassengerId);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryLogin(Tablet(scene), scene.UserUid), Is.False);
            Assert.That(Tablet(scene).Comp.BoundCard, Is.Null);
            Assert.That(SEntMan.HasComponent<KsMinerAccountComponent>(scene.CardUid), Is.False);
        });
    }

    [Test]
    public async Task DroppingReplacesTheTaskAndStartsACooldown()
    {
        var scene = await SetUpAsync(SalvageId);

        ProtoId<KsSalvageTaskPrototype> AnyOtherTask() => Account(scene).Comp.Tasks.First(task => task.Task.Id != ScanTask && task.Task.Id != SecondTask).Task;

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid);

            var dropped = AnyOtherTask();
            Assert.That(salvageTabletSystem.TryDropTask(Tablet(scene), dropped), Is.True);
            Assert.That(Account(scene).Comp.Tasks.Any(task => task.Task == dropped), Is.False, "A dropped task must be replaced by a different one.");
            Assert.That(Account(scene).Comp.Tasks, Has.Count.EqualTo(Tablet(scene).Comp.TaskSlots), "A dropped task must be replaced.");
            Assert.That(salvageTabletSystem.TryDropTask(Tablet(scene), AnyOtherTask()), Is.False, "A second drop must wait for the cooldown.");
        });

        await Pair.RunTicksSync(TicksFor(6f));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryDropTask(Tablet(scene), AnyOtherTask()), Is.True, "The cooldown must end.");
        });
    }

    /// <summary>
    ///     With every task on offer already dealt there is nothing different to deal in its place. The drop used to deal
    ///         the same task back, so the X looked like it did nothing.
    /// </summary>
    [Test]
    public async Task DroppingWithNothingElseOnOfferEmptiesTheSlotUntilTheCooldownEnds()
    {
        var scene = await SetUpAsync(SalvageId, tablet: _allDealtTablet);
        var dealt = 0;

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            Assert.That(salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid), Is.True);
            dealt = Account(scene).Comp.Tasks.Count;
            Assert.That(dealt, Is.LessThan(Tablet(scene).Comp.TaskSlots), "precondition: every task on offer is dealt");

            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _secondTaskId), Is.True);
            salvageTabletSystem.Advance<KsSalvageCorpseObjective>(new Entity<KsMinerAccountComponent?>(scene.CardUid, Account(scene).Comp), _ => true, amount: 5);

            Assert.That(salvageTabletSystem.TryDropTask(Tablet(scene), _secondTaskId), Is.True, "A drop must work when nothing else is on offer.");
            Assert.That(Account(scene).Comp.Tasks.Any(task => task.Task == _secondTaskId), Is.False, "A dropped task must be gone.");
            Assert.That(Account(scene).Comp.Tasks, Has.Count.EqualTo(dealt - 1), "Nothing must take the dropped task's place yet.");
        });

        await Pair.RunTicksSync(TicksFor(7f));

        await Server.WaitAssertion(() =>
        {
            Assert.That(Account(scene).Comp.Tasks, Has.Count.EqualTo(dealt), "The slot must be dealt again when the cooldown ends.");
            var redealt = Account(scene).Comp.Tasks.Single(task => task.Task == _secondTaskId);
            Assert.That(redealt.Tracked, Is.False, "The task dealt again must start untracked.");
            Assert.That(redealt.Progress, Is.Zero, "The task dealt again must start from nothing.");
        });
    }

    [Test]
    public async Task OnlySoManyTasksAreTrackedAndOnlyThoseCount()
    {
        var scene = await SetUpAsync(SalvageId);

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            var timing = Server.ResolveDependency<IGameTiming>();
            salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid);
            var account = new Entity<KsMinerAccountComponent?>(scene.CardUid, Account(scene).Comp);

            Assert.That(salvageTabletSystem.Advance<KsSalvageCorpseObjective>(account, _ => true), Is.False, "An untracked task must not count progress.");
            Assert.That(Account(scene).Comp.Tasks.All(task => task.Progress == 0), Is.True);

            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _secondTaskId), Is.True);
            var secondTask = Account(scene).Comp.Tasks.First(task => task.Task == _secondTaskId);
            Assert.That(secondTask.Tracked, Is.True);
            Assert.That(secondTask.EndTime, Is.EqualTo(timing.CurTime + TimeSpan.FromSeconds(5)), "The time must start running when the task is tracked.");
            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _secondTaskId), Is.False, "A tracked task can't be tracked again.");

            Assert.That(salvageTabletSystem.Advance<KsSalvageCorpseObjective>(account, _ => true), Is.True, "A tracked task must count progress.");
            Assert.That(secondTask.Progress, Is.EqualTo(1));

            Assert.That(Tablet(scene).Comp.MaxTrackedTasks, Is.EqualTo(2));
            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _scanTaskId), Is.True);
            var third = Account(scene).Comp.Tasks.First(task => !task.Tracked).Task;
            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), third), Is.False, "No more than two tasks may be tracked at once.");
        });
    }

    [Test]
    public async Task OnlyATrackedTaskRunsOutOfTime()
    {
        var scene = await SetUpAsync(SalvageId);

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid);
            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _scanTaskId), Is.True);
        });

        // The scan task lasts 20 seconds once tracked. The second task would last 5, and is left untracked.
        await Pair.RunTicksSync(TicksFor(22f));

        await Server.WaitAssertion(() =>
        {
            var tasks = Account(scene).Comp.Tasks;
            Assert.That(tasks, Has.Count.EqualTo(Tablet(scene).Comp.TaskSlots), "A failed task must be replaced.");
            Assert.That(tasks.Any(task => task.Tracked), Is.False, "A tracked task that ran out of time must be gone.");
            Assert.That(tasks.Any(task => task.Task == _secondTaskId), Is.True, "An untracked task must not run out of time.");
        });
    }

    [Test]
    public async Task ScanningBodiesFinishesTheTaskAndPays()
    {
        var scene = await SetUpAsync(SalvageId);
        await Server.WaitPost(() =>
        {
            SEntMan.System<KsSalvageTabletSystem>().TryLogin(Tablet(scene), scene.UserUid);
            SEntMan.System<KsSalvageTabletSystem>().TryTrackTask(Tablet(scene), _scanTaskId);
        });

        int Progress() => Account(scene).Comp.Tasks.First(task => task.Task.Id == ScanTask).Progress;

        // Spawned, scanned and removed in one go: a living goliath would maul the scanner within the second.
        await Server.WaitAssertion(() =>
        {
            var livingUid = SEntMan.SpawnEntity(_fauna, scene.Coordinates);
            SEntMan.System<SharedInteractionSystem>().InteractUsing(scene.UserUid, scene.TabletUid, livingUid, scene.Coordinates);
            Assert.That(SEntMan.GetComponent<DoAfterComponent>(scene.UserUid).DoAfters, Is.Empty, "A living creature must not be scanned.");
            SEntMan.DeleteEntity(livingUid);
        });

        var firstBodyUid = await SpawnFaunaAsync(scene, dead: true);
        await ScanAsync(scene, firstBodyUid);
        await Server.WaitAssertion(() => Assert.That(Progress(), Is.EqualTo(1), "A dead creature the task wants must count."));

        await ScanAsync(scene, firstBodyUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Progress(), Is.EqualTo(1), "A body must count once.");
            Assert.That(Account(scene).Comp.Points, Is.Zero);
        });

        var secondBodyUid = await SpawnFaunaAsync(scene, dead: true);
        await ScanAsync(scene, secondBodyUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Account(scene).Comp.Points, Is.EqualTo(ScanTaskPoints), "Finishing the task must pay its mining points.");
            Assert.That(Account(scene).Comp.Reputation, Is.EqualTo(ScanTaskReputation), "Finishing the task must pay its reputation.");
            Assert.That(Account(scene).Comp.Tasks, Has.Count.EqualTo(Tablet(scene).Comp.TaskSlots), "A finished task must be replaced.");
        });
    }

    /// <summary>
    ///     The card's times are absolute, so pausing the card's map must move them on by as long as it was paused:
    ///         a tracked task's end time with them, or a pause would eat into the time a salvager has.
    /// </summary>
    [Test]
    public async Task PausingTheCardMovesItsTimesOn()
    {
        var scene = await SetUpAsync(SalvageId);
        TimeSpan endTimeBefore = default;
        TimeSpan dropTimeBefore = default;
        TimeSpan pausedAt = default;
        EntityUid mapUid = default;

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            Assert.That(salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid), Is.True);
            Assert.That(salvageTabletSystem.TryTrackTask(Tablet(scene), _scanTaskId), Is.True);
            Assert.That(salvageTabletSystem.TryDropTask(Tablet(scene), _secondTaskId), Is.True, "precondition: a drop starts the drop cooldown");

            var account = Account(scene).Comp;
            endTimeBefore = account.Tasks.Single(task => task.Task == _scanTaskId).EndTime!.Value;
            dropTimeBefore = account.NextDropTime;

            mapUid = SEntMan.GetComponent<TransformComponent>(scene.CardUid).MapUid!.Value;
            pausedAt = Server.Timing.CurTime;
            SEntMan.System<SharedMapSystem>().SetPaused(mapUid, true);
        });

        await Pair.RunTicksSync(TicksFor(2f));

        await Server.WaitAssertion(() =>
        {
            var pausedFor = Server.Timing.CurTime - pausedAt;
            SEntMan.System<SharedMapSystem>().SetPaused(mapUid, false);

            var account = Account(scene).Comp;
            Assert.That(account.Tasks.Single(task => task.Task == _scanTaskId).EndTime, Is.EqualTo(endTimeBefore + pausedFor),
                "A tracked task's end time must move on by the pause.");
            Assert.That(account.NextDropTime, Is.EqualTo(dropTimeBefore + pausedFor), "The drop cooldown must move on by the pause.");
        });
    }

    /// <summary>
    ///     A finished task's news goes to whoever holds a tablet logged in with the account, found through the tablet's
    ///         containers each time: the holder follows the tablet from hand to floor to another hand, and is nobody while
    ///         it lies on the floor.
    /// </summary>
    [Test]
    public async Task TheTabletsHolderFollowsTheTablet()
    {
        var scene = await SetUpAsync(SalvageId);

        await Server.WaitAssertion(() =>
        {
            var salvageTabletSystem = SEntMan.System<KsSalvageTabletSystem>();
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(salvageTabletSystem.TryLogin(Tablet(scene), scene.UserUid), Is.True);

            Assert.That(salvageTabletSystem.TryGetHolder(scene.TabletUid, out var holderUid), Is.True);
            Assert.That(holderUid, Is.EqualTo(scene.UserUid), "The salvager holding the tablet must be its holder.");

            Assert.That(handsSystem.TryDrop(scene.UserUid, scene.TabletUid), Is.True, "precondition: the tablet can be dropped");
            Assert.That(salvageTabletSystem.TryGetHolder(scene.TabletUid, out _), Is.False, "A tablet on the floor has no holder.");

            var otherUid = SEntMan.SpawnEntity(Human, scene.Coordinates);
            Assert.That(handsSystem.TryPickupAnyHand(otherUid, scene.TabletUid), Is.True, "precondition: someone else picks the tablet up");
            Assert.That(salvageTabletSystem.TryGetHolder(scene.TabletUid, out holderUid), Is.True);
            Assert.That(holderUid, Is.EqualTo(otherUid), "The holder must follow the tablet to whoever has it now.");
        });
    }

    /// <summary>
    ///     A card deleted while tablets are logged in with it must log them out, rather than leave them pointing at a card
    ///         with no account.
    /// </summary>
    [Test]
    public async Task DeletingTheCardLogsItsTabletsOut()
    {
        var scene = await SetUpAsync(SalvageId);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryLogin(Tablet(scene), scene.UserUid), Is.True);
            Assert.That(Tablet(scene).Comp.BoundCard, Is.EqualTo(scene.CardUid), "precondition: the tablet is logged in with the card");

            SEntMan.DeleteEntity(scene.CardUid);

            Assert.That(Tablet(scene).Comp.BoundCard, Is.Null, "A tablet must be logged out when its card's account goes.");
        });
    }
}
