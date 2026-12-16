#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Store.Conditions;
using Content.Server.Store.Systems;
using Content.Server.Traitor.Uplink;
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
///     The clown car crate and its uplink listing: inherited crate name/description, contents, price, category,
///         clown-only condition, and surplus eligibility.
/// </summary>
[TestFixture]
public sealed class KsClownCarUplinkTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Crate = "CrateKsClownCar";
    private static readonly EntProtoId ParentCrate = "CrateSyndicate";
    private static readonly EntProtoId Car = "KsClownCar";
    private static readonly EntProtoId ClownDuffel = "ClothingBackpackDuffelSyndicateCostumeClown";
    private static readonly EntProtoId SurplusCrate = "CrateSyndicateSurplusBundle";
    private static readonly ProtoId<ListingPrototype> Listing = "UplinkKsClownCar";
    private static readonly ProtoId<JobPrototype> Clown = "Clown";
    private static readonly ProtoId<JobPrototype> Passenger = "Passenger";
    private static readonly ProtoId<StoreCategoryPrototype> JobCategory = "UplinkJob";

    [Test]
    public async Task CrateInheritsSyndicateNameAndContainsCarAndClownDuffel()
    {
        var map = await Pair.CreateTestMap();
        EntityUid crate = default;
        await Server.WaitAssertion(() =>
        {
            var prototype = SProtoMan.Index(Crate);
            var parent = SProtoMan.Index(ParentCrate);
            Assert.That(prototype.SetName, Is.EqualTo(parent.SetName),
                "the crate keeps CrateSyndicate's name with no override");
            Assert.That(prototype.SetDesc, Is.EqualTo(parent.SetDesc),
                "the crate keeps CrateSyndicate's description with no override");
            Assert.That(prototype.Name, Is.EqualTo(parent.Name), "crate name is inherited from CrateSyndicate");
            Assert.That(prototype.Description, Is.EqualTo(parent.Description),
                "crate description is inherited from CrateSyndicate");

            crate = SEntMan.SpawnEntity(Crate, new EntityCoordinates(map.Grid, new Vector2(0.5f, 0.5f)));
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var storage = SEntMan.GetComponent<EntityStorageComponent>(crate);
            var contained = storage.Contents.ContainedEntities
                .Select(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID)
                .ToArray();
            Assert.That(contained, Is.EquivalentTo(new[] { Car.Id, ClownDuffel.Id }),
                "the crate contains the clown car and the clown costume duffel");
        });
    }

    [Test]
    public async Task ListingIsThirtyTelecrystalsJobCategoryClownOnly()
    {
        await Server.WaitAssertion(() =>
        {
            var listing = SProtoMan.Index(Listing);
            Assert.That(listing.ProductEntity, Is.EqualTo(Crate), "the listing sells the clown car crate");
            Assert.That(listing.Cost[UplinkSystem.TelecrystalCurrencyPrototype], Is.EqualTo(FixedPoint2.New(30)),
                "the listing costs 30 telecrystals");
            Assert.That(listing.Categories, Does.Contain(JobCategory), "the listing is in the UplinkJob category");
            Assert.That(listing.Conditions, Is.Not.Null, "the listing has a buyer condition");

            var jobCondition = listing.Conditions!.OfType<BuyerJobCondition>().SingleOrDefault();
            Assert.That(jobCondition, Is.Not.Null, "the listing uses BuyerJobCondition");
            Assert.That(jobCondition!.Whitelist, Is.Not.Null, "the buyer whitelist is set");
            Assert.That(jobCondition.Whitelist!, Is.EquivalentTo(new[] { Clown }),
                "only the Clown job is whitelisted");
            Assert.That(jobCondition.Blacklist, Is.Null, "there is no buyer blacklist excluding surplus");
        });
    }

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
        });
    }

    private static bool HasListing(StoreSystem store, EntityUid buyer,
        HashSet<ProtoId<StoreCategoryPrototype>> categories)
    {
        return store.GetAvailableListings(buyer, null, categories).Any(listing => listing.ID == Listing.Id);
    }
}
