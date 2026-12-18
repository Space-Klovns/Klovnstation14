using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Inventory;
using Content.Shared.Maps;
using Content.Shared.PDA;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Station.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaPlaceholderMapTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };
    private static readonly ProtoId<GameMapPrototype> Map = "KsAvariaSaltern";
    private static readonly ProtoId<JobPrototype> Crew = "KsAvariaCrew";
    private static readonly ProtoId<JobPrototype> Security = "KsAvariaSecurity";
    private static readonly ProtoId<AccessLevelPrototype> SecurityAccess = "Security";
    private static readonly ProtoId<AccessLevelPrototype> ArmoryAccess = "Armory";
    private static readonly ProtoId<AccessLevelPrototype> EngineeringAccess = "Engineering";

    [Test]
    public async Task PlaceholderPreservesMappedSpawnPointsAndAddsNoRelays()
    {
        await Server.WaitAssertion(() =>
        {
            var prototype = SProtoMan.Index(Map);
            Assert.That(prototype.KsPlanet, Is.Null);
            var grids = SEntMan.System<GameTicker>().LoadGameMap(prototype, out _);
            var grid = grids.Single();
            var station = SEntMan.GetComponent<StationMemberComponent>(grid).Station;
            var jobs = SEntMan.GetComponent<StationJobsComponent>(station);
            Assert.That(jobs.SetupAvailableJobs.Keys.Select(id => id.ToString()), Does.Contain("KsAvariaCrew"));
            Assert.That(jobs.SetupAvailableJobs.Keys.Select(id => id.ToString()), Does.Contain("KsAvariaSecurity"));

            var crewSpawns = 0;
            var securitySpawns = 0;
            var query = SEntMan.AllEntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
            while (query.MoveNext(out _, out var spawn, out var transform))
            {
                if (transform.GridUid != grid || spawn.SpawnType != SpawnPointType.Job)
                    continue;
                if (spawn.Job == "Passenger")
                    crewSpawns++;
                if (spawn.Job == "SecurityOfficer")
                    securitySpawns++;
            }
            Assert.That(crewSpawns, Is.GreaterThan(0));
            Assert.That(securitySpawns, Is.GreaterThan(0));
            var relays = SEntMan.AllEntityQueryEnumerator<KsAvariaRelayComponent, TransformComponent>();
            while (relays.MoveNext(out _, out _, out var transform))
                Assert.That(transform.GridUid, Is.Not.EqualTo(grid), "relay placement is manual");
        });
    }

    [Test]
    public async Task RolesReceiveAppropriateIdAccessAndUnarmedSecurityGear()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var spawning = SEntMan.System<StationSpawningSystem>();
            var inventory = SEntMan.System<InventorySystem>();
            var crew = spawning.SpawnPlayerMob(map.GridCoords, Crew, null, null);
            var security = spawning.SpawnPlayerMob(map.GridCoords, Security, null, null);

            AccessComponent GetAccess(EntityUid mob)
            {
                Assert.That(inventory.TryGetSlotEntity(mob, "id", out var pda), Is.True);
                var card = SEntMan.GetComponent<PdaComponent>(pda!.Value).ContainedId;
                Assert.That(card, Is.Not.Null);
                return SEntMan.GetComponent<AccessComponent>(card!.Value);
            }

            var crewAccess = GetAccess(crew);
            var securityAccess = GetAccess(security);
            Assert.That(crewAccess.Tags, Does.Contain(EngineeringAccess));
            Assert.That(crewAccess.Tags, Does.Not.Contain(ArmoryAccess));
            Assert.That(securityAccess.Tags, Does.Contain(SecurityAccess));
            Assert.That(securityAccess.Tags, Does.Contain(ArmoryAccess));
            Assert.That(inventory.TryGetSlotEntity(security, "pocket1", out _), Is.False);
            Assert.That(inventory.TryGetSlotEntity(security, "pocket2", out _), Is.False);
            Assert.That(inventory.TryGetSlotEntity(security, "back", out var backpack), Is.True);
            Assert.That(SEntMan.GetComponent<StorageComponent>(backpack!.Value).Container.ContainedEntities
                .Any(item => SEntMan.HasComponent<GunComponent>(item)), Is.False);
        });
    }
}
