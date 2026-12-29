#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client.Verbs.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Klovnmed.DismembermentByDamage;
using Content.Shared._KS14.Klovnmed.MeleeDismemberment;
using Content.Shared.Administration.Systems;
using Content.Shared.Body;
using Content.Shared.CombatMode;
using Content.Shared.CombatMode.Pacification;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     A part picked from the dismember verb is hacked at until that part, and no other, comes off.
/// </summary>
[TestOf(typeof(KsMeleeDismembermentSystem))]
public sealed class KsMeleeDismembermentTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestDismemberBlade
  components:
  - type: Item
  - type: Sharp
  - type: MeleeWeapon
    damage:
      types:
        Slash: 10

- type: entity
  id: KsTestDismemberWeakBlade
  parent: KsTestDismemberBlade
  components:
  - type: MeleeWeapon
    damage:
      types:
        Slash: 1

- type: entity
  id: KsTestDismemberFastBlade
  parent: KsTestDismemberBlade
  components:
  - type: MeleeWeapon
    attackRate: 4
    damage:
      types:
        Slash: 10

- type: entity
  id: KsTestDismemberWieldedBlade
  parent: KsTestDismemberBlade
  components:
  - type: Wieldable
  - type: MeleeRequiresWield
";

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly ProtoId<OrganCategoryPrototype> Head = "Head";
    private static readonly ProtoId<DamageTypePrototype> Slash = "Slash";
    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";

    private readonly EntProtoId _blade = "KsTestDismemberBlade";
    private readonly EntProtoId _weakBlade = "KsTestDismemberWeakBlade";
    private readonly EntProtoId _wieldedBlade = "KsTestDismemberWieldedBlade";
    private readonly EntProtoId _fastBlade = "KsTestDismemberFastBlade";

    private EntityUid _userUid;
    private EntityUid _victimUid;
    private EntityUid _weaponUid;

    private async Task SetUpFight(EntProtoId weapon)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            _userUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            _victimUid = SEntMan.SpawnEntity(Human, testMap.GridCoords.Offset(new System.Numerics.Vector2(0.6f, 0f)));
            _weaponUid = SEntMan.SpawnEntity(weapon, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _userUid);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_userUid, _weaponUid), "precondition: the weapon is held");
        });
        await Pair.RunTicksSync(30);
    }

    /// <summary>
    ///     The verbs offered on one side, by asking as the menu does.
    /// </summary>
    private static List<Verb> DismemberVerbs(IEntityManager entityManager, EntityUid userUid, EntityUid victimUid)
    {
        return entityManager.System<SharedVerbSystem>()
            .GetLocalVerbs(victimUid, userUid, typeof(UtilityVerb))
            .Where(verb => verb.Category == VerbCategory.KsDismember)
            .ToList();
    }

    private Dictionary<ProtoId<OrganCategoryPrototype>, Entity<OrganComponent>> Organs(EntityUid uid)
        => SEntMan.GetComponent<BodyComponent>(uid).PresentOrganCategories;

    private ProtoId<OrganCategoryPrototype> CheapestLimb()
    {
        return SEntMan.GetComponent<KsMeleeDismemberableComponent>(_victimUid).Parts
            .Where(pair => !pair.Value.RequiresIncapacitated)
            .MinBy(pair => pair.Value.Threshold).Key;
    }

    private static DamageSpecifier Damage(ProtoId<DamageTypePrototype> type, float amount)
    {
        var damage = new DamageSpecifier();
        damage.DamageDict[type] = FixedPoint2.New(amount);
        return damage;
    }

    [Test]
    public async Task HacksOffTheChosenPartOnly()
    {
        await SetUpFight(_blade);

        ProtoId<OrganCategoryPrototype> category = default;
        var before = 0;
        EntityUid limbUid = default;
        var clientUserUid = Pair.ToClientUid(_userUid);
        var clientVictimUid = Pair.ToClientUid(_victimUid);

        await Client.WaitAssertion(() =>
        {
            var parts = CEntMan.GetComponent<KsMeleeDismemberableComponent>(clientVictimUid).Parts;
            var verbs = DismemberVerbs(CEntMan, clientUserUid, clientVictimUid);
            Assert.That(verbs, Has.Count.EqualTo(parts.Count), "the client offers every part");
            Assert.That(verbs.Select(verb => verb.KsCategoryIconEntity), Is.All.EqualTo(SEntMan.GetNetEntity(_weaponUid)), "the group shows the weapon");
            Assert.That(verbs.Select(verb => verb.TextStyleClass), Is.All.EqualTo(Verb.DefaultTextStyleClass), "their text is plain");
        });

        await Server.WaitAssertion(() =>
        {
            category = CheapestLimb();
            limbUid = Organs(_victimUid)[category].Owner;
            before = Organs(_victimUid).Count;
            Assert.That(SEntMan.System<KsMeleeDismembermentSystem>().TryStartDismembering(_userUid, _victimUid, _weaponUid, category), "it starts");
        });

        var sawPartialDamage = false;
        await RunUntil(() =>
        {
            sawPartialDamage |= SEntMan.System<DamageableSystem>().GetTotalDamage(limbUid) > 0;
            return !Organs(_victimUid).ContainsKey(category);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(sawPartialDamage, "the part came off without being damaged first");
            Assert.That(Organs(_victimUid), Does.Not.ContainKey(category), "the part is still on");
            Assert.That(Organs(_victimUid), Has.Count.EqualTo(before - 1), "something else came off too");
            Assert.That(SEntMan.EntityExists(limbUid), "the part is left on the ground");
            Assert.That(SEntMan.System<DamageableSystem>().GetTotalDamage(limbUid), Is.EqualTo(FixedPoint2.Zero), "a part that came off keeps no damage");
            Assert.That(SEntMan.System<DismembermentByDamageSystem>().GetWeakeningDamage(_victimUid), Is.GreaterThan(0f), "the swings hurt the body too");
            Assert.That(SEntMan.System<SharedCombatModeSystem>().IsInCombatMode(_userUid), Is.False, "it does not take combat mode");
        });

        await Pair.RunTicksSync(30);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<BodyComponent>(clientVictimUid).PresentOrganCategories, Does.Not.ContainKey(category), "the client sees it gone"));
    }

    /// <summary>
    ///     The part takes the same amount less of a beating on a weakened body: one swing does it here.
    /// </summary>
    [Test]
    public async Task AWeakenedBodysPartsComeOffSooner()
    {
        await SetUpFight(_blade);

        ProtoId<OrganCategoryPrototype> category = default;
        await Server.WaitAssertion(() =>
        {
            category = CheapestLimb();
            var part = SEntMan.GetComponent<KsMeleeDismemberableComponent>(_victimUid).Parts[category];
            var byDamageComponent = SEntMan.GetComponent<DismembermentByDamageComponent>(_victimUid);

            // Between the fully weakened threshold and the fresh one, less what recovers during the swing.
            var organUid = Organs(_victimUid)[category].Owner;
            SEntMan.System<DamageableSystem>().ChangeDamage(organUid, Damage(Slash, part.Threshold * (1f + byDamageComponent.Weakening.MinimumMultiplier) / 2f), ignoreResistances: true);

            SEntMan.System<DamageableSystem>().ChangeDamage(_victimUid, Damage(Heat, byDamageComponent.Weakening.End), ignoreResistances: true);
            Assert.That(SEntMan.System<KsMeleeDismembermentSystem>().TryStartDismembering(_userUid, _victimUid, _weaponUid, category), "it starts");
        });

        var swingDelay = SEntMan.GetComponent<KsMeleeDismemberableComponent>(_victimUid).SwingDelay;
        await Pair.RunTicksSync((int)(swingDelay.TotalSeconds * 1.5 * SGameTiming.TickRate));
        await Server.WaitAssertion(() => Assert.That(Organs(_victimUid), Does.Not.ContainKey(category), "one swing should have been enough"));
    }

    /// <summary>
    ///     In the time a weapon attacking once a second swings once, a faster one has swung more often.
    /// </summary>
    [Test]
    public async Task AFastWeaponSwingsFaster()
    {
        await SetUpFight(_fastBlade);

        var hitDamage = 0f;
        await Server.WaitAssertion(() =>
        {
            hitDamage = (float)SEntMan.System<SharedMeleeWeaponSystem>().GetDamage(_weaponUid, _userUid).GetTotal();
            Assert.That(SEntMan.System<KsMeleeDismembermentSystem>().TryStartDismembering(_userUid, _victimUid, _weaponUid, CheapestLimb()), "it starts");
        });

        var swingDelay = SEntMan.GetComponent<KsMeleeDismemberableComponent>(_victimUid).SwingDelay;
        await Pair.RunTicksSync((int)(swingDelay.TotalSeconds * 1.2 * SGameTiming.TickRate));
        await Server.WaitAssertion(() =>
            // The blade's own type only, as the airless test map hurts them too.
            Assert.That((float)SEntMan.System<DamageableSystem>().GetAllDamage(_victimUid).DamageDict[Slash], Is.GreaterThan(hitDamage * 2f), "it swung no faster than a slow weapon"));
    }

    /// <summary>
    ///     A part lying about is hurt by an ordinary attack; one on a body isn't by an attack on the body.
    /// </summary>
    [Test]
    public async Task OnlyALoosePartIsHurtByOrdinaryAttacks()
    {
        await SetUpFight(_blade);
        await Pair.RunTicksSync(2 * SGameTiming.TickRate); // a weapon just picked up isn't ready

        EntityUid attachedUid = default;
        EntityUid looseUid = default;
        await Server.WaitAssertion(() =>
        {
            attachedUid = Organs(_victimUid)[CheapestLimb()].Owner;
            looseUid = SEntMan.SpawnEntity(SEntMan.GetComponent<MetaDataComponent>(attachedUid).EntityPrototype!.ID, SEntMan.GetComponent<TransformComponent>(_victimUid).Coordinates);
            Attack(_victimUid);
        });
        await Pair.RunTicksSync(2 * SGameTiming.TickRate);
        await Server.WaitAssertion(() =>
        {
            Attack(looseUid);
            var damageableSystem = SEntMan.System<DamageableSystem>();
            Assert.That(damageableSystem.GetAllDamage(_victimUid).DamageDict[Slash], Is.GreaterThan(FixedPoint2.Zero), "precondition: the body was hit");
            Assert.That(Organs(_victimUid).Values.All(organ => damageableSystem.GetTotalDamage(organ.Owner) == 0), "hitting a body hurt its parts");
            Assert.That(damageableSystem.GetTotalDamage(looseUid), Is.GreaterThan(FixedPoint2.Zero), "hitting a loose part did nothing to it");
        });

        void Attack(EntityUid targetUid)
        {
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(_userUid, _weaponUid, SEntMan.GetComponent<MeleeWeaponComponent>(_weaponUid), targetUid, ksRequireCombatMode: false), "precondition: it attacks");
        }
    }

    [Test]
    public async Task HeadNeedsTheVictimIncapacitated()
    {
        await SetUpFight(_blade);
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsMeleeDismembermentSystem>();
            Assert.That(DismemberVerbs(SEntMan, _userUid, _victimUid).Count(verb => verb.Disabled), Is.EqualTo(1), "only the head is refused");
            Assert.That(system.TryStartDismembering(_userUid, _victimUid, _weaponUid, Head), Is.False, "someone able to act keeps their head");

            SEntMan.System<MobStateSystem>().ChangeMobState(_victimUid, MobState.Critical);
            Assert.That(DismemberVerbs(SEntMan, _userUid, _victimUid).Any(verb => verb.Disabled), Is.False);
            Assert.That(system.TryStartDismembering(_userUid, _victimUid, _weaponUid, Head), "someone in crit doesn't");
        });
    }

    /// <summary>
    ///     A verb that can't be used is told apart in the menu by its text.
    /// </summary>
    [Test]
    public async Task ADisabledVerbLooksDisabled()
    {
        await Client.WaitAssertion(() =>
        {
            Assert.That(LabelOf(new UtilityVerb { Text = "a", Disabled = true }).Modulate, Is.EqualTo(VerbMenuElement.KsDisabledModulate));
            Assert.That(LabelOf(new UtilityVerb { Text = "a" }).Modulate, Is.EqualTo(Color.White));

            // A sprite view isn't faded by the icon it is in, so it has to be itself.
            var iconUid = CEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            CEntMan.EnsureComponent<SpriteComponent>(iconUid);
            var element = new VerbMenuElement(new UtilityVerb { Text = "a", Disabled = true, IconEntity = CEntMan.GetNetEntity(iconUid) });
            Assert.That(Descendants(element).OfType<SpriteView>().Single(view => view.Entity?.Owner == iconUid).Modulate, Is.EqualTo(VerbMenuElement.KsDisabledModulate));
            CEntMan.DeleteEntity(iconUid);
        });

        IEnumerable<Control> Descendants(Control control)
        {
            return control.Children.SelectMany(child => Descendants(child).Prepend(child));
        }

        RichTextLabel LabelOf(Verb verb)
        {
            return new VerbMenuElement(verb).Children.First().Children.OfType<RichTextLabel>().Single();
        }
    }

    [Test]
    public async Task AWeakWeaponIsNotOffered()
    {
        await SetUpFight(_weakBlade);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DismemberVerbs(SEntMan, _userUid, _victimUid), Is.Empty);
            Assert.That(SEntMan.System<KsMeleeDismembermentSystem>().TryStartDismembering(_userUid, _victimUid, _weaponUid, CheapestLimb()), Is.False);
        });
    }

    /// <summary>
    ///     Picking another part goes on with that one; picking the same one again stops.
    /// </summary>
    [Test]
    public async Task PickingAnotherPartSwitchesToIt()
    {
        await SetUpFight(_blade);
        await Server.WaitAssertion(() =>
        {
            var parts = SEntMan.GetComponent<KsMeleeDismemberableComponent>(_victimUid).Parts
                .Where(pair => !pair.Value.RequiresIncapacitated).Select(pair => pair.Key).ToList();
            var system = SEntMan.System<KsMeleeDismembermentSystem>();

            Assert.That(system.TryStartDismembering(_userUid, _victimUid, _weaponUid, parts[0]), "it starts");
            Assert.That(system.TryStartDismembering(_userUid, _victimUid, _weaponUid, parts[1]), "it switches");
            Assert.That(Running(), Is.EqualTo(new[] { parts[1] }), "only the new part is being hacked at");
            Assert.That(system.TryStartDismembering(_userUid, _victimUid, _weaponUid, parts[1]), Is.False);
            Assert.That(Running(), Is.Empty, "picking the same part again stops");
        });

        ProtoId<OrganCategoryPrototype>[] Running()
        {
            return SEntMan.GetComponent<DoAfterComponent>(_userUid).DoAfters.Values
                .Where(doAfter => !doAfter.Cancelled)
                .Select(doAfter => ((KsMeleeDismemberDoAfterEvent)doAfter.Args.Event).Category)
                .ToArray();
        }
    }

    [Test]
    public async Task AWeaponThatNeedsWieldingIsOfferedOnceWielded()
    {
        await SetUpFight(_wieldedBlade);
        await Server.WaitAssertion(() =>
        {
            Assert.That(DismemberVerbs(SEntMan, _userUid, _victimUid), Is.Empty, "it can't attack yet");
            Assert.That(SEntMan.System<SharedWieldableSystem>().TryWield(_weaponUid, _userUid), "precondition: it is wielded");
            Assert.That(DismemberVerbs(SEntMan, _userUid, _victimUid), Is.Not.Empty);
        });
    }

    /// <summary>
    ///     A pacifist isn't offered it, nor told off for opening the menu.
    /// </summary>
    [Test]
    public async Task APacifistIsLeftAlone()
    {
        await SetUpFight(_blade);
        await Server.WaitAssertion(() =>
        {
            var pacifiedComponent = SEntMan.EnsureComponent<PacifiedComponent>(_userUid);
            Assert.That(DismemberVerbs(SEntMan, _userUid, _victimUid), Is.Empty);
            Assert.That(pacifiedComponent.NextPopupTime, Is.Null, "a popup was shown for only asking");
        });
    }

    [Test]
    public async Task RejuvenatingABodyHealsItsParts()
    {
        await SetUpFight(_blade);
        await Server.WaitAssertion(() =>
        {
            var organUid = Organs(_victimUid)[CheapestLimb()].Owner;
            var damageableSystem = SEntMan.System<DamageableSystem>();
            damageableSystem.ChangeDamage(organUid, Damage(Slash, 10f), ignoreResistances: true);
            Assert.That(damageableSystem.GetTotalDamage(organUid), Is.GreaterThan(FixedPoint2.Zero), "precondition: it is hurt");

            SEntMan.System<RejuvenateSystem>().PerformRejuvenate(_victimUid);
            Assert.That(damageableSystem.GetTotalDamage(organUid), Is.EqualTo(FixedPoint2.Zero));
        });
    }

    /// <summary>
    ///     Runs until the condition holds on the server, or a generous while has passed.
    /// </summary>
    private async Task RunUntil(System.Func<bool> condition)
    {
        for (var i = 0; i < 600; i++)
        {
            var done = false;
            await Server.WaitPost(() => done = condition());
            if (done)
                return;

            await Pair.RunTicksSync(5);
        }
    }
}
