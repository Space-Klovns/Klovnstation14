#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.MysteryBox;
using Content.Shared._KS14.MysteryBox;
using Content.Shared.Item;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MysteryBox;

/// <summary>
///     The mystery box's server-side behaviour: it rolls a prize, presents it, grants it when claimed and closes
///         when it expires. The pool itself is covered by <see cref="KsMysteryBoxVisualsTest"/>'s sibling tests here.
/// </summary>
[TestOf(typeof(KsSharedMysteryBoxSystem))]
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
  categories: [ StatusEffects ]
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
";

    private const string PrizePrototype = "KsTestMysteryPrize";
    private const string BoxPrototype = "KsTestMysteryBox";
    private const string GunBoxPrototype = "KsTestMysteryGunBox";
    private const string PoolBoxPrototype = "KsTestMysteryPoolBox";
    private const string MagazinePrototype = "KsTestMysteryMagazine";

    private static readonly EntProtoId GunsBox = "KsMysteryBoxGuns";
    private static readonly EntProtoId ThunderdomeBox = "KsMysteryBoxThunderdome";
    private static readonly EntProtoId WandsBox = "KsMysteryBoxWands";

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
        await SpawnTarget(BoxPrototype);
        var box = Comp<KsMysteryBoxComponent>();

        await Interact();
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Choosing));
        Assert.That(box.Rolls, Has.Count.EqualTo(KsSharedMysteryBoxSystem.GetRollTimes(box.ChooseDuration).Count));
        Assert.That(box.Rolls.All(roll => roll == PrizePrototype), Is.True, "every roll should come from the box's pool");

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
        Assert.That(SEntMan.GetComponent<MetaDataComponent>(held!.Value).EntityPrototype?.ID, Is.EqualTo(PrizePrototype));

        // And the box returns to standby after its cooldown.
        await RunSeconds((float)(box.CooldownDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Standby));
    }

    [Test]
    public async Task UnclaimedPrizeExpiresAndTheBoxCloses()
    {
        await SpawnTarget(BoxPrototype);
        var box = Comp<KsMysteryBoxComponent>();

        await Interact();

        var total = box.ChooseDuration + box.PresentDuration + box.ExpireDuration;
        await RunSeconds((float)(total.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.CoolingDown));
        Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Null, "an unclaimed prize should not be granted");

        await RunSeconds((float)(box.CooldownDuration.TotalSeconds + 0.1));
        Assert.That(box.State, Is.EqualTo(KsMysteryBoxState.Standby));
    }

    [Test]
    public async Task ClaimingAGunGrantsASpareMagazine()
    {
        await SpawnTarget(GunBoxPrototype);
        var box = Comp<KsMysteryBoxComponent>();

        await Interact();
        await RunSeconds((float)(box.ChooseDuration.TotalSeconds + 0.1));
        await Interact();

        // The gun's own magazine (its starting item) plus the spare the box grants.
        var magazines = CountPrototype(MagazinePrototype);
        Assert.That(magazines, Is.EqualTo(2), "a spare magazine should be granted alongside the gun's own");
    }

    [Test]
    public async Task QueryPoolSkipsHiddenAdminDebugAndExcludedPrototypes()
    {
        await SpawnTarget(PoolBoxPrototype);
        var system = SEntMan.System<KsMysteryBoxSystem>();
        var pool = system.GetPool((STarget!.Value, Comp<KsMysteryBoxComponent>()));

        Assert.That(pool.Any(id => id == "KsTestMysteryPoolGun"), Is.True, "a visible gun item should be in the pool");
        Assert.That(pool.Any(id => id == "KsTestMysteryPoolHiddenGun"), Is.False, "a hidden-spawn-menu item should be skipped");
        Assert.That(pool.Any(id => id == "KsTestMysteryPoolDoNotMapGun"), Is.False, "a DoNotMap item should be skipped");
        Assert.That(pool.Any(id => id == "KsTestMysteryPoolAdminGun"), Is.False, "an Admin-named item should be skipped");
        Assert.That(pool.Any(id => id == "KsTestMysteryPoolDebugGun"), Is.False, "a Debug-named item should be skipped");
        Assert.That(pool.Any(id => id == "KsTestMysteryPoolNoGunItem"), Is.False, "an item without Gun should be skipped");
        Assert.That(pool.Any(id => id == "KsTestMysteryPoolExcludedGun"), Is.False, "an excluded prize should be skipped");
    }

    [Test]
    public async Task EveryPrizeInTheLiveBoxesIsAnItem()
    {
        await Server.WaitPost(() =>
        {
            var itemName = Factory.GetComponentName<ItemComponent>();
            foreach (var boxId in new[] { GunsBox, ThunderdomeBox, WandsBox })
            {
                var proto = ProtoMan.Index(boxId);
                if (!proto.TryComp<KsMysteryBoxComponent>(out var box, Factory))
                {
                    Assert.Fail($"{boxId} should have a KsMysteryBox component");
                    continue;
                }

                Assert.That(box.Prizes, Is.Not.Empty, $"{boxId} should have an explicit prize pool");
                foreach (var prize in box.Prizes)
                {
                    var prizeProto = ProtoMan.Index(prize);
                    Assert.That(prizeProto.Components.ContainsKey(itemName), Is.True, $"{prize} in {boxId} is not an item");
                }
            }
        });
    }

    private int CountPrototype(string id)
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out _, out var metadata))
        {
            if (metadata.EntityPrototype?.ID == id)
                count++;
        }

        return count;
    }
}
