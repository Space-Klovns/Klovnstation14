#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Interactions;
using Content.Server._KS14.NPC.Storage;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Interactions;
using Content.Server.NPC.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Lock;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Operatives fetch guns from lockers by what they believe of them (<c>KsOperativePickupGunCompound</c>): a locker that
///         advertises weapons, or was seen open, and that the operative believes it can open. Lockers that are welded, that
///         it has no access to, or that give it no reason to think they hold a gun are never walked to.
/// </summary>
public sealed partial class KsOperativeHtnRootTest
{
    private const string LockerGunNearbyGuns = "KsOperativeNearbyGuns";

    public enum LockerCase
    {
        /// <summary>An armoury locker, unlocked.</summary>
        Unlocked,
        /// <summary>An armoury locker, locked, and the operative holds the access it asks for.</summary>
        LockedWithAccess,
        /// <summary>An armoury locker, locked, which asks for access it lacks.</summary>
        LockedWithoutAccess,
        /// <summary>An armoury locker, welded shut.</summary>
        Welded,
        /// <summary>A plain closet, shut: nothing says there is a gun in it.</summary>
        UnmarkedCloset,
        /// <summary>A plain closet, standing open when it looks.</summary>
        OpenCloset,
    }

    private (EntityUid GunUid, EntityUid LockerUid) StageLockerGun(IEntityManager entManager, EntityUid mobUid, EntityUid gridUid, LockerCase lockerCase)
    {
        var storageSystem = entManager.System<SharedEntityStorageSystem>();
        var lockSystem = entManager.System<LockSystem>();
        var accessSystem = entManager.System<SharedAccessSystem>();
        var weldableSystem = entManager.System<WeldableSystem>();

        // What the operative prototypes put on the blackboard for it, which the test mob lacks.
        entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue("InteractRange", 1.5f);
        entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue("VisionRadius", 17.5f);
        entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue("IdleActTime", 1f);
        entManager.GetComponent<HTNComponent>(mobUid).Blackboard.SetValue("HoldTime", 6f);

        // A hand of its own, empty: no gun, and somewhere to put one.
        entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().AddHand(mobUid, "right", Content.Shared.Hands.Components.HandLocation.Right);

        var armoury = lockerCase is not (LockerCase.UnmarkedCloset or LockerCase.OpenCloset);
        var lockerUid = SpawnAt(entManager, armoury ? "LockerSecurity" : "ClosetTool", gridUid, 5, 3);
        var gunUid = entManager.SpawnEntity("WeaponPistolMk58", entManager.GetComponent<TransformComponent>(lockerUid).Coordinates);

        if (entManager.TryGetComponent<ChamberMagazineAmmoProviderComponent>(gunUid, out var chamberComponent))
            entManager.System<SharedGunSystem>().UseChambered(gunUid, chamberComponent, mobUid);

        if (storageSystem.IsOpen(lockerUid))
            storageSystem.CloseStorage(lockerUid);

        Assert.That(storageSystem.Insert(gunUid, lockerUid), "the gun should be in the locker");

        if (lockerCase == LockerCase.OpenCloset)
            storageSystem.OpenStorage(lockerUid);

        entManager.EnsureComponent<AccessComponent>(mobUid);
        if (lockerCase is LockerCase.LockedWithAccess)
            accessSystem.TrySetTags(mobUid, new[] { new Robust.Shared.Prototypes.ProtoId<Content.Shared.Access.AccessLevelPrototype>("Security") });
        else if (armoury)
            lockSystem.Unlock(lockerUid, null);

        if (lockerCase is LockerCase.LockedWithAccess or LockerCase.LockedWithoutAccess)
            lockSystem.Lock(lockerUid, null);

        if (lockerCase == LockerCase.Welded)
        {
            entManager.EnsureComponent<WeldableComponent>(lockerUid);
            weldableSystem.SetWeldedState(lockerUid, true);
        }

        return (gunUid, lockerUid);
    }

    private async Task<HTNPlan> PlanLockerGun(LockerCase lockerCase)
    {
        var gunUid = default(EntityUid);
        return await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: HandsMob,
            stage: (entManager, mobUid, gridUid) => (gunUid, _) = StageLockerGun(entManager, mobUid, gridUid, lockerCase));
    }

    /// <summary>
    ///     Walks to a locker it believes it can open and holds a gun, and opens it on the way: both for one unlocked and for
    ///         one it holds the access for. The believed-open cases are the controls of the ones below.
    /// </summary>
    [Test]
    public async Task TestFetchesAGunFromALockerItBelievesItCanOpen([Values(LockerCase.Unlocked, LockerCase.LockedWithAccess, LockerCase.OpenCloset)] LockerCase lockerCase)
    {
        var plan = await PlanLockerGun(lockerCase);

        Assert.Multiple(() =>
        {
            Assert.That(plan.Tasks.Any(task => task.Operator is MoveToOperator), $"expected a walk to the locker, got: {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is KsOpenGunStorageOperator), $"expected the locker to be opened, got: {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is InteractWithOperator), $"expected the gun to be taken, got: {Describe(plan)}");
        });
    }

    /// <summary>
    ///     Never walks to a locker it does not believe it can open, or has no reason to think holds a gun.
    /// </summary>
    [Test]
    public async Task TestLeavesALockerItDoesNotBelieveInAlone([Values(LockerCase.LockedWithoutAccess, LockerCase.Welded, LockerCase.UnmarkedCloset)] LockerCase lockerCase)
    {
        var plan = await PlanLockerGun(lockerCase);

        Assert.Multiple(() =>
        {
            Assert.That(plan.Tasks.Any(task => task.Operator is KsOpenGunStorageOperator), Is.False, $"expected no locker to be opened, got: {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is InteractWithOperator), Is.False, $"expected no gun to be taken, got: {Describe(plan)}");
        });
    }

    /// <summary>
    ///     The access it believed in was changed behind its back (the lists the locker was built with still match, the current
    ///         ones do not): it tries, fails, the locker becomes a no-go and is not picked again.
    /// </summary>
    [Test]
    public async Task TestALockerThatFoolsItBecomesANoGo()
    {
        EntityUid gunUid = default, lockerUid = default, mobUid = default;
        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: HandsMob,
            stage: (entManager, stagedMobUid, gridUid) =>
            {
                mobUid = stagedMobUid;
                (gunUid, lockerUid) = StageLockerGun(entManager, mobUid, gridUid, LockerCase.LockedWithAccess);
                var reader = entManager.GetComponent<AccessReaderComponent>(lockerUid);
                // The originals, kept from the first change, still say Security.
                entManager.System<AccessReaderSystem>().TrySetAccesses((lockerUid, reader), new List<HashSet<Robust.Shared.Prototypes.ProtoId<Content.Shared.Access.AccessLevelPrototype>>> { new() { "Armory" } });
            });

        Assert.That(plan.Tasks.Any(task => task.Operator is KsOpenGunStorageOperator), $"it should have believed in the locker, got: {Describe(plan)}");

        var entManager = Pair.Server.EntMan;
        await Pair.Server.WaitAssertion(() =>
        {
            var operatorTask = plan.Tasks.Select(task => task.Operator).OfType<KsOpenGunStorageOperator>().Single();
            var blackboard = entManager.GetComponent<HTNComponent>(mobUid).Blackboard.ShallowClone();
            blackboard.SetValue(NPCBlackboard.Owner, mobUid);
            blackboard.SetValue(operatorTask.TargetKey, gunUid);
            var storageSystem = entManager.System<NpcStorageSystem>();
            var utilitySystem = entManager.System<NPCUtilitySystem>();

            Assert.That(utilitySystem.GetEntities(blackboard, LockerGunNearbyGuns, bestOnly: false).Entities.ContainsKey(gunUid), "picked before it is fooled");
            Assert.That(operatorTask.Update(blackboard, 0f), Is.EqualTo(HTNOperatorStatus.Failed), "the locker should not open for it");
            Assert.That(entManager.GetComponent<EntityStorageComponent>(lockerUid).Open, Is.False);
            Assert.That(storageSystem.IsNoGo(mobUid, lockerUid), "the locker should be a no-go");
            Assert.That(utilitySystem.GetEntities(blackboard, LockerGunNearbyGuns, bestOnly: false).Entities.ContainsKey(gunUid), Is.False, "and not picked again");
        });
    }
}
