#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Store.Systems;
using Content.Server.Traitor.Uplink.SurplusBundle;
using Content.Shared.FixedPoint;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Content.Shared.Storage.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car crate and its uplink listing: what it sells, and who may buy it.
/// </summary>
[TestFixture]
public sealed class KsClownCarUplinkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId ParentCrate = "CrateSyndicate";
    private static readonly EntProtoId Car = "KsClownCar";
    private static readonly EntProtoId ClownDuffel = "ClothingBackpackDuffelSyndicateCostumeClown";
    private static readonly EntProtoId SurplusCrate = "CrateSyndicateSurplusBundle";
    private static readonly ProtoId<ListingPrototype> Listing = "UplinkKsClownCar";
    private static readonly ProtoId<JobPrototype> Clown = "Clown";
    private static readonly ProtoId<JobPrototype> Passenger = "Passenger";
    private static readonly ProtoId<StoreCategoryPrototype> JobCategory = "UplinkJob";

    [Test]
    public async Task ClownBuyerPassesNonClownFailsAndSurplusCratePasses()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mindSystem = SEntMan.System<SharedMindSystem>();
            var roleSystem = SEntMan.System<SharedRoleSystem>();
            var store = SEntMan.System<StoreSystem>();

            var clownMob = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f)));
            var otherMob = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, new Vector2(1.5f, 0.5f)));
            var clownBuyer = mindSystem.CreateMind(null).Owner;
            mindSystem.TransferTo(clownBuyer, clownMob);
            roleSystem.MindAddJobRole(clownBuyer, jobPrototype: Clown.Id);
            var otherBuyer = mindSystem.CreateMind(null).Owner;
            mindSystem.TransferTo(otherBuyer, otherMob);
            roleSystem.MindAddJobRole(otherBuyer, jobPrototype: Passenger.Id);

            var jobCategories = new HashSet<ProtoId<StoreCategoryPrototype>> { JobCategory };
            Assert.That(HasListing(store, clownBuyer, jobCategories), Is.True,
                "a Clown buyer can see the clown car listing");
            Assert.That(HasListing(store, otherBuyer, jobCategories), Is.False,
                "a non-Clown buyer cannot see the clown car listing");

            Assert.That(SProtoMan.Index(SurplusCrate).TryComp<StoreComponent>(out var surplusStore, SEntMan.ComponentFactory),
                Is.True, "precondition: the surplus crate has an uplink store");
            Assert.That(SProtoMan.Index(SurplusCrate).TryComp<SurplusBundleComponent>(out _, SEntMan.ComponentFactory),
                Is.True, "precondition: the surplus crate is a surplus bundle");
            var surplusBuyer = SEntMan.SpawnEntity(ParentCrate, new EntityCoordinates(map.Grid, new Vector2(2.5f, 0.5f)));
            SEntMan.EnsureComponent<SurplusBundleComponent>(surplusBuyer);
            Assert.That(HasListing(store, surplusBuyer, surplusStore!.Categories), Is.True,
                "surplus crate/inanimate buyer can roll the clown car listing");

            // What the listing sells is a crate with the car in it, and the costume its driver needs.
            var crate = SEntMan.SpawnEntity(SProtoMan.Index(Listing).ProductEntity, new EntityCoordinates(map.Grid, new Vector2(3.5f, 0.5f)));
            var contents = SEntMan.GetComponent<EntityStorageComponent>(crate).Contents.ContainedEntities
                .Select(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID)
                .ToArray();
            Assert.That(contents, Does.Contain(Car.Id), "the crate the listing sells holds no clown car");
            Assert.That(contents, Does.Contain(ClownDuffel.Id), "the crate the listing sells holds no clown costume");
            Assert.That(SProtoMan.Index(Listing).Cost.Values, Has.Some.GreaterThan(FixedPoint2.Zero), "the clown car is free");
        });
    }

    private static bool HasListing(StoreSystem store, EntityUid buyer,
        HashSet<ProtoId<StoreCategoryPrototype>> categories)
    {
        return store.GetAvailableListings(buyer, null, categories).Any(listing => listing.ID == Listing.Id);
    }
}
