using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
/// That unsteady hands spoil a player's aim, for exactly as long as a player's hands hold the gun.
/// </summary>
[TestOf(typeof(KsUnsteadyAimSystem))]
public sealed class KsUnsteadyAimTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const double ExtraMin = 8;
    private const double ExtraMax = 12;
    private const float Increase = 1.5f;
    private const float Decay = 0.5f;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  id: KsTestUnsteadyAimBody
  components:
  - type: Hands
    hands:
      right:
        location: Right
    sortedHands:
    - right
  - type: KsUnsteadyAim
    extraMinAngle: {ExtraMin}
    extraMaxAngle: {ExtraMax}
    increaseMultiplier: {Increase}
    decayMultiplier: {Decay}

- type: entity
  id: KsTestUnsteadyAimGun
  components:
  - type: Item
  - type: Gun
    minAngle: 2
    maxAngle: 20
    angleIncrease: 4
    angleDecay: 10
";

    private readonly EntProtoId _body = "KsTestUnsteadyAimBody";
    private readonly EntProtoId _gun = "KsTestUnsteadyAimGun";
    private static readonly EntProtoId FloodForm = "KsFloodCombat";

    private EntityUid _bodyUid;
    private EntityUid _gunUid;

    private async Task CreateArmedBody(EntProtoId body)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            _bodyUid = SSpawnAtPosition(body, map.GridCoords);
            _gunUid = SSpawnAtPosition(_gun, map.GridCoords);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_bodyUid, _gunUid, checkActionBlocker: false));
        });
    }

    private void Control(bool controlled)
        => Server.PlayerMan.SetAttachedEntity(Pair.Player!, controlled ? _bodyUid : null, out _, force: true);

    private static void AssertSpread(GunComponent gunComponent, bool unsteady, string when)
    {
        var extraMin = unsteady ? ExtraMin : 0;
        var extraMax = unsteady ? ExtraMax : 0;
        var increase = gunComponent.AngleIncrease.Degrees * (unsteady ? Increase : 1f);
        var decay = gunComponent.AngleDecay.Degrees * (unsteady ? Decay : 1f);
        Assert.Multiple(() =>
        {
            Assert.That(gunComponent.MinAngleModified.Degrees, Is.EqualTo(gunComponent.MinAngle.Degrees + extraMin).Within(0.01), $"Least spread {when}.");
            Assert.That(gunComponent.MaxAngleModified.Degrees, Is.EqualTo(gunComponent.MaxAngle.Degrees + extraMax).Within(0.01), $"Most spread {when}.");
            Assert.That(gunComponent.AngleIncreaseModified.Degrees, Is.EqualTo(increase).Within(0.01), $"Build-up {when}.");
            Assert.That(gunComponent.AngleDecayModified.Degrees, Is.EqualTo(decay).Within(0.01), $"Recovery {when}.");
        });
    }

    [Test]
    public async Task OnlyAPlayersHandsAreUnsteady()
    {
        await CreateArmedBody(_body);
        await Server.WaitAssertion(() =>
        {
            var gunComponent = SComp<GunComponent>(_gunUid);
            AssertSpread(gunComponent, false, "in an NPC's hands");
            Control(true);
            AssertSpread(gunComponent, true, "once a player took over");
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
            AssertSpread(CEntMan.GetComponent<GunComponent>(ToClientUid(_gunUid)), true, "on the player's client"));

        await Server.WaitAssertion(() =>
        {
            var gunComponent = SComp<GunComponent>(_gunUid);
            var hands = SEntMan.System<SharedHandsSystem>();
            Assert.That(hands.TryDrop(_bodyUid, _gunUid, checkActionBlocker: false));
            AssertSpread(gunComponent, false, "once dropped");
            Assert.That(hands.TryPickupAnyHand(_bodyUid, _gunUid, checkActionBlocker: false));
            AssertSpread(gunComponent, true, "once picked up again");
            Control(false);
            AssertSpread(gunComponent, false, "once the player left");
            Control(true);
            SEntMan.RemoveComponent<KsUnsteadyAimComponent>(_bodyUid);
            AssertSpread(gunComponent, false, "once the hands steadied");
        });
    }

    [Test]
    public async Task PlayersOfTheFloodShootWorseThanItsPuppets()
    {
        await CreateArmedBody(FloodForm);
        await Server.WaitAssertion(() =>
        {
            var gunComponent = SComp<GunComponent>(_gunUid);
            var autonomous = (gunComponent.MinAngleModified, gunComponent.MaxAngleModified);
            Control(true);
            Assert.That(gunComponent.MinAngleModified.Theta, Is.GreaterThan(autonomous.MinAngleModified.Theta));
            Assert.That(gunComponent.MaxAngleModified.Theta, Is.GreaterThan(autonomous.MaxAngleModified.Theta));
        });
    }
}
