#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Atmos.Components;
using Content.Shared._KS14.Atmos.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Materials;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Trigger.Components.Triggers;
using Content.Shared.Trigger.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The air grenade compressor makes a spent grenade as good as new, but empty, for steel.
/// </summary>
[TestOf(typeof(SharedGasGrenadeCompressorSystem))]
public sealed class KsGasGrenadeCompressorRearmTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Compressor = "GasGrenadeCompressor";
    private static readonly EntProtoId Grenade = "AirGrenade";

    private EntityUid _grenadeUid;
    private EntityUid _compressorUid;

    /// <summary>
    ///     A grenade in the compressor's slot, set off beforehand if <paramref name="spent"/>.
    /// </summary>
    private async Task SetUp(bool spent, int steel)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var coordinates = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            _grenadeUid = SEntMan.SpawnEntity(Grenade, coordinates);
            _compressorUid = SEntMan.SpawnEntity(Compressor, coordinates);

            if (!spent)
                return;

            // With no gas in it, it is done releasing on the next tick.
            SEntMan.GetComponent<ReleaseGasOnTriggerComponent>(_grenadeUid).Air.Clear();
            SEntMan.System<TriggerSystem>().Trigger(_grenadeUid, key: "timer");
        });
        await Server.WaitRunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ReleaseGasOnTriggerComponent>(_grenadeUid), Is.EqualTo(!spent));
            Assert.That(SEntMan.HasComponent<TimerTriggerComponent>(_grenadeUid), Is.EqualTo(!spent));

            var compressorComponent = SEntMan.GetComponent<GasGrenadeCompressorComponent>(_compressorUid);
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(_compressorUid, compressorComponent.SlotName, _grenadeUid, user: null));
            if (steel > 0)
                Assert.That(SEntMan.System<SharedMaterialStorageSystem>().TryChangeMaterialAmount(_compressorUid, compressorComponent.Material, steel));
        });
    }

    private async Task Rearm()
    {
        await Server.WaitPost(() => SEntMan.EventBus.RaiseLocalEvent(_compressorUid, new GasGrenadeCompressorRearmMessage()));
        await Server.WaitRunTicks(1);
    }

    private int Steel()
        => SEntMan.System<SharedMaterialStorageSystem>()
            .GetMaterialAmount(_compressorUid, SEntMan.GetComponent<GasGrenadeCompressorComponent>(_compressorUid).Material);

    [Test]
    public async Task TestSpentGrenadeIsRearmedEmptyLikeItsPrototype()
    {
        await SetUp(spent: true, steel: 5000);
        await Rearm();

        await Server.WaitAssertion(() =>
        {
            Assert.That(Steel(), Is.LessThan(5000), "It cost no steel.");

            var prototype = SProtoMan.Index(Grenade);
            var factory = SEntMan.ComponentFactory;
            Assert.That(prototype.TryGetComponent<ReleaseGasOnTriggerComponent>(out var prototypeRelease, factory));
            Assert.That(prototype.TryGetComponent<TimerTriggerComponent>(out var prototypeTimer, factory));

            Assert.That(SEntMan.TryGetComponent<ReleaseGasOnTriggerComponent>(_grenadeUid, out var release), "It has no gas to release.");
            Assert.That(SEntMan.TryGetComponent<TimerTriggerComponent>(_grenadeUid, out var timer), "It has no timer.");
            Assert.That(SEntMan.HasComponent<TriggerOnUseComponent>(_grenadeUid), "It can't be primed by hand.");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(release!.Active, Is.False);
                Assert.That(release.Air.TotalMoles, Is.Zero, "It came back with gas in it.");
                Assert.That(release.Air.Volume, Is.EqualTo(prototypeRelease!.Air.Volume));
                Assert.That(release.RemoveFraction, Is.EqualTo(prototypeRelease.RemoveFraction));
                Assert.That(release.KeysIn, Is.EquivalentTo(prototypeRelease.KeysIn));
                Assert.That(prototypeRelease.Air.TotalMoles, Is.GreaterThan(0f), "The prototype's own gas was emptied.");
                Assert.That(timer!.Delay, Is.EqualTo(prototypeTimer!.Delay));
                Assert.That(SEntMan.GetComponent<RemoveComponentsOnTriggerComponent>(_grenadeUid).Triggered, Is.False,
                    "It would not be spent by going off a second time.");
            }
        });

        // It works again, down to being spent by it.
        await Server.WaitPost(() => SEntMan.System<TriggerSystem>().Trigger(_grenadeUid, key: "timer"));
        await Server.WaitRunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<TimerTriggerComponent>(_grenadeUid), Is.False);
            Assert.That(SEntMan.HasComponent<ReleaseGasOnTriggerComponent>(_grenadeUid), Is.False);
        });
    }

    [Test]
    public async Task TestNothingIsRearmedWithoutSteelOrNeed([Values(true, false)] bool spent)
    {
        // A spent grenade without the steel for it, or one that isn't spent.
        var steel = spent ? 0 : 5000;
        await SetUp(spent, steel);
        await Rearm();

        await Server.WaitAssertion(() =>
        {
            Assert.That(Steel(), Is.EqualTo(steel), "Steel was spent on nothing.");
            Assert.That(SEntMan.HasComponent<ReleaseGasOnTriggerComponent>(_grenadeUid), Is.EqualTo(!spent));
        });
    }
}
