#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Perks.Damage;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A magazine that comes out by itself once it is empty, out of a gun that does that or with the perk that has any gun do
///         it: whoever fired hears it once, as their client plays it already.
/// </summary>
[TestOf(typeof(ItemSlotsSystem))]
public sealed class KsAutoEjectSoundTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode and hands, to fire a gun

    private const string Gun = "KsAutoEjectSoundTestGun";
    private const string AutoEjectGun = "KsAutoEjectSoundTestAutoEjectGun";
    private const string Magazine = "KsAutoEjectSoundTestMagazine";
    private const string Filler = "KsAutoEjectSoundTestFiller";
    private const string EjectSound = "/Audio/Weapons/Guns/MagOut/pistol_magout.ogg";

    private readonly EntProtoId _filler = Filler;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: BaseItem
  id: {Filler}

- type: entity
  parent: BaseItem
  id: {Magazine}
  components:
  - type: BallisticAmmoProvider
    proto: CartridgePistol
    capacity: 1
    whitelist:
      components:
      - CartridgeAmmo
  - type: ContainerContainer
    containers:
      ballistic-ammo: !type:Container

- type: entity
  parent: BaseItem
  id: {Gun}
  components:
  - type: Gun
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: MagazineAmmoProvider
  - type: ItemSlots
    slots:
      gun_magazine:
        name: Magazine
        startingItem: {Magazine}
        ejectSound: {EjectSound}
        whitelist:
          components:
          - BallisticAmmoProvider
  - type: ContainerContainer
    containers:
      gun_magazine: !type:ContainerSlot

- type: entity
  parent: {Gun}
  id: {AutoEjectGun}
  components:
  - type: MagazineAmmoProvider
    autoEject: true
";

    /// <summary>
    ///     With full hands the shooter could not take the magazine, which comes out all the same.
    /// </summary>
    [Test]
    public async Task ShooterHearsTheMagazineComeOutOnce([Values(AutoEjectGun, Gun)] string gun)
    {
        var gunNetEntity = await PlaceInHands(gun);
        await Server.WaitAssertion(() =>
        {
            if (gun == Gun)
                SEntMan.EnsureComponent<KsMagazineAutoDropAbilityComponent>(SPlayer);

            var handsSystem = SEntMan.System<SharedHandsSystem>();
            while (handsSystem.TryPickupAnyHand(SPlayer, SEntMan.SpawnEntity(_filler, SEntMan.GetCoordinates(PlayerCoords)), checkActionBlocker: false))
            {
            }

            Assert.That(handsSystem.CountFreeHands(SPlayer), Is.Zero, "precondition: the shooter's hands are full");
        });
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown

        Assert.That(await HasMagazine(gunNetEntity), "precondition: the gun is loaded");

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestShootEvent
        {
            Gun = gunNetEntity,
            Coordinates = new NetCoordinates(SEntMan.GetNetEntity(MapData.MapUid), MapData.MapCoords.Position + new System.Numerics.Vector2(20f, 0f)),
        }));

        var heard = new HashSet<EntityUid>();
        var excluded = new HashSet<EntityUid>();
        for (var tick = 0; tick < 30; tick++)
        {
            await RunTicks(1);
            await Client.WaitPost(() => CollectEjectSounds(CEntMan, heard, excluded: null));
            await Server.WaitPost(() => CollectEjectSounds(SEntMan, new HashSet<EntityUid>(), excluded));
        }

        Assert.That(await HasMagazine(gunNetEntity), Is.False, "the empty magazine stayed in");
        Assert.Multiple(() =>
        {
            Assert.That(heard, Has.Count.EqualTo(1), "the shooter did not hear the magazine come out once");
            Assert.That(excluded, Is.EquivalentTo(new[] { SPlayer }), "the server's sound is not for everyone but the shooter");
        });
    }

    private async Task<bool> HasMagazine(NetEntity gunNetEntity)
    {
        var hasMagazine = false;
        await Server.WaitPost(() =>
            hasMagazine = SEntMan.System<ItemSlotsSystem>().GetItemOrNull(SEntMan.GetEntity(gunNetEntity), SharedGunSystem.MagazineSlot) != null);
        return hasMagazine;
    }

    private static void CollectEjectSounds(IEntityManager entityManager, HashSet<EntityUid> sounds, HashSet<EntityUid>? excluded)
    {
        var enumerator = entityManager.AllEntityQueryEnumerator<AudioComponent>();
        while (enumerator.MoveNext(out var uid, out var audioComponent))
        {
            var fileName = audioComponent.FileName;
            if (fileName != EjectSound)
                continue;

            sounds.Add(uid);
            excluded?.Add(audioComponent.ExcludedEntity ?? EntityUid.Invalid);
        }
    }
}
