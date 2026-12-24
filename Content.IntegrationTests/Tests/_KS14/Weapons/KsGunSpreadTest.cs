#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The spread a gun ends up with held in one hand and in two (<see cref="KsGunSpread"/>).
/// </summary>
[TestOf(typeof(KsGunSpread))]
public sealed class KsGunSpreadTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    /// <summary>
    ///     A wield bonus is a flat number of degrees, often inherited from a much wilder gun: taken off a steadier one it
    ///         made the cone negative, which scatters shots as widely as a positive one.
    /// </summary>
    [Test]
    public async Task EveryGunsSpreadCanExist()
    {
        await Server.WaitAssertion(() =>
        {
            var mapUid = SEntMan.System<SharedMapSystem>().CreateMap(out var mapId);
            var factory = SEntMan.ComponentFactory;
            var gunPrototypes = SProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract &&
                                    prototype.HasComp<GunComponent>(factory) &&
                                    prototype.HasComp<GunWieldBonusComponent>(factory))
                .ToArray();
            Assert.That(gunPrototypes, Is.Not.Empty);

            Assert.Multiple(() =>
            {
                foreach (var prototype in gunPrototypes)
                {
                    var gunUid = SEntMan.SpawnEntity(prototype.ID, new MapCoordinates(0f, 0f, mapId));
                    var oneHanded = GetSpread(gunUid, wielded: false);
                    var wielded = GetSpread(gunUid, wielded: true);

                    foreach (var spread in new[] { oneHanded, wielded })
                    {
                        Assert.That(spread, Is.EqualTo(spread.Clamped()), $"{prototype.ID} has a spread no cone can have");
                    }

                    Assert.That(wielded.Max.Theta, Is.LessThanOrEqualTo(oneHanded.Max.Theta), $"{prototype.ID} is wilder in two hands");
                    SEntMan.DeleteEntity(gunUid);
                }
            });

            SEntMan.DeleteEntity(mapUid);
        });
    }

    /// <summary>
    ///     What the gun system shoots <paramref name="gunUid"/> with, held in one hand or in two.
    /// </summary>
    private KsGunSpread GetSpread(EntityUid gunUid, bool wielded)
    {
        if (SEntMan.TryGetComponent<WieldableComponent>(gunUid, out var wieldableComponent))
            SEntMan.System<SharedWieldableSystem>().KsSetWieldedUnsafe((gunUid, wieldableComponent), wielded);

        SEntMan.System<SharedGunSystem>().RefreshModifiers(gunUid);
        var gunComponent = SEntMan.GetComponent<GunComponent>(gunUid);
        return new KsGunSpread(gunComponent.MinAngleModified,
            gunComponent.MaxAngleModified,
            gunComponent.AngleIncreaseModified,
            gunComponent.AngleDecayModified);
    }
}
