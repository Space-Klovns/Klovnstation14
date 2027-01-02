#nullable enable
using System.Threading.Tasks;
using Content.Client.Damage;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Humanoid;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     The humvee's battered frame and wrecked wheels come up past its damage threshold whatever kind of damage put it
///         there, as does the tank's battered frame; and a mob's wounds, drawn by the same visualiser by damage group, still come up as before.
/// </summary>
[TestFixture]
[TestOf(typeof(DamageVisualsSystem))]
public sealed class KsCrewVehicleDamageVisualsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Humvee = "KsCrewVehicleHumvee";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Tank = "VehicleTankBody";
    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";
    private static readonly ProtoId<DamageTypePrototype> Shock = "Shock";
    private static readonly ProtoId<DamageTypePrototype> Structural = "Structural";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";
    private static readonly ProtoId<DamageGroupPrototype> Brute = "Brute";

    /// <summary>
    ///     The overlay layer the visualiser puts over a target layer tracking all damage.
    /// </summary>
    private static string OverlayKey(KsCrewVehicleVisualLayers layer) => $"{layer}trackDamage";

    private (bool Visible, string? State) Overlay(EntityUid clientUid, KsCrewVehicleVisualLayers layer)
    {
        var spriteSystem = Client.System<SpriteSystem>();
        var sprite = CComp<SpriteComponent>(clientUid);
        Assert.That(spriteSystem.LayerMapTryGet((clientUid, sprite), OverlayKey(layer), out var index, false), Is.True,
            $"the humvee has a damage overlay over its {layer} layer");
        return (sprite[index].Visible, spriteSystem.LayerGetRsiState((clientUid, sprite), index).Name);
    }

    [Test]
    public async Task DamagedLooksShowForEveryDamageType()
    {
        var map = await Pair.CreateTestMap();
        foreach (var type in new[] { Heat, Shock, Structural, Blunt })
            await AssertDamageShowsAsync(map, type);
    }

    /// <summary>
    ///     A humvee of its own for <paramref name="type"/>, undamaged and then damaged past its last threshold.
    /// </summary>
    private async Task AssertDamageShowsAsync(TestMapData map, ProtoId<DamageTypePrototype> type)
    {
        EntityUid hullUid = default;
        await Server.WaitPost(() => hullUid = SSpawnAtPosition(Humvee, map.GridCoords));
        await Pair.RunTicksSync(10);
        var clientHullUid = ToClientUid(hullUid);

        var enough = FixedPoint2.Zero;
        await Client.WaitAssertion(() =>
        {
            var visuals = CComp<DamageVisualsComponent>(clientHullUid);
            Assert.That(visuals.Valid, Is.True, $"{type}: the humvee's damage visuals are set up");
            enough = visuals.Thresholds[^1] * visuals.Divisor;
            foreach (var layer in new[] { KsCrewVehicleVisualLayers.Hull, KsCrewVehicleVisualLayers.Wheels })
                Assert.That(Overlay(clientHullUid, layer).Visible, Is.False, $"{type}: an undamaged humvee shows no damaged {layer}");
        });

        await Server.WaitPost(() => SEntMan.System<DamageableSystem>().TryChangeDamage(hullUid,
            new DamageSpecifier(SProtoMan.Index(type), enough), ignoreResistances: true));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            foreach (var layer in new[] { KsCrewVehicleVisualLayers.Hull, KsCrewVehicleVisualLayers.Wheels })
            {
                var (visible, state) = Overlay(clientHullUid, layer);
                Assert.That(visible, Is.True, $"{type} damage past the threshold should show the damaged {layer}");
                Assert.That(state, Is.EqualTo($"{layer}_{CComp<DamageVisualsComponent>(clientHullUid).Thresholds[^1]}"),
                    $"{type} damage past the last threshold should show the {layer}'s last state");
            }
        });

        await Server.WaitPost(() => SDeleteNow(hullUid));
    }

    [Test]
    public async Task TankShowsItsBatteredFrame()
    {
        var map = await Pair.CreateTestMap();
        EntityUid tankUid = default;
        await Server.WaitPost(() => tankUid = SSpawnAtPosition(Tank, map.GridCoords));
        await Pair.RunTicksSync(10);
        var clientTankUid = ToClientUid(tankUid);

        var half = FixedPoint2.Zero;
        await Client.WaitAssertion(() =>
        {
            var visuals = CComp<DamageVisualsComponent>(clientTankUid);
            Assert.That(visuals.Valid, Is.True, "the tank's damage visuals are set up");
            half = visuals.Thresholds[^1] * visuals.Divisor / 2;
        });

        for (var hit = 1; hit <= 2; hit++)
        {
            await Server.WaitPost(() => SEntMan.System<DamageableSystem>().TryChangeDamage(tankUid,
                new DamageSpecifier(SProtoMan.Index(Blunt), half), ignoreResistances: true));
            await Pair.RunTicksSync(10);

            await Client.WaitAssertion(() =>
            {
                var spriteSystem = Client.System<SpriteSystem>();
                var sprite = CComp<SpriteComponent>(clientTankUid);
                Assert.That(spriteSystem.LayerMapTryGet((clientTankUid, sprite), "DamageOverlay", out var index, false), Is.True,
                    "the tank has a damage overlay");
                Assert.That(sprite[index].Visible, Is.EqualTo(hit == 2), $"damaged frame after {half * hit} damage");
            });
        }
    }

    /// <summary>
    ///     A mob's wounds, an overlay per damage group over its body layers, come up as they always did.
    /// </summary>
    [Test]
    public async Task MobWoundsStillShow()
    {
        var map = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        await Server.WaitPost(() => mobUid = SSpawnAtPosition(Human, map.GridCoords));
        await Pair.RunTicksSync(10);
        var clientMobUid = ToClientUid(mobUid);

        var enough = FixedPoint2.Zero;
        await Client.WaitPost(() =>
        {
            var visuals = CComp<DamageVisualsComponent>(clientMobUid);
            enough = visuals.Thresholds[1] * visuals.Divisor;
        });

        await Server.WaitPost(() => SEntMan.System<DamageableSystem>().TryChangeDamage(mobUid,
            new DamageSpecifier(SProtoMan.Index(Blunt), enough), ignoreResistances: true));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var spriteSystem = Client.System<SpriteSystem>();
            var sprite = CComp<SpriteComponent>(clientMobUid);
            Assert.That(CComp<DamageVisualsComponent>(clientMobUid).LastThresholdPerGroup[Brute], Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(spriteSystem.LayerMapTryGet((clientMobUid, sprite), $"{HumanoidVisualLayers.Chest}{Brute}", out var index, false), Is.True,
                "the mob has a brute overlay over its chest");
            Assert.That(sprite[index].Visible, Is.True, "the chest shows its bruises");
        });
    }
}
