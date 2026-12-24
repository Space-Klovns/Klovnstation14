#nullable enable
using System.Numerics;
using Content.Client.Weapons.Melee;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.ComplexShove;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.CombatMode;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Damage.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// A player's right-click in a Flood body shoves the mob aimed directly at, and swings wide otherwise. These go through
/// the client's decision and to the server, which has to accept either.
/// </summary>
[TestOf(typeof(MeleeWeaponSystem))]
public sealed class KsFloodAltAttackTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsTestFloodCombat";

    private EntityUid SpawnAt(string prototype, Vector2 offset)
        => SEntMan.SpawnAtPosition(prototype, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Offset(offset));

    private async Task EnterCombat()
    {
        await Server.WaitPost(() =>
        {
            var combatModeSystem = SEntMan.System<SharedCombatModeSystem>();
            combatModeSystem.SetInCombatMode(SPlayer, true);
            // A shove that cannot miss.
#pragma warning disable RA0002 // No setter, and the test needs the roll out of the way.
            SEntMan.GetComponent<CombatModeComponent>(SPlayer).BaseDisarmFailChance = 0f;
#pragma warning restore RA0002
            // And one strong enough to move them, however shoves are tuned.
            SEntMan.GetComponent<ComplexShoveComponent>(SPlayer).StandingPushPower = 800f;
        });
        await RunTicks(Server.Timing.TickRate);
    }

    /// <param name="clicked">What is under the cursor.</param>
    /// <param name="aim">Where the cursor is, from the player.</param>
    private async Task AltAttack(EntityUid? clicked, Vector2 aim)
    {
        var netClicked = SEntMan.GetNetEntity(clicked);
        await Client.WaitPost(() =>
        {
            var coordinates = CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Offset(aim);
            CEntMan.System<MeleeWeaponSystem>().KsShoveOrSwing(
                (CPlayer, CEntMan.GetComponent<KsShoveOrSwingComponent>(CPlayer)),
                CEntMan.GetEntity(netClicked),
                coordinates,
                CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer));
        });
        await RunTicks(10);
    }

    private float Damage(EntityUid uid)
        => (float)SEntMan.System<DamageableSystem>().GetTotalDamage(uid);

    private float Distance(EntityUid uid)
        => Vector2.Distance(Transform.GetWorldPosition(SPlayer), Transform.GetWorldPosition(uid));

    [Test]
    public async Task ClickingAPersonShovesThem()
    {
        EntityUid human = default;
        await Server.WaitPost(() => human = SpawnAt("MobHuman", new Vector2(0.8f, 0f)));
        await EnterCombat();

        var damage = 0f;
        var distance = 0f;
        await Server.WaitPost(() => (damage, distance) = (Damage(human), Distance(human)));
        await AltAttack(human, new Vector2(0.8f, 0f));

        await Server.WaitAssertion(() =>
        {
            Assert.That(Distance(human), Is.GreaterThan(distance + 0.1f), "The person was not shoved.");
            // The test map has no air, which hurts too, but far less than a swing.
            Assert.That(Damage(human) - damage, Is.LessThan(5f), "The person was hit.");
        });
    }

    [Test]
    public async Task ClickingElsewhereSwingsWide()
    {
        EntityUid left = default;
        EntityUid right = default;
        // To either side of where the cursor is, so that only an arc reaches them.
        var side = new Vector2(1.2f, 0f);
        var angle = Robust.Shared.Maths.Angle.FromDegrees(27);
        await Server.WaitPost(() =>
        {
            left = SpawnAt("MobHuman", angle.RotateVec(side));
            right = SpawnAt("MobHuman", (-angle).RotateVec(side));
        });
        await EnterCombat();

        var damage = Vector2.Zero;
        await Server.WaitPost(() => damage = new Vector2(Damage(left), Damage(right)));
        await AltAttack(null, side);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(left) - damage.X, Is.GreaterThan(5f), "The swing missed one side.");
            Assert.That(Damage(right) - damage.Y, Is.GreaterThan(5f), "The swing missed the other side.");
        });
    }

    [Test]
    public async Task ClickingAPersonOutOfReachSwings()
    {
        EntityUid far = default;
        EntityUid near = default;
        var side = new Vector2(3f, 0f);
        await Server.WaitPost(() =>
        {
            far = SpawnAt("MobHuman", side);
            near = SpawnAt("MobHuman", Robust.Shared.Maths.Angle.FromDegrees(20).RotateVec(new Vector2(1.2f, 0f)));
        });
        await EnterCombat();

        var damage = 0f;
        await Server.WaitPost(() => damage = Damage(near));
        await AltAttack(far, side);

        await Server.WaitAssertion(
            () => Assert.That(Damage(near) - damage, Is.GreaterThan(5f), "Clicking someone out of reach did not swing."));
    }

    [Test]
    public async Task ClickingAPersonBehindAWindowSwings()
    {
        EntityUid window = default;
        EntityUid human = default;
        var side = new Vector2(1f, 0f);
        await Server.WaitPost(() =>
        {
            // A pane along the edge of the player's tile, facing the person.
            window = SpawnAt("WindowDirectional", Vector2.Zero);
            Transform.SetLocalRotation(window, Robust.Shared.Maths.Angle.FromDegrees(90));
            human = SpawnAt("MobHuman", side);
        });
        await EnterCombat();

        var damage = 0f;
        await Server.WaitPost(() => damage = Damage(window));
        await AltAttack(human, side);

        // A shove would do nothing at all, while a swing lands on the glass.
        await Server.WaitAssertion(
            () => Assert.That(Damage(window), Is.GreaterThan(damage), "Clicking someone behind a window did not swing."));
    }

    /// <remarks>
    /// More kin than a swing may hit stand in the part of the arc that is looked at first.
    /// </remarks>
    [Test]
    public async Task KinDoNotCrowdOthersOutOfASwing()
    {
        EntityUid human = default;
        var side = new Vector2(1.2f, 0f);
        var angle = Robust.Shared.Maths.Angle.FromDegrees(20);
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < SharedMeleeWeaponSystem.MaxTargets; i++)
                SEntMan.System<NPCSystem>().SleepNPC(SpawnAt("KsFloodConstructor", (-angle).RotateVec(side)));

            human = SpawnAt("MobHuman", angle.RotateVec(side));
        });
        await EnterCombat();

        var damage = 0f;
        await Server.WaitPost(() => damage = Damage(human));
        await AltAttack(null, side);

        await Server.WaitAssertion(
            () => Assert.That(Damage(human) - damage, Is.GreaterThan(5f), "The swing missed the only one it could hurt."));
    }

    /// <remarks>
    /// The swing passes over the creature clicked on, which is kin, and reaches whoever else is in its arc.
    /// </remarks>
    [Test]
    public async Task ClickingAFloodCreatureSwings()
    {
        EntityUid form = default;
        EntityUid human = default;
        // To either side of where the cursor is, as above.
        var side = new Vector2(1.2f, 0f);
        var angle = Robust.Shared.Maths.Angle.FromDegrees(27);
        await Server.WaitPost(() =>
        {
            form = SpawnAt("KsFloodConstructor", (-angle).RotateVec(side));
            human = SpawnAt("MobHuman", angle.RotateVec(side));
            // Awake, it would walk out of the arc, or bite the human itself.
            SEntMan.System<NPCSystem>().SleepNPC(form);
        });
        await EnterCombat();

        var damage = Vector2.Zero;
        await Server.WaitPost(() => damage = new Vector2(Damage(form), Damage(human)));
        await AltAttack(form, side);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(human) - damage.Y, Is.GreaterThan(5f), "Clicking a Flood creature did not swing.");
            Assert.That(Damage(form) - damage.X, Is.LessThan(5f), "The swing hurt a Flood creature.");
        });
    }
}

/// <summary>
/// An infector's wide swing latches one of those it passes over, and hurts none of them.
/// </summary>
[TestOf(typeof(KsSharedFloodInfectorSystem))]
public sealed class KsFloodInfectorSwingTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsTestFloodInfector";

    private EntityUid _first;
    private EntityUid _second;

    private static Vector2 Towards(float degrees)
        => Robust.Shared.Maths.Angle.FromDegrees(degrees).RotateVec(new Vector2(1f, 0f));

    private async Task SpawnPairAndSwing(float aimDegrees, bool pacified)
    {
        await Server.WaitPost(() =>
        {
            var origin = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            _first = SEntMan.SpawnAtPosition("MobHuman", origin.Offset(Towards(-12f)));
            _second = SEntMan.SpawnAtPosition("MobHuman", origin.Offset(Towards(12f)));
            if (pacified)
                SEntMan.AddComponent<PacifiedComponent>(SPlayer);

            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
        });
        await RunTicks(Server.Timing.TickRate);

        await Client.WaitPost(() => CEntMan.System<MeleeWeaponSystem>().KsShoveOrSwing(
            (CPlayer, CEntMan.GetComponent<KsShoveOrSwingComponent>(CPlayer)),
            null,
            CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Offset(Towards(aimDegrees) * 1.2f),
            CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer)));
        await RunTicks(10);
    }

    [TestCase(-12f)]
    [TestCase(12f)]
    public async Task ASwingLatchesTheOneAimedAt(float aimDegrees)
    {
        await SpawnPairAndSwing(aimDegrees, pacified: false);

        await Server.WaitAssertion(() => Assert.That(
            SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host,
            Is.EqualTo(aimDegrees < 0f ? _first : _second)));
    }

    [Test]
    public async Task APacifiedInfectorCannotLatchBySwinging()
    {
        await SpawnPairAndSwing(12f, pacified: true);

        await Server.WaitAssertion(
            () => Assert.That(SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host, Is.Null));
    }
}

/// <summary>
/// A carrier's wide swing ruptures it, unless it may attack nobody it passes over.
/// </summary>
[TestOf(typeof(KsSharedFloodCarrierSystem))]
public sealed class KsFloodCarrierSwingTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsTestFloodCarrier";

    [TestCase(false)]
    [TestCase(true)]
    public async Task ASwingRupturesOnlyACarrierThatMayAttack(bool pacified)
    {
        var aim = new Vector2(1.2f, 0f);
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnAtPosition("MobHuman", SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates.Offset(aim));
            if (pacified)
                SEntMan.AddComponent<PacifiedComponent>(SPlayer);

            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
        });
        await RunTicks(Server.Timing.TickRate);

        await Client.WaitPost(() => CEntMan.System<MeleeWeaponSystem>().KsShoveOrSwing(
            (CPlayer, CEntMan.GetComponent<KsShoveOrSwingComponent>(CPlayer)),
            null,
            CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates.Offset(aim),
            CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer)));
        await RunTicks(10);

        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(SPlayer), Is.EqualTo(pacified)));
    }
}
