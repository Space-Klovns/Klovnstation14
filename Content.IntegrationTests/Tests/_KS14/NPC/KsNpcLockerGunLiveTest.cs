#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Squad;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A live operative with no gun, a hostile in sight and a shut armoury locker with a loaded gun in it a few tiles
///         away: it walks to the locker, opens it and ends up holding the gun, if it believes it has the access the locker
///         asks for. Without that belief it leaves the locker shut.
/// </summary>
[TestFixture]
public sealed class KsNpcLockerGunLiveTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // A string: the operatives are in the private submodule, which the linter may lack.
    private const string Spawner = "KsRandomHumanoidSpawnerOperativeRedacted";

    /// <summary>
    ///     30s.
    /// </summary>
    private const int MaxTicks = 900;

    [Test]
    public async Task TestFetchesAGunFromAnArmouryLocker([Values] bool hasAccess)
    {
        if (!Server.ProtoMan.HasIndex<EntityPrototype>(Spawner))
            Assert.Ignore("the operative HTN is in the private _KsModule submodule, which is not present");

        var entManager = Server.EntMan;
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var handsSystem = entManager.System<SharedHandsSystem>();
        var containerSystem = entManager.System<SharedContainerSystem>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default, hostileUid = default, lockerUid = default, gunUid = default, npcUid = default;

        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-12, -8), new Vector2i(12, 8)).Owner;
            GiveGravity(entManager, gridUid);
            SpawnAt(entManager, Spawner, gridUid, -9, 0);
            hostileUid = SpawnAt(entManager, SyndicateMob, gridUid, 7, 0);
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid);
        });

        await Pair.RunTicksSync(150); // the spawner makes the operative; the navmesh builds

        await Server.WaitPost(() =>
        {
            var enumerator = entManager.EntityQueryEnumerator<NpcSquadMemberComponent, TransformComponent>();
            while (enumerator.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapID == map.MapId && uid != hostileUid)
                    npcUid = uid;
            }

            Assert.That(npcUid, Is.Not.EqualTo(default(EntityUid)), "the spawner should have made an operative");
            entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(npcUid);

            // Nothing in its hands or on it that shoots.
            var guns = entManager.AllEntities<GunComponent>().Where(gun => containerSystem.TryGetContainingContainer(gun.Owner, out var c) &&
                (c.Owner == npcUid || containerSystem.IsInSameOrParentContainer(npcUid, gun.Owner))).Select(gun => gun.Owner).ToList();
            foreach (var held in handsSystem.EnumerateHeld(npcUid).ToList())
            {
                if (entManager.HasComponent<GunComponent>(held))
                    guns.Add(held);
            }

            foreach (var gun in guns.Distinct())
                entManager.DeleteEntity(gun);

            // The access it carries - an ID card, the access of the mob itself - is all it is believed to have: only what the
            //      test gives it.
            var accessSystem = entManager.System<SharedAccessSystem>();
            var accessReaderSystem = entManager.System<AccessReaderSystem>();
            foreach (var card in entManager.AllEntities<AccessComponent>().Select(access => access.Owner).Where(uid =>
                         uid != npcUid && containerSystem.IsInSameOrParentContainer(npcUid, uid)).ToList())
                entManager.DeleteEntity(card);

            entManager.EnsureComponent<AccessComponent>(npcUid);
            accessSystem.TrySetTags(npcUid, hasAccess
                ? new[] { new ProtoId<AccessLevelPrototype>("Security") }
                : System.Array.Empty<ProtoId<AccessLevelPrototype>>());
            Assert.That(accessReaderSystem.FindAccessTags(npcUid).Contains("Security"), Is.EqualTo(hasAccess), "it should have the access the test gave it, and no other");

            lockerUid = SpawnAt(entManager, "LockerSecurity", gridUid, -5, 0);
            gunUid = entManager.SpawnEntity("WeaponPistolMk58", entManager.GetComponent<TransformComponent>(lockerUid).Coordinates);
            if (entManager.TryGetComponent<ChamberMagazineAmmoProviderComponent>(gunUid, out var chamberComponent))
                entManager.System<SharedGunSystem>().UseChambered(gunUid, chamberComponent, npcUid);

            var storageSystem = entManager.System<SharedEntityStorageSystem>();
            if (storageSystem.IsOpen(lockerUid))
                storageSystem.CloseStorage(lockerUid);
            Assert.That(storageSystem.Insert(gunUid, lockerUid), "the gun should be in the locker");
            entManager.System<Content.Shared.Lock.LockSystem>().Lock(lockerUid, null);
        });

        var holding = false;
        var opened = false;
        for (var tick = 0; tick < MaxTicks && !holding; tick += 10)
        {
            await Pair.RunTicksSync(10);
            await Server.WaitPost(() =>
            {
                opened |= entManager.GetComponent<EntityStorageComponent>(lockerUid).Open;
                holding = handsSystem.EnumerateHeld(npcUid).Contains(gunUid) ||
                    (containerSystem.TryGetContainingContainer(gunUid, out var c) && c.Owner == npcUid);
            });
        }

        if (hasAccess)
            Assert.That(holding, "it should have opened the locker and taken the gun");
        else
            Assert.Multiple(() =>
            {
                Assert.That(opened, Is.False, "it should not have opened a locker it has no access to");
                Assert.That(holding, Is.False, "and not have the gun");
            });
    }
}
