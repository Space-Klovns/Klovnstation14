#nullable enable
using System.Numerics;
using Content.Client.Weapons.Melee;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Weapons.Melee;
using Content.Shared.CombatMode;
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
    protected override string PlayerPrototype => "KsFloodCombat";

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
