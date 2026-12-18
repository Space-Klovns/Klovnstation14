#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.MysteryBox;
using Content.Shared._KS14.MysteryBox;
using Content.Shared.Item;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MysteryBox;

/// <summary>
///     The mystery box's server-side behaviour: it rolls a prize, presents it, grants it when claimed and closes
///         when it expires. The prize-pool selection is covered by the query-pool and live-pool tests below.
/// </summary>
[TestOf(typeof(KsMysteryBoxSystem))]
public sealed class KsMysteryBoxTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMysteryPrize
  components:
  - type: Item
  - type: Sprite

- type: entity
  id: KsTestMysteryMagazine
  components:
  - type: Item
  - type: Sprite

- type: entity
  id: KsTestMysteryGunPrize
  components:
  - type: Item
  - type: Sprite
  - type: ItemSlots
    slots:
      gun_magazine:
        startingItem: KsTestMysteryMagazine

- type: entity
  id: KsTestMysteryTwoHandedMob
  parent: InteractionTestMob
  components:
  - type: Hands
    hands:
      hand_right:
        location: Right
      hand_left:
        location: Left
    sortedHands:
    - hand_right
    - hand_left

- type: entity
  id: KsTestMysteryBox
  parent: BaseStructure
  components:
  - type: KsMysteryBox
    prizes:
    - KsTestMysteryPrize

- type: entity
  id: KsTestMysteryGunBox
  parent: BaseStructure
  components:
  - type: KsMysteryBox
    prizes:
    - KsTestMysteryGunPrize

- type: entity
  id: KsTestMysteryPoolGun
  components:
  - type: Item
  - type: Gun
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolHiddenGun
  categories: [ HideSpawnMenu ]
  components:
  - type: Item
  - type: Gun
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolDoNotMapGun
  categories: [ DoNotMap ]
  components:
  - type: Item
  - type: Gun
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolAdminGun
  components:
  - type: Item
  - type: Gun
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolDebugGun
  components:
  - type: Item
  - type: Gun
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolNoGunItem
  components:
  - type: Item
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolNoSpriteGun
  components:
  - type: Item
  - type: Gun

- type: entity
  id: KsTestMysteryPoolAbstractGun
  abstract: true
  components:
  - type: Item
  - type: Gun
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolExcludedGun
  components:
  - type: Item
  - type: Gun
  - type: Sprite

- type: entity
  id: KsTestMysteryPoolBox
  parent: BaseStructure
  components:
  - type: KsMysteryBox
    prizeComponents:
    - type: Gun
    - type: Item
    excludedPrizes:
    - KsTestMysteryPoolExcludedGun

- type: entity
  id: KsTestMysteryBoxLit
  parent: KsBaseMysteryBox
  components:
  - type: KsMysteryBox
    prizes:
    - KsTestMysteryPrize
";

    private readonly EntProtoId _prize = "KsTestMysteryPrize";
    private readonly EntProtoId _magazine = "KsTestMysteryMagazine";
    private readonly EntProtoId _gunPrize = "KsTestMysteryGunPrize";
    private readonly EntProtoId _box = "KsTestMysteryBox";
    private readonly EntProtoId _gunBox = "KsTestMysteryGunBox";
    private readonly EntProtoId _poolGun = "KsTestMysteryPoolGun";
    private readonly EntProtoId _poolHiddenGun = "KsTestMysteryPoolHiddenGun";
    private readonly EntProtoId _poolDoNotMapGun = "KsTestMysteryPoolDoNotMapGun";
    private readonly EntProtoId _poolAdminGun = "KsTestMysteryPoolAdminGun";
    private readonly EntProtoId _poolDebugGun = "KsTestMysteryPoolDebugGun";
    private readonly EntProtoId _poolNoGunItem = "KsTestMysteryPoolNoGunItem";
    private readonly EntProtoId _poolNoSpriteGun = "KsTestMysteryPoolNoSpriteGun";
    private readonly EntProtoId _poolAbstractGun = "KsTestMysteryPoolAbstractGun";
    private readonly EntProtoId _poolExcludedGun = "KsTestMysteryPoolExcludedGun";
    private readonly EntProtoId _poolBox = "KsTestMysteryPoolBox";
    private readonly EntProtoId _twoHandedMob = "KsTestMysteryTwoHandedMob";
    private readonly EntProtoId _litBox = "KsTestMysteryBoxLit";

    /// <summary>
    ///     The player needs two hands so the spare-magazine test can hold a gun in one and the spare in the other.
    /// </summary>
    protected override string PlayerPrototype => _twoHandedMob.Id;

    [Test]
    public void RollTimesMatchTheSlowdownSchedule()
    {
        var times = KsSharedMysteryBoxSystem.GetRollTimes(TimeSpan.FromSeconds(5));
        Assert.That(times, Has.Count.EqualTo(8));
        var expected = new[] { 0.2, 0.5, 0.9, 1.4, 2.0, 2.7, 3.5, 4.4 };
        for (var i = 0; i < expected.Length; i++)
            Assert.That(times[i].TotalSeconds, Is.EqualTo(expected[i]).Within(0.0001));

        var shortTimes = KsSharedMysteryBoxSystem.GetRollTimes(TimeSpan.FromSeconds(0.2));
        Assert.That(shortTimes, Has.Count.EqualTo(1));
        Assert.That(shortTimes[0], Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public async Task ClaimingPutsThePrizeInTheOpenersHands()
    {
        await SpawnTarget(_box);
        var box = Comp<KsMysteryBoxComponent>();

        await Interact();
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Choosing));
        Assert.That(box.Rolls, Has.Count.EqualTo(KsSharedMysteryBoxSystem.GetRollTimes(box.ChooseDuration).Count));
        Assert.That(box.Rolls.All(roll => roll == _prize), Is.True, "every roll should come from the box's pool");

        // Interacting again while choosing does not grant anything.
        await Interact();
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Choosing));
        Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Null, "nothing should be granted while the box is still choosing");

        // Run past the choosing phase.
        await RunSeconds((float)(box.ChooseDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Presenting));

        // Claim the prize.
        await Interact();
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.CoolingDown));
        var held = HandSys.GetActiveItem((SPlayer, Hands));
        Assert.That(held, Is.Not.Null, "the prize should be put in the opener's hands");
        Assert.That(SEntMan.GetComponent<MetaDataComponent>(held!.Value).EntityPrototype?.ID, Is.EqualTo(_prize.Id));

        // The jingle is cut off by the claim.
        Assert.That(box.JingleAudio, Is.Not.Null, "activation should have started the jingle");
        Assert.That(SEntMan.Deleted(box.JingleAudio!.Value), Is.True, "the jingle should be stopped when the prize is claimed");

        // And the box returns to standby after its cooldown.
        await RunSeconds((float)(box.CooldownDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Standby));
    }

    [Test]
    public async Task ClaimingDuringExpiringStillGrantsThePrize()
    {
        await SpawnTarget(_box);
        var box = Comp<KsMysteryBoxComponent>();

        await Interact();

        // Run past choosing and presenting into the expiring window; it is still claimable throughout.
        await RunSeconds((float)((box.ChooseDuration + box.PresentDuration).TotalSeconds + 0.5));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Expiring));

        await Interact();

        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.CoolingDown), "a claim during expiring should grant the prize");
        var held = HandSys.GetActiveItem((SPlayer, Hands));
        Assert.That(held, Is.Not.Null, "the prize should be granted while the box is expiring");
        Assert.That(SEntMan.GetComponent<MetaDataComponent>(held!.Value).EntityPrototype?.ID, Is.EqualTo(_prize.Id));
    }

    [Test]
    public async Task UnclaimedPrizeExpiresAndTheBoxCloses()
    {
        await SpawnTarget(_box);
        var box = Comp<KsMysteryBoxComponent>();

        await Interact();

        var total = box.ChooseDuration + box.PresentDuration + box.ExpireDuration;
        await RunSeconds((float)(total.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.CoolingDown));
        Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Null, "an unclaimed prize should not be granted");

        // An unclaimed close leaves the jingle playing (it plays out past the close).
        Assert.That(box.JingleAudio, Is.Not.Null, "activation should have started the jingle");
        Assert.That(SEntMan.Deleted(box.JingleAudio!.Value), Is.False, "the jingle should keep playing when the prize is not claimed");

        await RunSeconds((float)(box.CooldownDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Standby));
    }

    [Test]
    public async Task AFullHandDropsTheSpareMagazineAtTheClaimer()
    {
        await SpawnTarget(_gunBox);
        var box = Comp<KsMysteryBoxComponent>();

        // Occupy the non-active hand so the spare magazine has nowhere to go; the active hand must stay empty to
        // open and claim the box.
        await Server.WaitPost(() =>
        {
            foreach (var hand in HandSys.EnumerateHands((SPlayer, Hands)))
            {
                if (Hands != null && hand == Hands.ActiveHandId)
                    continue;

                var item = SEntMan.SpawnAtPosition(_magazine, SEntMan.GetCoordinates(PlayerCoords));
                Assert.That(HandSys.TryPickup(SPlayer, item, hand, false, false, false, Hands));
            }
        });
        await RunTicks(1);

        await Interact();
        await RunSeconds((float)(box.ChooseDuration.TotalSeconds + 0.1));
        await Interact();

        // The gun is held in the active hand, so the spare magazine has no free hand and is dropped at the claimer.
        var gun = FindHeldEntity(_gunPrize);
        Assert.That(gun, Is.Not.Null, "the gun should be held in the active hand");

        var droppedMagazine = FindEntityOutside(_magazine, gun!.Value, SPlayer);
        Assert.That(droppedMagazine, Is.Not.Null, "a spare magazine should be dropped when no hand is free");
        Assert.That(Position(droppedMagazine!.Value).Position, Is.EqualTo(Position(SPlayer).Position),
            "the dropped spare magazine should land at the claimer, not on the box");
    }

    [Test]
    public async Task ClaimingAGunGrantsASpareMagazineInHand()
    {
        await SpawnTarget(_gunBox);
        var box = Comp<KsMysteryBoxComponent>();

        await Interact();
        await RunSeconds((float)(box.ChooseDuration.TotalSeconds + 0.1));
        await Interact();

        // The gun is held in one hand; the spare magazine is held in the other, not inside the gun.
        var heldGun = FindHeldEntity(_gunPrize);
        Assert.That(heldGun, Is.Not.Null, "the gun should be held in one hand");

        var heldMagazine = FindHeldEntity(_magazine);
        Assert.That(heldMagazine, Is.Not.Null, "a spare magazine should be held in one of the player's hands");
        Assert.That(Xform(heldMagazine!.Value).ParentUid, Is.Not.EqualTo(heldGun!.Value),
            "the held magazine should be the spare, not the one inside the gun");

        // The gun's own magazine is still inside its slot, so there are two magazines in total.
        Assert.That(CountPrototype(_magazine), Is.EqualTo(2), "a spare magazine should be granted alongside the gun's own");
    }

    [Test]
    public async Task QueryPoolSkipsHiddenAdminDebugAndExcludedPrototypes()
    {
        await SpawnTarget(_poolBox);
        var system = SEntMan.System<KsMysteryBoxSystem>();
        var pool = system.GetPool((STarget!.Value, Comp<KsMysteryBoxComponent>()));

        Assert.That(pool.Any(id => id == _poolGun), Is.True, "a visible gun item should be in the pool");
        Assert.That(pool.Any(id => id == _poolHiddenGun), Is.False, "a hidden-spawn-menu item should be skipped");
        Assert.That(pool.Any(id => id == _poolDoNotMapGun), Is.False, "a DoNotMap item should be skipped");
        Assert.That(pool.Any(id => id == _poolAdminGun), Is.False, "an Admin-named item should be skipped");
        Assert.That(pool.Any(id => id == _poolDebugGun), Is.False, "a Debug-named item should be skipped");
        Assert.That(pool.Any(id => id == _poolNoGunItem), Is.False, "an item without Gun should be skipped");
        Assert.That(pool.Any(id => id == _poolNoSpriteGun), Is.False, "an item without Sprite should be skipped");
        Assert.That(pool.Any(id => id == _poolAbstractGun), Is.False, "an abstract prototype should be skipped");
        Assert.That(pool.Any(id => id == _poolExcludedGun), Is.False, "an excluded prize should be skipped");
    }

    [Test]
    public async Task EveryPrizeInTheLiveBoxesIsAnItem()
    {
        await Server.WaitPost(() =>
        {
            var itemName = Factory.GetComponentName<ItemComponent>();
            foreach (var entityPrototype in ProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (entityPrototype.Abstract
                    || !entityPrototype.TryComp<KsMysteryBoxComponent>(out var box, Factory)
                    || box.Prizes.Count == 0)
                    continue;

                foreach (var prize in box.Prizes)
                {
                    var prizePrototype = ProtoMan.Index(prize);
                    Assert.That(prizePrototype.Components.ContainsKey(itemName), Is.True,
                        $"{prize} in {entityPrototype.ID} is not an item");
                }
            }
        });
    }

    [Test]
    public async Task LightOnWhileOpen()
    {
        await SpawnTarget(_litBox);
        var box = Comp<KsMysteryBoxComponent>();

        AssertLight(false);

        await Interact();
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Choosing));
        AssertLight(true);

        await RunSeconds((float)(box.ChooseDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Presenting));
        AssertLight(true);

        await RunSeconds((float)(box.PresentDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Expiring));
        AssertLight(true);

        await RunSeconds((float)(box.ExpireDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.CoolingDown));
        AssertLight(false);

        await RunSeconds((float)(box.CooldownDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Standby));
        AssertLight(false);
    }

    private void AssertLight(bool enabled)
    {
        var light = SEntMan.GetComponent<PointLightComponent>(STarget!.Value);
        Assert.That(light.Enabled, Is.EqualTo(enabled), $"the box light is {(enabled ? "on" : "off")}");
    }

    private int CountPrototype(EntProtoId prototype)
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out _, out var metadata))
        {
            if (metadata.EntityPrototype?.ID == prototype.Id)
                count++;
        }

        return count;
    }

    private EntityUid? FindEntityOutside(EntProtoId prototype, EntityUid firstParent, EntityUid secondParent)
    {
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metadata, out var xform))
        {
            if (metadata.EntityPrototype?.ID != prototype.Id)
                continue;

            if (xform.ParentUid == firstParent || xform.ParentUid == secondParent)
                continue;

            return uid;
        }

        return null;
    }

    private EntityUid? FindHeldEntity(EntProtoId prototype)
    {
        foreach (var hand in HandSys.EnumerateHands((SPlayer, Hands)))
        {
            if (HandSys.TryGetHeldItem((SPlayer, Hands), hand, out var item)
                && SEntMan.GetComponent<MetaDataComponent>(item!.Value).EntityPrototype?.ID == prototype.Id)
                return item;
        }

        return null;
    }
}
