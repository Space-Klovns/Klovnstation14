#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.ComplexShove;
using Content.Shared._KS14.ShoveWeapon;
using Content.Shared.Buckle;
using Content.Shared.Climbing.Components;
using Content.Shared.CombatMode;
using Content.Server.Gravity;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Jittering;
using Content.Shared.Movement.Components;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ComplexShove;

/// <summary>
///     Shoves through the real melee path (<see cref="SharedMeleeWeaponSystem.AttemptDisarmAttack"/>), tgstation style:
///         no stamina damage; a push and a stagger in the open; a knockdown against a wall, a table or another person;
///         a paralysis, once, for someone already down. Held shields must keep doing all of it.
/// </summary>
[TestFixture]
[TestOf(typeof(ComplexShoveSystem))]
[TestOf(typeof(KsShoveWeaponSystem))]
public sealed class KsShoveTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private static readonly EntProtoId Shield = "RiotShield";
    private static readonly EntProtoId EnergyShield = "EnergyShield";
    private static readonly EntProtoId Table = "Table";
    private static readonly EntProtoId GlassTable = "TableGlass";
    private static readonly EntProtoId Chair = "Chair";
    private static readonly EntProtoId Item = "Wrench";
    private static readonly EntProtoId Stagger = "KsStatusEffectStaggered";
    private static readonly EntProtoId RiotArmor = "ClothingOuterArmorRiot";

    private readonly EntProtoId _human = "KsShoveTestHuman";
    private readonly EntProtoId _fumbler = "KsShoveTestFumbler";
    private readonly EntProtoId _wall = "KsShoveTestWall";
    private readonly EntProtoId _immuneVest = "KsShoveTestImmuneVest";
    private readonly EntProtoId _immuneShield = "KsShoveTestImmuneShield";
    private readonly EntProtoId _toggledShield = "KsShoveTestToggledShield";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobHuman
  id: KsShoveTestHuman
  components:
  - type: CombatMode
    canDisarm: true
    disarmFailChance: 0

- type: entity
  parent: MobHuman
  id: KsShoveTestFumbler
  components:
  - type: CombatMode
    canDisarm: true
    disarmFailChance: 1

- type: entity
  parent: ClothingOuterBase
  id: KsShoveTestImmuneVest
  components:
  - type: KsShoveImmune

- type: entity
  parent: BaseItem
  id: KsShoveTestImmuneShield
  components:
  - type: KsShoveImmune
    source: Held

- type: entity
  parent: BaseItem
  id: KsShoveTestToggledShield
  components:
  - type: ItemToggle
    activated: false
  - type: KsShoveImmune
    source: Held
    requiresActivated: true

- type: entity
  id: KsShoveTestWall
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        layer:
        - WallLayer
        mask:
        - FullTileMask
        hard: true
";

    /// <summary>
    ///     The shover stands at x 0.5, the target one tile east, and whatever they are shoved into a tile beyond the
    ///         target.
    /// </summary>
    private async Task<(EntityUid Shover, EntityUid Target, EntityUid? Behind)> SetUp(EntProtoId shoverPrototype,
        EntProtoId? behind = null, EntProtoId? held = null)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid shoverUid = default;
        EntityUid targetUid = default;
        EntityUid? behindUid = null;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x < 5; x++)
            {
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, 0), testMap.Tile.Tile);
            }

            // Weightless mobs can't be knocked down, and a station has gravity.
            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(testMap.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(testMap.Grid.Owner, gravityComponent);

            shoverUid = SEntMan.SpawnEntity(shoverPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            targetUid = SEntMan.SpawnEntity(_human, new EntityCoordinates(testMap.Grid, 1.5f, 0.5f));
            if (behind is { } behindPrototype)
                behindUid = SEntMan.SpawnEntity(behindPrototype, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));

            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(shoverUid, true);
        });

        // Let everything settle into the broadphase before anything casts a ray.
        await Pair.RunTicksSync(5);

        if (held is { } heldPrototype)
            await PickUp(shoverUid, heldPrototype);

        return (shoverUid, targetUid, behindUid);
    }

    /// <summary>
    ///     Shoves with whatever the shover would right-click with: the held item, or their own hands.
    /// </summary>
    private void Shove(EntityUid shoverUid, EntityUid targetUid)
    {
        var meleeSystem = SEntMan.System<SharedMeleeWeaponSystem>();
        Assert.That(meleeSystem.TryGetWeapon(shoverUid, out var weaponUid, out var weapon), "The shover has nothing to shove with.");
        meleeSystem.AttemptDisarmAttack(shoverUid, weaponUid, weapon!, targetUid);
    }

    /// <summary>
    ///     Waits out the attack cooldown of whatever the shover shoves with.
    /// </summary>
    private async Task WaitForNextShove(EntityUid shoverUid)
    {
        var meleeSystem = SEntMan.System<SharedMeleeWeaponSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();
        var seconds = 0f;
        await Server.WaitPost(() =>
        {
            Assert.That(meleeSystem.TryGetWeapon(shoverUid, out var weaponUid, out var weapon));
            seconds = (float)(weapon!.NextAttack - timing.CurTime).TotalSeconds;
        });

        await Pair.RunTicksSync(Math.Max(1, (int)MathF.Ceiling(seconds * (float)timing.TickRate)) + 1);
    }

    /// <summary>
    ///     Puts an item in the active hand, then waits out the attack cooldown that selecting a weapon starts (not for an
    ///         item that isn't a weapon).
    /// </summary>
    private async Task<EntityUid> PickUp(EntityUid holderUid, EntProtoId itemPrototype, bool waitForShove = true)
    {
        EntityUid itemUid = default;
        await Server.WaitAssertion(() =>
        {
            itemUid = SEntMan.SpawnEntity(itemPrototype, SEntMan.GetComponent<TransformComponent>(holderUid).Coordinates);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickup(holderUid, itemUid), $"Could not pick up {itemPrototype}.");
        });

        if (waitForShove)
            await WaitForNextShove(holderUid);

        return itemUid;
    }

    /// <summary>
    ///     Spawns <paramref name="clothingPrototype"/> and wears it as outer clothing.
    /// </summary>
    private void EquipOuter(EntityUid wearerUid, EntProtoId clothingPrototype)
    {
        var clothingUid = SEntMan.SpawnEntity(clothingPrototype, SEntMan.GetComponent<TransformComponent>(wearerUid).Coordinates);
        Assert.That(SEntMan.System<InventorySystem>().TryEquip(wearerUid, clothingUid, "outerClothing", silent: true, force: true));
    }

    /// <summary>
    ///     A shove in the open sends the target out of reach; put them back beside the shover, at rest.
    /// </summary>
    private void PutBackInReach(EntityUid shoverUid, EntityUid targetUid)
    {
        var shoverCoordinates = SEntMan.GetComponent<TransformComponent>(shoverUid).Coordinates;
        SEntMan.System<SharedTransformSystem>().SetCoordinates(targetUid, shoverCoordinates.Offset(new Vector2(1f, 0f)));
        SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(targetUid, Vector2.Zero);
    }

    private float StaminaDamage(EntityUid uid) => SEntMan.GetComponent<StaminaComponent>(uid).StaminaDamage;

    private bool IsKnockedDown(EntityUid uid) => SEntMan.HasComponent<KnockedDownComponent>(uid);

    private bool IsStaggered(EntityUid uid)
    {
        return SEntMan.System<StatusEffectsSystem>().HasStatusEffect(uid, Stagger) &&
               SEntMan.GetComponent<MovementSpeedModifierComponent>(uid).SprintSpeedModifier < 1f;
    }

    /// <summary>
    ///     Seconds left of the target's knockdown.
    /// </summary>
    private double KnockdownLeft(EntityUid uid)
    {
        var timing = Server.ResolveDependency<IGameTiming>();
        return (SEntMan.GetComponent<KnockedDownComponent>(uid).NextUpdate - timing.CurTime).TotalSeconds;
    }

    private double StunLeft(EntityUid uid)
    {
        var timing = Server.ResolveDependency<IGameTiming>();
        Assert.That(SEntMan.System<StatusEffectsSystem>().TryGetTime(uid, SharedStunSystem.StunId, out var time), "They must be paralyzed.");
        return (time.EndEffectTime!.Value - timing.CurTime).TotalSeconds;
    }

    /// <summary>
    ///     A shove in the open pushes the target away and staggers them, with bare hands or a shield, and does no
    ///         stamina damage.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FreeShovePushesAndStaggers(bool withShield)
    {
        var (shoverUid, targetUid, _) = await SetUp(_human, held: withShield ? Shield : (EntProtoId?)null);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);

            Assert.Multiple(() =>
            {
                Assert.That(StaminaDamage(targetUid), Is.Zero, "Shoves must do no stamina damage.");
                var velocity = SEntMan.GetComponent<PhysicsComponent>(targetUid).LinearVelocity;
                Assert.That(velocity.X, Is.GreaterThan(0f), $"The shove must push the target away from the shover, got {velocity}.");
                Assert.That(IsKnockedDown(targetUid), Is.False, "A shove in the open must not knock down.");
                Assert.That(IsStaggered(targetUid), "A shove in the open must stagger.");
            });
        });
    }

    /// <summary>
    ///     A wall takes two shoves: the first only pushes and staggers the target, and the second, while they are
    ///         staggered, knocks them down for the shover's blocked knockdown. With bare hands or a shield.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WallShoveKnocksDown(bool withShield)
    {
        var (shoverUid, targetUid, _) = await SetUp(_human, behind: _wall, held: withShield ? Shield : (EntProtoId?)null);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);

            Assert.Multiple(() =>
            {
                Assert.That(IsKnockedDown(targetUid), Is.False, "The first shove into a wall must not knock down.");
                Assert.That(IsStaggered(targetUid), "The first shove into a wall must stagger.");
                Assert.That(SEntMan.HasComponent<JitteringComponent>(targetUid), "Someone staggered must visibly jitter.");
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(targetUid).LinearVelocity.Length(), Is.GreaterThan(0f),
                    "A shove into a wall must still push.");
            });
        });

        await WaitForNextShove(shoverUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsStaggered(targetUid), "The stagger must outlast the wait between two shoves.");
            Shove(shoverUid, targetUid);

            var shove = SEntMan.GetComponent<ComplexShoveComponent>(shoverUid);
            Assert.Multiple(() =>
            {
                Assert.That(StaminaDamage(targetUid), Is.Zero, "Shoves must do no stamina damage.");
                Assert.That(IsKnockedDown(targetUid), "A shove into a wall must knock down.");
                Assert.That(KnockdownLeft(targetUid), Is.EqualTo(shove.BlockedKnockdownTime.TotalSeconds).Within(0.1),
                    "The knockdown must last the blocked knockdown time.");
                Assert.That(StunLeft(targetUid), Is.EqualTo(shove.BlockedParalyzeTime!.Value.TotalSeconds).Within(0.1),
                    "A shove into a wall must also paralyze, briefly.");
            });

            // Something in every free hand, for the next shove to knock out of them.
            var hands = SEntMan.System<SharedHandsSystem>();
            var coordinates = SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates;
            foreach (var hand in hands.EnumerateHands(targetUid).ToList())
            {
                if (hands.HandIsEmpty(targetUid, hand))
                    Assert.That(hands.TryPickup(targetUid, SEntMan.SpawnEntity(Item, coordinates), hand, checkActionBlocker: false));
            }
        });

        await WaitForNextShove(shoverUid);

        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), Is.False, "The paralysis must be brief.");
            Assert.That(IsKnockedDown(targetUid), "This test needs the target still down.");

            PutBackInReach(shoverUid, targetUid);
            Shove(shoverUid, targetUid);
            Assert.That(hands.EnumerateHeld(targetUid).Any(), Is.False,
                "The third shove into a wall must make them drop everything they hold.");
        });
    }

    /// <summary>
    ///     Someone buckled to a seat is held there: a shove that would send them stumbling off does nothing.
    /// </summary>
    [Test]
    public async Task BuckledTargetIsUnmoved()
    {
        var (shoverUid, targetUid, _) = await SetUp(_human);
        var startPosition = Vector2.Zero;

        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates;
            var chairUid = SEntMan.SpawnEntity(Chair, coordinates);
            Assert.That(SEntMan.System<SharedBuckleSystem>().TryBuckle(targetUid, null, chairUid, popup: false),
                "The target must be buckled for this to show anything.");
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            startPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(targetUid);
            Shove(shoverUid, targetUid);
            Assert.That(IsStaggered(targetUid), Is.False, "A shove must not stagger someone buckled.");
        });

        await Pair.RunTicksSync(15);

        await Server.WaitAssertion(() =>
        {
            var moved = (SEntMan.System<SharedTransformSystem>().GetWorldPosition(targetUid) - startPosition).Length();
            Assert.Multiple(() =>
            {
                Assert.That(moved, Is.LessThan(0.01f), "A shove must not move someone buckled.");
                Assert.That(SEntMan.System<SharedBuckleSystem>().IsBuckled(targetUid), "A shove must leave them buckled.");
                Assert.That(IsKnockedDown(targetUid), Is.False, "A shove must not knock down someone buckled.");
            });
        });
    }

    /// <summary>
    ///     A shove into a table puts the target on it and knocks them down.
    /// </summary>
    [Test]
    public async Task TableShovePutsOnTable()
    {
        var (shoverUid, targetUid, tableUid) = await SetUp(_human, behind: Table);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);

            var obstacle = SEntMan.GetComponent<KsShoveObstacleComponent>(tableUid!.Value);
            Assert.Multiple(() =>
            {
                Assert.That(IsKnockedDown(targetUid), "A shove into a table must knock down.");
                Assert.That(KnockdownLeft(targetUid), Is.EqualTo(obstacle.KnockdownTime.TotalSeconds).Within(0.1));
                Assert.That(StunLeft(targetUid), Is.EqualTo(obstacle.ParalyzeTime!.Value.TotalSeconds).Within(0.1),
                    "A shove into a table must also paralyze, briefly.");
                Assert.That(SEntMan.GetComponent<ClimbingComponent>(targetUid).IsClimbing,
                    "A shove into a table must put the target onto it.");
                Assert.That(IsStaggered(targetUid), Is.False, "Knocking someone over must replace the stagger.");
            });
        });
    }

    /// <summary>
    ///     Slammed through a glass table, the target is stunned for the table's short stun, and stays knocked down
    ///         for the shove's own knockdown after it has passed.
    /// </summary>
    [Test]
    public async Task GlassTableSlamStunsBriefly()
    {
        var (shoverUid, targetUid, tableUid) = await SetUp(_human, behind: GlassTable);
        var stunSeconds = 0f;
        var knockdownSeconds = 0d;

        await Server.WaitAssertion(() =>
        {
            stunSeconds = SEntMan.GetComponent<GlassTableComponent>(tableUid!.Value).KsPlacedStunTime;
            knockdownSeconds = SEntMan.GetComponent<KsShoveObstacleComponent>(tableUid.Value).KnockdownTime.TotalSeconds;
            Assert.That(knockdownSeconds, Is.GreaterThan(stunSeconds + 1), "This test needs the knockdown to outlast the stun.");

            Shove(shoverUid, targetUid);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), "A slam through a glass table must stun.");
        });

        var timing = Server.ResolveDependency<IGameTiming>();
        await Pair.RunTicksSync((int)MathF.Ceiling((stunSeconds + 0.5f) * (float)timing.TickRate));

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), Is.False, "The stun must be over after the table's stun time.");
                Assert.That(IsKnockedDown(targetUid), "The shove's knockdown must outlast the stun.");
            });
        });
    }

    /// <summary>
    ///     Someone lying where a shove put them can be shoved on, onto the next table: a second glass table shatters
    ///         under them as the first did, and an ordinary one takes them from the one they lie on.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task DownedTargetIsShovedOntoTheNextTable(bool glass)
    {
        var tablePrototype = glass ? GlassTable : Table;
        var (shoverUid, targetUid, firstTableUid) = await SetUp(_human, behind: tablePrototype);
        EntityUid secondTableUid = default;

        await Server.WaitAssertion(() =>
        {
            var firstCoordinates = SEntMan.GetComponent<TransformComponent>(firstTableUid!.Value).Coordinates;
            secondTableUid = SEntMan.SpawnEntity(tablePrototype, firstCoordinates.Offset(new Vector2(1f, 0f)));
        });

        await Pair.RunTicksSync(5);
        await Server.WaitPost(() => Shove(shoverUid, targetUid));
        await WaitForNextShove(shoverUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(IsKnockedDown(targetUid), "The first shove must put the target down on the first table.");
            Assert.That(SEntMan.Deleted(firstTableUid!.Value), Is.EqualTo(glass),
                glass ? "A glass table must shatter under them." : "An ordinary table must hold them.");
            Assert.That(SEntMan.Deleted(secondTableUid), Is.False, "The second table must not be touched by the first shove.");

            // Step up behind them, as the shover would.
            var targetCoordinates = SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates;
            SEntMan.System<SharedTransformSystem>().SetCoordinates(shoverUid, targetCoordinates.Offset(new Vector2(-1f, 0f)));
        });

        await Pair.RunTicksSync(3);
        await Server.WaitPost(() => Shove(shoverUid, targetUid));
        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            if (glass)
            {
                Assert.That(SEntMan.Deleted(secondTableUid), "The second glass table must shatter under them too.");
                return;
            }

            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var toSecondTable = (transformSystem.GetWorldPosition(targetUid) - transformSystem.GetWorldPosition(secondTableUid)).Length();
            Assert.Multiple(() =>
            {
                Assert.That(toSecondTable, Is.LessThan(0.3f), "The second shove must put them onto the second table.");
                Assert.That(SEntMan.GetComponent<ClimbingComponent>(targetUid).IsClimbing, "They must be on the table, not under it.");
            });
        });
    }

    /// <summary>
    ///     A shove into another person knocks both over, the person behind for less time.
    /// </summary>
    [Test]
    public async Task PersonBehindKnocksBothDown()
    {
        var (shoverUid, targetUid, behindUid) = await SetUp(_human, behind: _human);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);

            var obstacle = SEntMan.GetComponent<KsShoveObstacleComponent>(behindUid!.Value);
            Assert.That(obstacle.CollateralKnockdownTime, Is.Not.Null, "People must be knocked over when shoved into.");
            Assert.Multiple(() =>
            {
                Assert.That(IsKnockedDown(targetUid), "The shoved person must be knocked down.");
                Assert.That(IsKnockedDown(behindUid.Value), "The person shoved into must be knocked down.");
                Assert.That(KnockdownLeft(targetUid), Is.EqualTo(obstacle.KnockdownTime.TotalSeconds).Within(0.1));
                Assert.That(KnockdownLeft(behindUid.Value), Is.EqualTo(obstacle.CollateralKnockdownTime!.Value.TotalSeconds).Within(0.1));
                Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), Is.False, "A shove into a person must not paralyze.");
                Assert.That(SEntMan.HasComponent<StunnedComponent>(behindUid.Value), Is.False, "A shove into a person must not paralyze them.");
            });
        });
    }

    /// <summary>
    ///     A body on the floor isn't something to be shoved into: the shove carries over it as over open floor.
    /// </summary>
    [Test]
    public async Task CorpseBehindIsShovedOver()
    {
        var (shoverUid, targetUid, corpseUid) = await SetUp(_human, behind: _human);

        await Server.WaitAssertion(() =>
        {
            // Real damage, as forcing the state alone would be undone by the damage thresholds.
            var damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 300 } };
            SEntMan.System<DamageableSystem>().ChangeDamage(corpseUid!.Value, damage, ignoreResistances: true);
            Assert.That(SEntMan.System<MobStateSystem>().IsDead(corpseUid.Value), "This test needs a corpse.");
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);

            Assert.Multiple(() =>
            {
                Assert.That(IsKnockedDown(targetUid), Is.False, "A corpse behind must not knock the target over.");
                Assert.That(IsStaggered(targetUid), "A shove over a corpse must push and stagger as in the open.");
                Assert.That(IsKnockedDown(corpseUid!.Value), Is.False, "A corpse must not be knocked about by the shove.");
            });
        });
    }

    /// <summary>
    ///     Shoving someone already down paralyzes them. Shoving them again, while paralyzed or after, until they stand
    ///         up, neither paralyzes them again nor extends it.
    /// </summary>
    [Test]
    public async Task DownedTargetIsParalyzedOnce()
    {
        var (shoverUid, targetUid, _) = await SetUp(_human);
        var timing = Server.ResolveDependency<IGameTiming>();
        TimeSpan? firstEnd = null;

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(targetUid, TimeSpan.FromSeconds(30), drop: false));
            Shove(shoverUid, targetUid);

            var shove = SEntMan.GetComponent<ComplexShoveComponent>(shoverUid);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), "Shoving someone down must paralyze them.");
            Assert.That(SEntMan.HasComponent<KsShoveParalyzedComponent>(targetUid));
            Assert.That(SEntMan.System<StatusEffectsSystem>().TryGetTime(targetUid, SharedStunSystem.StunId, out var time));
            firstEnd = time.EndEffectTime;
            Assert.That(firstEnd!.Value - timing.CurTime, Is.EqualTo(shove.ChainParalyzeTime).Within(TimeSpan.FromSeconds(0.1)));
        });

        await WaitForNextShove(shoverUid);

        await Server.WaitAssertion(() =>
        {
            PutBackInReach(shoverUid, targetUid);
            Shove(shoverUid, targetUid);
            Assert.That(SEntMan.System<StatusEffectsSystem>().TryGetTime(targetUid, SharedStunSystem.StunId, out var time));
            Assert.That(time.EndEffectTime, Is.EqualTo(firstEnd), "A second shove must not extend the paralysis.");
        });

        // Once the paralysis is over but they are still down, it still can't be renewed.
        var stunTicks = (int)Math.Ceiling(3.2 * timing.TickRate);
        await Pair.RunTicksSync(stunTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), Is.False, "The paralysis must have worn off.");
            Assert.That(IsKnockedDown(targetUid), "This test needs the target still down.");
            PutBackInReach(shoverUid, targetUid);
            Shove(shoverUid, targetUid);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), Is.False,
                "Someone paralyzed by a shove can't be paralyzed again before standing up.");
        });
    }

    /// <summary>
    ///     Someone down is kicked over by the first shove. The next makes them drop everything they hold, but only
    ///         against a wall; after that they are only pushed. None of it staggers them, and none of it repeats before
    ///         they stand up.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task DownedTargetIsKickedThenDisarmedOnceAgainstAWall(bool againstWall)
    {
        var (shoverUid, targetUid, _) = await SetUp(_human, behind: againstWall ? _wall : (EntProtoId?)null);
        var items = new List<EntityUid>();

        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var coordinates = SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates;
            foreach (var hand in hands.EnumerateHands(targetUid).ToList())
            {
                var itemUid = SEntMan.SpawnEntity(Item, coordinates);
                Assert.That(hands.TryPickup(targetUid, itemUid, hand));
                items.Add(itemUid);
            }

            Assert.That(items, Has.Count.GreaterThan(1), "This test needs the target holding something in every hand.");
            Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(targetUid, TimeSpan.FromSeconds(30), drop: false));

            Shove(shoverUid, targetUid);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), "The first shove must kick them over.");
            Assert.That(items.All(item => hands.IsHolding(targetUid, item)), "The kick itself must not disarm.");
            Assert.That(IsStaggered(targetUid), Is.False, "Someone down must not be staggered.");
        });

        await WaitForNextShove(shoverUid);

        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            PutBackInReach(shoverUid, targetUid);
            Shove(shoverUid, targetUid);
            Assert.That(IsStaggered(targetUid), Is.False, "Someone down must not be staggered.");

            if (!againstWall)
            {
                Assert.That(items.All(item => hands.IsHolding(targetUid, item)),
                    "Only a shove against a wall can knock things out of their hands.");
                return;
            }

            Assert.That(items.Any(item => hands.IsHolding(targetUid, item)), Is.False,
                "The shove after the kick, against a wall, must make them drop everything they hold.");

            // Pick one back up: the disarm must not happen twice.
            Assert.That(hands.TryPickup(targetUid, items[0], checkActionBlocker: false));
        });

        if (!againstWall)
            return;

        await WaitForNextShove(shoverUid);

        await Server.WaitAssertion(() =>
        {
            PutBackInReach(shoverUid, targetUid);
            Shove(shoverUid, targetUid);
            Assert.That(SEntMan.System<SharedHandsSystem>().IsHolding(targetUid, items[0]),
                "Only one shove disarms them before they stand up.");
            Assert.That(IsStaggered(targetUid), Is.False, "Someone down must not be staggered.");
        });
    }

    /// <summary>
    ///     Someone in stamina crit is only pushed: not kicked, not disarmed, not knocked into the wall behind them.
    /// </summary>
    [Test]
    public async Task StaminaCritTargetIsOnlyPushed()
    {
        var (shoverUid, targetUid, _) = await SetUp(_human, behind: _wall);
        EntityUid itemUid = default;

        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            itemUid = SEntMan.SpawnEntity(Item, SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates);
            Assert.That(hands.TryPickup(targetUid, itemUid));

            var stamina = SEntMan.GetComponent<StaminaComponent>(targetUid);
            SEntMan.System<SharedStaminaSystem>().TakeStaminaDamage(targetUid, stamina.CritThreshold * 2, stamina);
            Assert.That(stamina.Critical, "This test needs the target in stamina crit.");
            // Whatever stamina crit does to their hands isn't the shove's doing.
            if (!hands.IsHolding(targetUid, itemUid))
                Assert.That(hands.TryPickup(targetUid, itemUid, checkActionBlocker: false));
        });

        for (var i = 0; i < 2; i++)
        {
            await WaitForNextShove(shoverUid);
            await Server.WaitAssertion(() =>
            {
                PutBackInReach(shoverUid, targetUid);
                Shove(shoverUid, targetUid);
                Assert.That(SEntMan.HasComponent<KsShoveParalyzedComponent>(targetUid), Is.False,
                    "Someone in stamina crit must not be kicked over.");
                Assert.That(SEntMan.System<SharedHandsSystem>().IsHolding(targetUid, itemUid),
                    "Someone in stamina crit must not be disarmed by a shove.");
            });
        }
    }

    /// <summary>
    ///     A shover whose shoves always fail lands every one with a shield.
    /// </summary>
    [Test]
    public async Task ShieldShoveNeverMisses()
    {
        var (shoverUid, targetUid, _) = await SetUp(_fumbler);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);
            Assert.That(IsStaggered(targetUid), Is.False, "The fumbler's bare-handed shove must fail.");
        });

        await PickUp(shoverUid, Shield);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);
            Assert.That(IsStaggered(targetUid), "A shield shove must never miss.");
        });
    }

    /// <summary>
    ///     An energy shield that is off doesn't shove at all, and shoves once it is on.
    /// </summary>
    [Test]
    public async Task EnergyShieldShovesOnlyWhileOn()
    {
        var (shoverUid, targetUid, _) = await SetUp(_human);
        var energyShieldUid = await PickUp(shoverUid, EnergyShield);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ItemToggleSystem>().IsActivated(energyShieldUid), Is.False, "The energy shield must start off.");

            Shove(shoverUid, targetUid);
            Assert.That(IsStaggered(targetUid), Is.False, "An energy shield that is off must not shove.");

            Assert.That(SEntMan.System<ItemToggleSystem>().TryActivate(energyShieldUid, shoverUid));
        });

        await WaitForNextShove(shoverUid);

        await Server.WaitAssertion(() =>
        {
            Shove(shoverUid, targetUid);
            Assert.That(IsStaggered(targetUid), "An energy shield that is on must shove.");
        });
    }

    /// <summary>
    ///     Shoving again refreshes the stagger instead of adding to it, so it can't be stacked into a permanent slowdown.
    /// </summary>
    [Test]
    public async Task StaggerRefreshesInsteadOfStacking()
    {
        var (shoverUid, targetUid, _) = await SetUp(_human);
        var timing = Server.ResolveDependency<IGameTiming>();
        var shieldUid = await PickUp(shoverUid, Shield);
        var shoves = 0;

        await Server.WaitPost(() =>
        {
            var shoveWeapon = SEntMan.GetComponent<KsShoveWeaponComponent>(shieldUid);
            var weapon = SEntMan.GetComponent<MeleeWeaponComponent>(shieldUid);
            // Enough shoves inside one stagger that, stacked, they would outlast it several times over.
            shoves = (int)MathF.Ceiling((float)shoveWeapon.StaggerDuration.TotalSeconds * weapon.AttackRate) + 2;
        });

        for (var i = 0; i < shoves; i++)
        {
            await Server.WaitAssertion(() =>
            {
                PutBackInReach(shoverUid, targetUid);
                Shove(shoverUid, targetUid);
                Assert.That(IsStaggered(targetUid), $"Shield shove {i + 1} must land.");
            });
            await WaitForNextShove(shoverUid);
        }

        await Server.WaitAssertion(() =>
        {
            var shoveWeapon = SEntMan.GetComponent<KsShoveWeaponComponent>(shieldUid);
            Assert.That(SEntMan.System<StatusEffectsSystem>().TryGetTime(targetUid, shoveWeapon.StaggerEffect, out var time),
                "The target must be staggered.");
            Assert.That(time.EndEffectTime, Is.Not.Null);
            Assert.That(time.EndEffectTime!.Value - timing.CurTime, Is.LessThanOrEqualTo(shoveWeapon.StaggerDuration),
                $"{shoves} shoves must not stagger for longer than one.");
        });
    }

    /// <summary>
    ///     Someone wearing riot armour, or holding a riot shield, isn't moved by a shove, even into a wall.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task ShoveImmuneTargetDoesNotBudge(bool wearsArmor)
    {
        var (shoverUid, targetUid, _) = await SetUp(_human, behind: _wall);

        if (wearsArmor)
        {
            await Server.WaitAssertion(() =>
            {
                EquipOuter(targetUid, RiotArmor);
            });
        }
        else
        {
            await PickUp(targetUid, Shield);
        }

        for (var shove = 0; shove < 2; shove++)
        {
            await Server.WaitAssertion(() =>
            {
                PutBackInReach(shoverUid, targetUid);
                Shove(shoverUid, targetUid);

                Assert.Multiple(() =>
                {
                    Assert.That(SEntMan.GetComponent<PhysicsComponent>(targetUid).LinearVelocity, Is.EqualTo(Vector2.Zero), "pushed");
                    Assert.That(IsStaggered(targetUid), Is.False, "staggered");
                    Assert.That(IsKnockedDown(targetUid), Is.False, "knocked down against the wall");
                });
            });
            await WaitForNextShove(shoverUid);
        }
    }

    /// <summary>
    ///     Immunity is for staying on your feet: someone down in shove immune clothing is kicked over like anyone else.
    /// </summary>
    [Test]
    public async Task DownedShoveImmuneTargetIsStillKicked()
    {
        var (shoverUid, targetUid, _) = await SetUp(_human);

        await Server.WaitAssertion(() =>
        {
            EquipOuter(targetUid, _immuneVest);
            Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(targetUid, TimeSpan.FromSeconds(30), drop: false));

            Shove(shoverUid, targetUid);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(targetUid), "A shove must kick over someone down, immune or not.");
        });
    }

    /// <summary>
    ///     An energy shield in hand stops shoves only while it's on.
    /// </summary>
    [Test]
    public async Task HeldEnergyShieldStopsShovesOnlyWhileOn()
    {
        var (shoverUid, targetUid, _) = await SetUp(_human);
        var energyShieldUid = await PickUp(targetUid, _toggledShield, waitForShove: false);

        await Server.WaitAssertion(() =>
        {
            var immune = SEntMan.System<KsShoveImmuneSystem>();
            Assert.That(immune.IsShoveImmune(targetUid), Is.False, "A switched-off energy shield stopped a shove.");
            Assert.That(SEntMan.System<ItemToggleSystem>().TryActivate(energyShieldUid, targetUid));
            Assert.That(immune.IsShoveImmune(targetUid), Is.True, "A switched-on energy shield didn't stop a shove.");
        });
    }

    /// <summary>
    ///     Clothing protects worn, not carried: held in a hand, it does nothing.
    /// </summary>
    [Test]
    public async Task WornOnlyItemHeldInHandDoesNotProtect()
    {
        var (_, targetUid, _) = await SetUp(_human);

        await Server.WaitAssertion(() =>
        {
            var armor = SEntMan.SpawnEntity(_immuneVest, SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickup(targetUid, armor), "Could not pick up the armour.");
            Assert.That(SEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(targetUid), Is.False,
                "A worn-only item carried in a hand stopped a shove.");
        });
    }

    /// <summary>
    ///     A shield in hand protects someone with no inventory at all.
    /// </summary>
    [Test]
    public async Task ShieldHeldByAMobWithoutAnInventoryProtects()
    {
        var (_, targetUid, _) = await SetUp(_human);
        await Server.WaitPost(() => SEntMan.RemoveComponent<InventoryComponent>(targetUid));
        await PickUp(targetUid, _immuneShield, waitForShove: false);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsShoveImmuneSystem>().IsShoveImmune(targetUid),
                "A shield held by someone with hands but no inventory didn't stop a shove."));
    }
}
