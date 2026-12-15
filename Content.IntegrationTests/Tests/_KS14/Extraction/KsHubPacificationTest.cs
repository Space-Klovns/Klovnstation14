#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Hub;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Mobs on a hub's map are pacified and lose only their own pacifism on leaving; a successful extraction heals the
///         mob, and no other return does.
/// </summary>
[TestFixture]
public sealed class KsHubPacificationTest : GameTest
{
    private readonly EntProtoId _mob = "MobHuman";
    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";

    private async Task<(EntityUid Hub, EntityCoordinates HubCoords, EntityCoordinates RaidCoords)> SetUpMaps()
    {
        var hubMap = await Pair.CreateTestMap();
        var raidMap = await Pair.CreateTestMap();
        await Server.WaitPost(() => SEntMan.AddComponent<KsExtractionHubMapComponent>(hubMap.MapUid));
        return (hubMap.MapUid, hubMap.GridCoords, raidMap.GridCoords);
    }

    [Test]
    public async Task HubPacifiesAndLeavingLiftsOnlyOwn()
    {
        var (_, hubCoords, raidCoords) = await SetUpMaps();
        EntityUid mobUid = default, foreignUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnEntity(_mob, hubCoords);
            foreignUid = SEntMan.SpawnEntity(_mob, raidCoords);
            SEntMan.AddComponent<PacifiedComponent>(foreignUid);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<PacifiedComponent>(mobUid), "a mob spawned in the hub is pacified");

            var transformSystem = Server.System<SharedTransformSystem>();
            transformSystem.SetCoordinates(mobUid, raidCoords);
            Assert.That(SEntMan.HasComponent<PacifiedComponent>(mobUid), Is.False, "leaving the hub lifts it");
            Assert.That(SEntMan.HasComponent<KsHubPacifiedComponent>(mobUid), Is.False);

            transformSystem.SetCoordinates(foreignUid, hubCoords);
            transformSystem.SetCoordinates(foreignUid, raidCoords);
            Assert.That(SEntMan.HasComponent<PacifiedComponent>(foreignUid), "a pacifism from elsewhere is kept");

            transformSystem.SetCoordinates(mobUid, hubCoords);
            Assert.That(SEntMan.HasComponent<PacifiedComponent>(mobUid), "returning to the hub pacifies again");
        });
    }

    [Test]
    public async Task ExtractionHealsAndOtherReturnsDoNot()
    {
        var (_, hubCoords, raidCoords) = await SetUpMaps();
        EntityUid mobUid = default;
        await Server.WaitPost(() => mobUid = SEntMan.SpawnEntity(_mob, raidCoords));

        await Server.WaitAssertion(() =>
        {
            var damageableSystem = Server.System<DamageableSystem>();
            damageableSystem.TryChangeDamage(mobUid, new DamageSpecifier { DamageDict = { [BluntDamage] = FixedPoint2.New(5) } }, ignoreResistances: true);
            Assert.That(damageableSystem.GetTotalDamage(mobUid), Is.GreaterThan(FixedPoint2.Zero), "set up: the mob is hurt");

            Assert.That(Server.System<KsRaidTravelSystem>().TryTravel(mobUid, hubCoords));
            Assert.That(damageableSystem.GetTotalDamage(mobUid), Is.GreaterThan(FixedPoint2.Zero), "a plain return does not heal");

            var ev = new KsRaidExtractedEvent(EntityUid.Invalid, mobUid);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
            Assert.That(damageableSystem.GetTotalDamage(mobUid), Is.EqualTo(FixedPoint2.Zero), "an extraction heals");
        });
    }
}
