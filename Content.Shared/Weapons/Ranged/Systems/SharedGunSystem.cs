using Content.Shared._KS14.PopupLocalization; // KS14: deferred popup localization
// <Trauma>
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared._Trauma.Projectiles;
// </Trauma>
using Content.Shared.Mech.Components; // Goobstation
using Content.Shared.Item; // Goobstation
using System.Numerics;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Administration.Logs;
using Content.Shared.Audio;
using Content.Shared.CombatMode;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Timing;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Serialization;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem : EntitySystem
{
    [Dependency] private _KS14.NPC.Systems.SharedNpcSensorSystem _npcSensorSystem = default!; // KS14: ANK
    [Dependency] private _KS14.FarSound.FarSoundSystem _farsoundSystem = default!;// KS14
    [Dependency] protected _KS14.PredictedSpawning.KsSharedPredictedSpawnSystem _ksPredictedSpawnSystem = default!; // KS14
    [Dependency] private _KS14.RayCollision.KsRayCollisionSystem _ksRayCollisionSystem = default!; // KS14
    [Dependency] private _KS14.Damage.Bonus.KsBonusDamageSystem _ksBonusDamageSystem = default!; // KS14
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private ItemSlotsSystem _slots = default!;
    [Dependency] private RechargeBasicEntityAmmoSystem _recharge = default!;
    [Dependency] private SharedCombatModeSystem _combatMode = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private UseDelaySystem _useDelay = default!;
    [Dependency] protected DamageableSystem Damageable = default!;
    [Dependency] protected ExamineSystemShared Examine = default!;
    [Dependency] protected IGameTiming Timing = default!;
    [Dependency] protected IRobustRandom Random = default!;
    [Dependency] protected ISharedAdminLogManager Logs = default!;
    [Dependency] protected SharedActionsSystem Actions = default!;
    [Dependency] protected SharedAppearanceSystem Appearance = default!;
    [Dependency] protected SharedAudioSystem Audio = default!;
    [Dependency] protected SharedContainerSystem Containers = default!;
    [Dependency] protected SharedMapSystem Maps = default!;
    [Dependency] protected SharedPhysicsSystem Physics = default!;
    [Dependency] protected SharedPointLightSystem Lights = default!;
    [Dependency] protected SharedPopupSystem PopupSystem = default!;
    [Dependency] protected SharedProjectileSystem Projectiles = default!;
    [Dependency] protected SharedTransformSystem TransformSystem = default!;
    [Dependency] protected TagSystem TagSystem = default!;
    [Dependency] protected ThrowingSystem ThrowingSystem = default!;

    /// <summary>
    /// Default projectile speed
    /// </summary>
    public const float ProjectileSpeed = 40f;

    /// <summary>
    ///     Name of the container slot used as the gun's chamber
    /// </summary>
    public const string ChamberSlot = "gun_chamber";

    /// <summary>
    ///     Name of the container slot used as the gun's magazine
    /// </summary>
    public const string MagazineSlot = "gun_magazine";

    private static readonly ProtoId<TagPrototype> TrashTag = "Trash";

    private const float InteractNextFire = 0.3f;
    private const double SafetyNextFire = 0.5;
    private const float EjectOffset = 0.4f;
    protected const string AmmoExamineColor = "yellow";
    protected const string FireRateExamineColor = "yellow";
    public const string ModeExamineColor = "cyan";

    public override void Initialize()
    {
        SubscribeAllEvent<RequestShootEvent>(OnShootRequest);
        SubscribeAllEvent<RequestStopShootEvent>(OnStopShootRequest);
        SubscribeLocalEvent<GunComponent, MeleeHitEvent>(OnGunMelee);

        // Ammo providers
        InitializeBallistic();
        InitializeBattery();
        InitializeCartridge();
        InitializeChamberMagazine();
        InitializeMagazine();
        InitializeRevolver();
        InitializeBasicEntity();
        InitializeClothing();
        InitializeContainer();
        InitializeSolution();

        // Interactions
        SubscribeLocalEvent<GunComponent, GetVerbsEvent<AlternativeVerb>>(OnAltVerb);
        SubscribeLocalEvent<GunComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<GunComponent, CycleModeEvent>(OnCycleMode);
        SubscribeLocalEvent<GunComponent, HandSelectedEvent>(OnGunSelected);
        SubscribeLocalEvent<GunComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<GunComponent, GunNeedsAppearanceUpdateEvent>(OnNeedsAppearanceUpdate);
    }

    private void OnNeedsAppearanceUpdate(EntityUid uid, GunComponent component, ref GunNeedsAppearanceUpdateEvent args)
    {
        UpdateAmmoCount(uid);
    }

    private void OnMapInit(Entity<GunComponent> gun, ref MapInitEvent args)
    {
#if DEBUG
        if (gun.Comp.NextFire > Timing.CurTime)
            Log.Warning($"Initializing a map that contains an entity that is on cooldown. Entity: {ToPrettyString(gun)}");

        DebugTools.Assert((gun.Comp.AvailableModes & gun.Comp.SelectedMode) != 0x0);
#endif

        RefreshModifiers((gun, gun));
    }

    private void OnGunMelee(Entity<GunComponent> ent, ref MeleeHitEvent args)
    {
        if (!TryComp<MeleeWeaponComponent>(ent, out var melee))
            return;

        if (melee.NextAttack > ent.Comp.NextFire)
        {
            ent.Comp.NextFire = melee.NextAttack;
            DirtyField(ent.AsNullable(), nameof(GunComponent.NextFire));
        }
    }

    private void OnShootRequest(RequestShootEvent msg, EntitySessionEventArgs args)
    {
        var user = args.SenderSession.AttachedEntity;

        // KS14 ghetto mech port start
        if (user == null)
            return;

        var inCombatMode = _combatMode.IsInCombatMode(user); // KS14: checked once the gun is known

        if (TryComp<Content.Shared.Vehicle.Components.VehicleOperatorComponent>(user.Value, out var vehicleOperator) && // KS14: MechPilot -> VehicleOperator
            vehicleOperator.Vehicle is { } mechUid && HasComp<MechComponent>(mechUid))
            user = mechUid;

        if (!KsTryGetShotGun(args.SenderSession.AttachedEntity, ref user, out var userGun, out var ksShot) /* KS14: TryGetGun(user.Value, out var userGun) -> also a gun the player controls, see KsGetControlledGunEvent */ ||
            HasComp<ItemComponent>(user))
            return;

        if (userGun.Owner != GetEntity(msg.Gun))
            return;

        if (inCombatMode == HasComp<Content.Shared._KS14.Weapons.Ranged.KsGunFiresOutOfCombatComponent>(userGun)) // KS14: some guns fire out of combat mode instead
            return;
        // KS14 ghetto mech port end
        // TODO: once mlgguns come out nuke this entire file and start from scratch

        // KS14 start: where to shoot is the client's word, and a position's NaN arrives as sent (only float fields are
        //      flushed): it went on into the shot's direction, the projectile's velocity and every lookup along the way.
        var ksShootCoordinates = GetCoordinates(msg.Coordinates);
        if (!TransformSystem.IsValid(ksShootCoordinates))
            return;
        // KS14 end

        userGun.Comp.ShootCoordinates = ksShootCoordinates /* KS14: GetCoordinates(msg.Coordinates) -> checked above */;
        userGun.Comp.Target = GetEntity(msg.Target);
        // KS14 start: the projectiles of this shot are the sender's own prediction, kept by their client, and the shot is
        //      theirs even when it is fired as something else, a controlled gun from its muzzle: see KsBeginShot
        using (_ksPredictedSpawnSystem.BeginUserPrediction(args.SenderSession.AttachedEntity))
        using (KsBeginShot(user.Value, args.SenderSession.AttachedEntity, userGun, ksShot))
            AttemptShoot(user.Value, userGun, fromCoordinatesOverride: ksShot.Muzzle);
        // KS14 end
        // KS14: removed, client-requested continuous fire was a free autoclicker
        /*
        if (msg.Continuous)
            userGun.Comp.ShotCounter = 0;
        */
    }

    private void OnStopShootRequest(RequestStopShootEvent ev, EntitySessionEventArgs args)
    {
        var gunUid = GetEntity(ev.Gun);

        // KS14 ghettomechs
        var user = args.SenderSession.AttachedEntity;

        if (user == null)
            return;

        if (TryComp<Content.Shared.Vehicle.Components.VehicleOperatorComponent>(user.Value, out var vehicleOperator) && // KS14: MechPilot -> VehicleOperator
            vehicleOperator.Vehicle is { } mechUid && HasComp<MechComponent>(mechUid))
            user = mechUid;

        if (!KsTryGetShotGun(args.SenderSession.AttachedEntity, ref user, out var userGun, out _) /* KS14: TryGetGun(user.Value, out var userGun) -> also a gun the player controls */)
            return;

        if (userGun.Owner != gunUid)
            return;
        // KS14 ghettomechs

        KsReleaseTrigger(userGun, args.SenderSession); // KS14: StopShooting(userGun) -> also tells the gun
    }

    public bool CanShoot(GunComponent component)
    {
        if (component.NextFire > Timing.CurTime)
            return false;

        return true;
    }

    /// <summary>
    ///     Tries to get an entity with <see cref="GunComponent"/> from the specified entity's hands, or from the entity itself.
    /// </summary>
    /// <param name="entity">Entity that is holding the gun, or is the gun</param>
    /// <param name="gun">Gun entity to return</param>
    /// <returns>True if gun was found</returns>
    public bool TryGetGun(EntityUid entity, out Entity<GunComponent> gun)
    {
        gun = default;

        if (TryComp<MechComponent>(entity, out var mech) &&
            mech.CurrentSelectedEquipment.HasValue &&
            TryComp<GunComponent>(mech.CurrentSelectedEquipment.Value, out var mechGun))
        {
            gun = (mech.CurrentSelectedEquipment.Value, mechGun);
            return true;
        }

        if (_hands.GetActiveItem(entity) is { } held &&
            TryComp(held, out GunComponent? gunComp))
        {
            gun = KsGetSwitchedGun(held, gunComp)! /* KS14: Wrapped this in KsGetSwitchedGun */;
            return true;
        }

        // Last resort is check if the entity itself is a gun.
        if (TryComp(entity, out gunComp))
        {
            gun = KsGetSwitchedGun(entity, gunComp)! /* KS14: Wrapped this in KsGetSwitchedGun */;
            return true;
        }

        return false;
    }

    private void StopShooting(Entity<GunComponent> ent)
    {
        if (ent.Comp.ShotCounter == 0)
            return;

        ent.Comp.ShotCounter = 0;
        // KS14 start: not mid-burst. The rest of it is still fired, and with its aim gone it flew off in the gun's default
        //      direction, as when the mouse left the game's view for a moment.
        if (!ent.Comp.BurstActivated)
        {
            ent.Comp.ShootCoordinates = null;
            ent.Comp.Target = null;
        }
        // KS14 end
        ent.Comp.LastShotWasEmpty = false; // MNET
        DirtyFields(ent!, null, nameof(GunComponent.ShotCounter), nameof(GunComponent.LastShotWasEmpty));
    }

    /// <summary>
    /// Attempts to shoot at the target coordinates. Resets the shot counter after every shot.
    /// </summary>
    public bool AttemptShoot(EntityUid user, Entity<GunComponent> gun, EntityCoordinates toCoordinates, EntityUid? target = null)
    {
        gun.Comp.ShootCoordinates = toCoordinates;
        gun.Comp.Target = target;
        var result = AttemptShoot(user, gun);
        gun.Comp.ShotCounter = 0;
        DirtyField(gun.AsNullable(), nameof(GunComponent.ShotCounter));
        return result;
    }

    /// <summary>
    /// Attempts to shoot at the target coordinates from the specified from coordinates. Resets the shot counter after every shot.
    /// </summary>
    public bool AttemptShoot(EntityUid user, Entity<GunComponent> gun, EntityCoordinates fromCoordinates, EntityCoordinates toCoordinates, EntityUid? target = null)
    {
        gun.Comp.ShootCoordinates = toCoordinates;
        gun.Comp.Target = target;
        var result = AttemptShoot(user, gun, fromCoordinates);
        gun.Comp.ShotCounter = 0;
        DirtyField(gun.AsNullable(), nameof(GunComponent.ShotCounter));
        return result;
    }

    /// <summary>
    /// Shoots by assuming the gun is the user at default coordinates.
    /// </summary>
    public bool AttemptShoot(Entity<GunComponent> gun)
    {
        var coordinates = new EntityCoordinates(gun, gun.Comp.DefaultDirection);
        gun.Comp.ShootCoordinates = coordinates;
        var result = AttemptShoot(gun, gun);
        gun.Comp.ShotCounter = 0;
        return result;
    }

    private bool AttemptShoot(EntityUid user, Entity<GunComponent> gun, EntityCoordinates? fromCoordinatesOverride = null, bool ksInvoluntary = false /* KS14: added param, see KsAttemptInvoluntaryShoot */)
    {
        if (gun.Comp.FireRateModified <= 0f ||
            !ksInvoluntary /* KS14: added */ && !_actionBlockerSystem.CanAttack(user))
        {
            return false;
        }

        var toCoordinates = gun.Comp.ShootCoordinates;

        if (toCoordinates == null)
            return false;

        // KS14 start: off every map there is nowhere to put the bullet, and spawning it there throws
        if (TransformSystem.GetMapId(fromCoordinatesOverride ?? Transform(user).Coordinates) == MapId.Nullspace)
            return false;
        // KS14 end

        var curTime = Timing.CurTime;

        // check if anything wants to prevent shooting
        var prevention = new ShotAttemptedEvent
        {
            User = user,
            Used = gun
        };
        RaiseLocalEvent(gun, ref prevention);
        if (prevention.Cancelled)
            return false;

        RaiseLocalEvent(user, ref prevention);
        if (prevention.Cancelled)
            return false;

        // Need to do this to play the clicking sound for empty automatic weapons
        // but not play anything for burst fire.
        if (gun.Comp.NextFire > curTime)
            return false;

        var fireRate = TimeSpan.FromSeconds(1f / gun.Comp.FireRateModified);

        if (gun.Comp.SelectedMode == SelectiveFire.Burst || gun.Comp.BurstActivated)
            fireRate = TimeSpan.FromSeconds(1f / gun.Comp.BurstFireRate);

        // First shot
        // Previously we checked shotcounter but in some cases all the bullets got dumped at once
        // curTime - fireRate is insufficient because if you time it just right you can get a 3rd shot out slightly quicker.
        if (gun.Comp.NextFire < curTime - fireRate || gun.Comp.ShotCounter == 0 && gun.Comp.NextFire < curTime)
            gun.Comp.NextFire = curTime;

        var shots = 0;
        var lastFire = gun.Comp.NextFire;

        // MNET: gun.NextFire -> newNextFire
        var newNextFire = gun.Comp.NextFire;
        while (newNextFire <= curTime)
        {
            newNextFire += fireRate;
            shots++;
        }

        // Get how many shots we're actually allowed to make, due to clip size or otherwise.
        // Don't do this in the loop so we still reset NextFire.
        if (!gun.Comp.BurstActivated)
        {
            switch (gun.Comp.SelectedMode)
            {
                case SelectiveFire.SemiAuto:
                    shots = Math.Min(shots, 1 - gun.Comp.ShotCounter);
                    break;
                case SelectiveFire.Burst:
                    shots = Math.Min(shots, gun.Comp.ShotsPerBurstModified - gun.Comp.ShotCounter);
                    break;
                case SelectiveFire.FullAuto:
                    break;
                default:
                    throw new ArgumentOutOfRangeException($"No implemented shooting behavior for {gun.Comp.SelectedMode}!");
            }
        }
        else
        {
            shots = Math.Min(shots, gun.Comp.ShotsPerBurstModified - gun.Comp.ShotCounter);
        }

        var attemptEv = new AttemptShootEvent(user, null);
        RaiseLocalEvent(gun, ref attemptEv);

        if (attemptEv.Cancelled)
        {
            if (attemptEv.Message != null)
            {
                PopupSystem.PopupEntity/* KS14: PopupClient -> PopupEntity, obsolete */(attemptEv.Message, gun, KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */);
            }
            gun.Comp.BurstActivated = false;
            gun.Comp.BurstShotsCount = 0;
            gun.Comp.NextFire = TimeSpan.FromSeconds(Math.Max(lastFire.TotalSeconds + SafetyNextFire, gun.Comp.NextFire.TotalSeconds));
            DirtyFields(gun!, null, nameof(GunComponent.BurstActivated), nameof(GunComponent.BurstShotsCount), nameof(GunComponent.NextFire)); // KS14: field deltas only send dirtied fields
            return false;
        }

        if (shots > 0 && KsShotCalledOff(user, gun, newNextFire)) // KS14: a clumsy backfire calls the shot off before any ammo is taken
            return false;

        var fromCoordinates = fromCoordinatesOverride ?? Transform(user).Coordinates;
        toCoordinates = KsPushAim(gun, fromCoordinates, toCoordinates.Value); // KS14: recoil turns a player's aim, see KsAimRecoilComponent
        // Remove ammo
        var ev = new TakeAmmoEvent(shots, [], fromCoordinates, user);

        // Listen it just makes the other code around it easier if shots == 0 to do this.
        if (shots > 0)
            RaiseLocalEvent(gun, ev);

        DebugTools.Assert(ev.Ammo.Count <= shots);
        DebugTools.Assert(shots >= 0);
        UpdateAmmoCount(gun);

        // Even if we don't actually shoot update the ShotCounter. This is to avoid spamming empty sounds
        // where the gun may be SemiAuto or Burst.
        gun.Comp.ShotCounter += shots;
        DirtyField(gun.AsNullable(), nameof(GunComponent.ShotCounter));

        if (ev.Ammo.Count <= 0)
        {
            if (gun.Comp.LastShotWasEmpty)
                return false;

            // MNET Start
            gun.Comp.LastShotWasEmpty = true;
            gun.Comp.NextFire = lastFire + gun.Comp.EmptyFireInterval;

            DirtyFields(gun!, null, nameof(GunComponent.LastShotWasEmpty), nameof(GunComponent.NextFire));
            // MNET End

            // triggers effects on the gun if it's empty
            var emptyGunShotEvent = new OnEmptyGunShotEvent(user);
            RaiseLocalEvent(gun, ref emptyGunShotEvent);

            gun.Comp.BurstActivated = false;
            gun.Comp.BurstShotsCount = 0;
            DirtyFields(gun!, null, nameof(GunComponent.BurstActivated), nameof(GunComponent.BurstShotsCount)); // KS14: field deltas only send dirtied fields
            //gun.NextFire += TimeSpan.FromSeconds(gun.BurstCooldown); // MNET

            // Play empty gun sounds if relevant
            // If they're firing an existing clip then don't play anything.
            if (shots > 0)
            {
                // KS14 start: keep the default empty-gun message unformatted for the recipient.
                if (ev.Reason == null)
                    PopupSystem.PopupCursor(KsPopupMessage.Create("gun-magazine-fired-empty"), KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */);
                else
                    PopupSystem.PopupCursor(ev.Reason, KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */);
                // KS14 end

                // MNET14: ent-popup
                if (gun.Comp.EmptyFireLoc is { } emptyFireLoc)
                    PopupSystem.PopupEntity/* KS14: PopupPredicted -> PopupEntity, obsolete; still shown to everyone */(KsPopupMessage.Create /* KS14: localize popups on the recipient */(emptyFireLoc), user /* KS14: removed the recipient, it was never a filter here */);

                // Don't spam safety sounds at gun fire rate, play it at a reduced rate.
                // May cause prediction issues? Needs more tweaking

                // MNET14: commented out
                // gun.NextFire = TimeSpan.FromSeconds(Math.Max(lastFire.TotalSeconds + SafetyNextFire, gun.NextFire.TotalSeconds));

                Audio.PlayPredicted(gun.Comp.SoundEmpty, gun.Owner, KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */);
                return false;
            }

            return false;
        }
        else // KS14:/MNET: default to newNextFire
            gun.Comp.NextFire = newNextFire;

        // MNET Start
        gun.Comp.LastShotWasEmpty = false;

        // TODO: explain why this is being done

        // KS14: answered the 8-month-old todo: this doesn't need to be done and fucks up basilisks by making them shoot infinite death beams
        //      thus, its all commented now

        // var ammoEv = new GetAmmoCountEvent();
        // RaiseLocalEvent(gun.Owner, ref ammoEv);

        // if we have no ammo then don't update NextFire, so we can do empty-fire effects immediately after running out of ammo, instead of waiting
        // if (ammoEv.Count > 0)
        //  gun.Comp.NextFire = newNextFire;

        // NextFire has been touched regardless so need to dirty the gun.
        DirtyFields(gun!, null, nameof(GunComponent.LastShotWasEmpty), nameof(GunComponent.NextFire));
        // MNET End

        // Handle burstfire
        if (gun.Comp.SelectedMode == SelectiveFire.Burst)
        {
            gun.Comp.BurstActivated = true;
        }
        if (gun.Comp.BurstActivated)
        {
            gun.Comp.BurstShotsCount += shots;
            if (gun.Comp.BurstShotsCount >= gun.Comp.ShotsPerBurstModified)
            {
                gun.Comp.NextFire += TimeSpan.FromSeconds(gun.Comp.BurstCooldown);
                gun.Comp.BurstActivated = false;
                gun.Comp.BurstShotsCount = 0;
            }

            // KS14 start: field deltas only send dirtied fields. Without this the client's state resets put the burst
            //      back to its start, re-predicting the rest counted it short, and the client fired a second one (#415).
            DirtyFields(gun!, null, nameof(GunComponent.BurstActivated), nameof(GunComponent.BurstShotsCount), nameof(GunComponent.NextFire));
            // KS14 end
        }

        // Shoot confirmed - sounds also played here in case it's invalid (e.g. cartridge already spent).
        Shoot(gun, ev.Ammo, fromCoordinates, toCoordinates.Value, out var userImpulse, user, throwItems: attemptEv.ThrowItems);
        var shotEv = new GunShotEvent(user, ev.Ammo, fromCoordinates, toCoordinates.Value); // KS14: Added fromCoordinates and toCoordinates
        RaiseLocalEvent(gun, ref shotEv, broadcast: true /* KS14: now broadcasted */);

        // KS14 start: after the shot, so it turns the next one's aim. From when the gun is ready again, less a burst's cooldown.
        if (userImpulse)
            KsKickAim(gun, newNextFire);
        // KS14 end

        if (!userImpulse || !TryComp<PhysicsComponent>(user, out var userPhysics))
            return true;

        var shooterEv = new ShooterImpulseEvent();
        RaiseLocalEvent(user, ref shooterEv);

        if (KsTryPushback(gun, (user, userPhysics), shooterEv.Push, fromCoordinates, toCoordinates.Value)) // KS14: a spray-like push, the grid's included
            return true;

        if (shooterEv.Push)
            CauseImpulse(fromCoordinates, toCoordinates.Value, (user, userPhysics));
        return true;
    }

    public void Shoot(
        Entity<GunComponent> gun,
        EntityUid ammo,
        EntityCoordinates fromCoordinates,
        EntityCoordinates toCoordinates,
        out bool userImpulse,
        EntityUid? user = null,
        bool throwItems = false)
    {
        var shootable = EnsureShootable(ammo);
        Shoot(gun, new List<(EntityUid? Entity, IShootable Shootable)>(1) { (ammo, shootable) }, fromCoordinates, toCoordinates, out userImpulse, user, throwItems);
    }

    /// <summary>
    /// Trauma - moved server version here and predicted it
    /// </summary>
    public void Shoot(
        Entity<GunComponent> gun,
        List<(EntityUid? Entity, IShootable Shootable)> ammo,
        EntityCoordinates fromCoordinates,
        EntityCoordinates toCoordinates,
        out bool userImpulse,
        EntityUid? user = null,
        bool throwItems = false)
    {
        userImpulse = false;

        if (user != null)
        {
            var selfEvent = new SelfBeforeGunShotEvent(user.Value, gun, ammo);
            RaiseLocalEvent(user.Value, selfEvent);
            if (selfEvent.Cancelled)
                return;
        }

        var fromMap = TransformSystem.ToMapCoordinates(fromCoordinates);
        var toMap = TransformSystem.ToMapCoordinates(toCoordinates).Position;
        var mapDirection = toMap - fromMap.Position;
        // <Trauma> - prevent shooting with 0,0 direction
        if (mapDirection == Vector2.Zero)
            return;
        // </Trauma>
        var mapAngle = mapDirection.ToAngle();
        var angle = GetRecoilAngle(Timing.CurTime, gun, mapDirection.ToAngle(), user); // Trauma - pass gunUid and user

        userImpulse = true;

        // If applicable, this ensures the projectile is parented to grid on spawn, instead of the map.
        var fromEnt = Maps.TryFindGridAt(fromMap, out var gridUid, out _)
            ? TransformSystem.WithEntityId(fromCoordinates, gridUid)
            : new EntityCoordinates(Maps.GetMapOrInvalid(fromMap.MapId), fromMap.Position);

        var toMapBeforeRecoil = toMap; // Goobstation

        // Update shot based on the recoil
        toMap = fromMap.Position + angle.ToVec() * mapDirection.Length();
        mapDirection = toMap - fromMap.Position;
        var gunVelocity = Physics.GetMapLinearVelocity(fromEnt);

        // I must be high because this was getting tripped even when true.
        // DebugTools.Assert(direction != Vector2.Zero);
        var shotProjectiles = new List<EntityUid>(ammo.Count);

        foreach (var (ent, shootable) in ammo)
        {
            // pneumatic cannon doesn't shoot bullets it just throws them, ignore ammo handling
            if (throwItems && ent != null)
            {
                ShootOrThrow(ent.Value, mapDirection, gunVelocity, gun, gun.Owner, user);
                shotProjectiles.Add(ent.Value); // Goobstation
                continue;
            }

            // TODO: Clean this up in a gun refactor at some point - too much copy pasting
            switch (shootable)
            {
                // Cartridge shoots something else
                case CartridgeAmmoComponent cartridge:
                    if (!cartridge.Spent)
                    {
                        var uid = PredictedSpawnAtPosition(cartridge.Prototype, fromEnt);
                        var ksFirstProjectile = shotProjectiles.Count; // KS14: added, what earlier cartridges of this shot fired is not this one's
                        CreateAndFireProjectiles(uid, cartridge);
                        _npcSensorSystem.DoDisturbance(fromCoordinates, gun.Comp.SoundGunshotModified?.Params.MaxDistance ?? 0f, source: user); // KS14: ANK: AI sensors

                        RaiseLocalEvent(ent!.Value, new AmmoShotEvent()
                        {
                            FiredProjectiles = shotProjectiles.GetRange(ksFirstProjectile, shotProjectiles.Count - ksFirstProjectile) /* KS14: shotProjectiles -> only this cartridge's */,
                        });

                        SetCartridgeSpent(ent! /* KS14: null suppressed due to above */.Value, cartridge, true);

                        if (cartridge.DeleteOnSpawn)
                            PredictedQueueDel/* KS14: made queued */(ent.Value);
                    }
                    else
                    {
                        userImpulse = false;
                        Audio.PlayPredicted(gun.Comp.SoundEmpty, gun, KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */);
                    }

                    // Something like ballistic might want to leave it in the container still
                    if (!cartridge.DeleteOnSpawn && !Containers.IsEntityInContainer(ent!.Value))
                        EjectCartridge(GetRandom(gun), ent.Value, angle, user: user); // KS14: added user

                    Dirty(ent!.Value, cartridge);
                    break;
                // Ammo shoots itself
                case AmmoComponent newAmmo:
                    if (ent == null)
                        break;
                    CreateAndFireProjectiles(ent.Value, newAmmo);
                    _npcSensorSystem.DoDisturbance(fromCoordinates, gun.Comp.SoundGunshotModified?.Params.MaxDistance ?? 0f, source: user); // KS14: ANK: AI sensors

                    break;
                case HitscanAmmoComponent:
                    if (ent == null)
                        break;

                    var hitscanEv = new HitscanTraceEvent
                    {
                        FromCoordinates = fromCoordinates,
                        ShotDirection = mapDirection.Normalized(),
                        Gun = gun,
                        Shooter = user,
                        Target = gun.Comp.Target,
                        KsPredictingUser = KsGetPredictingUser(user), // KS14: added
                    };
                    RaiseLocalEvent(ent.Value, ref hitscanEv);
                    PredictedQueueDel/* KS14: made queued */(ent);

                    Audio.PlayPredicted(gun.Comp.SoundGunshotModified, gun, KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */);
                    _farsoundSystem.TryPlayFarSound(gun, gun.Comp.FarSoundGunshot, userUid: user); // KS14
                    _npcSensorSystem.DoDisturbance(fromCoordinates, gun.Comp.SoundGunshotModified?.Params.MaxDistance ?? 0f, source: user); // KS14: ANK: AI sensors
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }

            // <Trauma>
            if (userImpulse)
                Recoil(KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */, mapDirection, gun.Comp.CameraRecoilScalarModified);
            // </Trauma>
        }

        RaiseLocalEvent(gun, new AmmoShotEvent()
        {
            FiredProjectiles = shotProjectiles,
        });

        KsRaiseShotEvents(gun, ammo, shotProjectiles, user); // KS14

        void CreateAndFireProjectiles(EntityUid ammoEnt, AmmoComponent ammoComp)
        {
            if (TryComp<ProjectileSpreadComponent>(ammoEnt, out var ammoSpreadComp))
            {
                var spreadEvent = new GunGetAmmoSpreadEvent(ammoSpreadComp.Spread);
                RaiseLocalEvent(gun, ref spreadEvent);

                var angles = LinearSpread(mapAngle - spreadEvent.Spread / 2,
                    mapAngle + spreadEvent.Spread / 2, ammoSpreadComp.Count);

                ShootOrThrow(ammoEnt, angles[0].ToVec(), gunVelocity, gun, gun, user);
                shotProjectiles.Add(ammoEnt);

                for (var i = 1; i < ammoSpreadComp.Count; i++)
                {
                    var newuid = PredictedSpawnAtPosition(ammoSpreadComp.Proto, fromEnt);
                    ShootOrThrow(newuid, angles[i].ToVec(), gunVelocity, gun, gun, user);
                    shotProjectiles.Add(newuid);
                }
            }
            else
            {
                ShootOrThrow(ammoEnt, mapDirection, gunVelocity, gun, gun, user);
                shotProjectiles.Add(ammoEnt);
            }

            MuzzleFlash(gun, ammoComp, mapDirection.ToAngle(), user);
            Audio.PlayPredicted(gun.Comp.SoundGunshotModified, gun, KsGetPredictingUser(user) /* KS14: user -> its predicting user, a mech's pilot */);
            _farsoundSystem.TryPlayFarSound(gun, gun.Comp.FarSoundGunshot, userUid: user); // KS14
        }
    }

    public void ShootProjectile(EntityUid uid, Vector2 direction, Vector2 gunVelocity, EntityUid? gunUid, EntityUid? user = null, float speed = ProjectileSpeed)
    {
        var physics = EnsureComp<PhysicsComponent>(uid);
        Physics.SetBodyStatus(uid, physics, BodyStatus.InAir);

        var targetMapVelocity = gunVelocity + direction.Normalized() * speed;
        var currentMapVelocity = Physics.GetMapLinearVelocity(uid, physics);
        var finalLinear = physics.LinearVelocity + targetMapVelocity - currentMapVelocity;
        Physics.SetLinearVelocity(uid, finalLinear, body: physics);

        var projectile = EnsureComp<ProjectileComponent>(uid);
        projectile.Weapon = gunUid;
        var shooter = user ?? gunUid;
        if (shooter != null)
            Projectiles.SetShooter(uid, projectile, shooter.Value);

        Physics.UpdateIsPredicted(uid, physics); // Trauma - predict this shit

        TransformSystem.SetWorldRotationNoLerp/* KS14: SetWorldRotation -> NoLerp, a fresh projectile visibly turned from 0 */(uid, direction.ToWorldAngle() + projectile.Angle);

        if (user is { } userUid)
        {
            var ev = new PlayerShotProjectileEvent(uid, userUid);
            RaiseLocalEvent(ref ev);
        }
        // </Trauma>
    }

    protected abstract void Popup(string message, EntityUid? uid, EntityUid? user);

    /// <summary>
    /// Call this whenever the ammo count for a gun changes.
    /// </summary>
    protected virtual void UpdateAmmoCount(EntityUid uid, bool prediction = true) { }

    protected void SetCartridgeSpent(EntityUid uid, CartridgeAmmoComponent cartridge, bool spent)
    {
        if (cartridge.Spent != spent)
            DirtyField(uid, cartridge, nameof(CartridgeAmmoComponent.Spent));

        cartridge.Spent = spent;
        Appearance.SetData(uid, AmmoVisuals.Spent, spent);

        if (!cartridge.MarkSpentAsTrash)
            return;

        if (spent)
            TagSystem.AddTag(uid, TrashTag);
        else
            TagSystem.RemoveTag(uid, TrashTag);
    }

    /// <summary>
    /// Drops a single cartridge / shell
    /// </summary>
    protected void EjectCartridge(
        System.Random rand, // Trauma - predicted random instance for the gun
        EntityUid entity,
        Angle? angle = null,
        bool playSound = true,
        EntityUid? user = null) // KS14 - user, for prediction
    {
        // TODO: Sound limit version.
        // <Trauma> - use random from params
        var offsetPos = rand.NextAngle().RotateVec(new Vector2(rand.NextFloat(0, EjectOffset), 0));
        var xform = Transform(entity);

        var coordinates = xform.Coordinates;
        coordinates = coordinates.Offset(offsetPos);

        TransformSystem.SetLocalRotation(entity, rand.NextAngle(), xform);
        // </Trauma>
        TransformSystem.SetCoordinates(entity, xform, coordinates);
        TransformSystem.AttachToGridOrMap(entity, xform);

        // decides direction the casing ejects and only when not cycling
        if (angle != null)
        {
            var ejectAngle = angle.Value;
            ejectAngle += 3.7f; // 212 degrees; casings should eject slightly to the right and behind of a gun
            ThrowingSystem.TryThrow(entity, ejectAngle.ToVec().Normalized() / 100, 5f);
        }
        if (playSound && TryComp<CartridgeAmmoComponent>(entity, out var cartridge))
        {
            // KS14: Predicted
            Audio.PlayPredicted(cartridge.EjectSound, entity, user: user, AudioParams.Default.WithVariation(SharedContentAudioSystem.DefaultVariation).WithVolume(-1f));
        }

        // KS14 start
        if (TryComp<_KS14.NightVision.PhosphorNightVisionGlowComponent>(entity, out var glowComponent))
        {
            glowComponent.StartTime = Timing.CurTime;
            Dirty(entity, glowComponent);
        }

        var ejectedEvent = new _KS14.Despawn.KsCartridgeEjectedEvent(entity);
        RaiseLocalEvent(ref ejectedEvent);
        // KS14 end
    }

    protected IShootable EnsureShootable(EntityUid uid)
    {
        if (TryComp<CartridgeAmmoComponent>(uid, out var cartridge))
            return cartridge;

        if (TryComp<HitscanAmmoComponent>(uid, out var hitscanAmmo))
            return hitscanAmmo;

        return EnsureComp<AmmoComponent>(uid);
    }

    protected void RemoveShootable(EntityUid uid)
    {
        RemCompDeferred<CartridgeAmmoComponent>(uid);
        RemCompDeferred<AmmoComponent>(uid);
    }

    protected void MuzzleFlash(EntityUid gun, AmmoComponent component, Angle worldAngle, EntityUid? user = null)
    {
        var attemptEv = new GunMuzzleFlashAttemptEvent();
        RaiseLocalEvent(gun, ref attemptEv);
        if (attemptEv.Cancelled)
            return;

        var sprite = component.MuzzleFlash;

        if (sprite == null)
            return;

        var ev = new MuzzleFlashEvent(GetNetEntity(gun), sprite, component.DetachedMuzzleFlash /* STDA14 */, worldAngle);
        CreateEffect(gun, ev, user);
    }

    public void CauseImpulse(EntityCoordinates fromCoordinates, EntityCoordinates toCoordinates, Entity<PhysicsComponent> user)
    {
        var fromMap = TransformSystem.ToMapCoordinates(fromCoordinates).Position;
        var toMap = TransformSystem.ToMapCoordinates(toCoordinates).Position;
        var shotDirection = (toMap - fromMap).Normalized();

        const float impulseStrength = 25.0f;
        var impulseVector = shotDirection * impulseStrength;
        Physics.ApplyLinearImpulse(user, -impulseVector, body: user.Comp);
    }

    public void RefreshModifiers(Entity<GunComponent?> gun)
    {
        if (!Resolve(gun, ref gun.Comp))
            return;

        var comp = gun.Comp;
        var ev = new GunRefreshModifiersEvent(
            (gun, comp),
            comp.SoundGunshot,
            comp.CameraRecoilScalar,
            comp.AngleIncrease,
            comp.AngleDecay,
            comp.MaxAngle,
            comp.MinAngle,
            comp.ShotsPerBurst,
            comp.FireRate,
            comp.ProjectileSpeed
        );

        RaiseLocalEvent(gun, ref ev);

        // KS14 start: whoever holds the gun in a hand may modify it too (perk buffs); they refresh it as they gain or
        //      lose a say. Only a hand: a gun in a pocket, a belt or a pneumatic cannon isn't being fired by its owner
        if (Containers.TryGetContainingContainer(gun.Owner, out var ksHolderContainer) &&
            _hands.IsHolding(ksHolderContainer.Owner, gun.Owner))
            RaiseLocalEvent(ksHolderContainer.Owner, ref ev);

        KsClampSpread(ref ev); // a wield bonus could take the angles below zero
        // KS14 end

        if (comp.SoundGunshotModified != ev.SoundGunshot)
        {
            comp.SoundGunshotModified = ev.SoundGunshot;
            DirtyField(gun, nameof(GunComponent.SoundGunshotModified));
        }

        if (!MathHelper.CloseTo(comp.CameraRecoilScalarModified, ev.CameraRecoilScalar))
        {
            comp.CameraRecoilScalarModified = ev.CameraRecoilScalar;
            DirtyField(gun, nameof(GunComponent.CameraRecoilScalarModified));
        }

        if (!comp.AngleIncreaseModified.EqualsApprox(ev.AngleIncrease))
        {
            comp.AngleIncreaseModified = ev.AngleIncrease;
            DirtyField(gun, nameof(GunComponent.AngleIncreaseModified));
        }

        if (!comp.AngleDecayModified.EqualsApprox(ev.AngleDecay))
        {
            comp.AngleDecayModified = ev.AngleDecay;
            DirtyField(gun, nameof(GunComponent.AngleDecayModified));
        }

        if (!comp.MaxAngleModified.EqualsApprox(ev.MaxAngle))
        {
            comp.MaxAngleModified = ev.MaxAngle;
            DirtyField(gun, nameof(GunComponent.MaxAngleModified));
        }

        if (!comp.MinAngleModified.EqualsApprox(ev.MinAngle))
        {
            comp.MinAngleModified = ev.MinAngle;
            DirtyField(gun, nameof(GunComponent.MinAngleModified));
        }

        if (comp.ShotsPerBurstModified != ev.ShotsPerBurst)
        {
            comp.ShotsPerBurstModified = ev.ShotsPerBurst;
            DirtyField(gun, nameof(GunComponent.ShotsPerBurstModified));
        }

        if (!MathHelper.CloseTo(comp.FireRateModified, ev.FireRate))
        {
            comp.FireRateModified = ev.FireRate;
            DirtyField(gun, nameof(GunComponent.FireRateModified));
        }

        if (!MathHelper.CloseTo(comp.ProjectileSpeedModified, ev.ProjectileSpeed))
        {
            comp.ProjectileSpeedModified = ev.ProjectileSpeed;
            DirtyField(gun, nameof(GunComponent.ProjectileSpeedModified));
        }
    }

    protected abstract void CreateEffect(EntityUid gunUid, MuzzleFlashEvent message, EntityUid? user = null);

    /// <summary>
    /// Trauma - made concrete, only played by client.
    /// All callers are predicted so anyone in PVS range would already play it locally anyway.
    /// </summary>
    public void PlayImpactSound(EntityUid otherEntity, DamageSpecifier? modifiedDamage, SoundSpecifier? weaponSound, bool forceWeaponSound, bool once = false /* KS14: added param, see KsPlayImpactAudio */)
    {
        if (_netManager.IsServer)
            return;

        DebugTools.Assert(!Deleted(otherEntity), "Impact sound entity was deleted");

        // Like projectiles and melee,
        // 1. Entity specific sound
        // 2. Ammo's sound
        // 3. Nothing
        if (!forceWeaponSound && modifiedDamage != null && modifiedDamage.GetTotal() > 0 && TryComp<RangedDamageSoundComponent>(otherEntity, out var rangedSound))
        {
            var type = SharedMeleeWeaponSystem.GetHighestDamageSound(modifiedDamage, ProtoMan);

            if (type != null && rangedSound.SoundTypes?.TryGetValue(type, out var damageSoundType) == true)
            {
                KsPlayImpactAudio/* KS14: Audio.PlayLocal -> */(damageSoundType, otherEntity, AudioParams.Default.WithVariation(MeleeSoundSystem.KsGetPitchVariation(damageSoundType) /* KS14: was DamagePitchVariation */), once);
                return;
            }
            if (type != null && rangedSound.SoundGroups?.TryGetValue(type, out var damageSoundGroup) == true)
            {
                KsPlayImpactAudio/* KS14: Audio.PlayLocal -> */(damageSoundGroup, otherEntity, AudioParams.Default.WithVariation(MeleeSoundSystem.KsGetPitchVariation(damageSoundGroup) /* KS14: was DamagePitchVariation */), once);
                return;
            }
        }

        KsPlayImpactAudio/* KS14: Audio.PlayLocal -> */(weaponSound, otherEntity, null, once);
    }

    /// <summary>
    /// Used for animated effects on the client.
    /// </summary>
    [Serializable, NetSerializable]
    public sealed class HitscanEvent : EntityEventArgs
    {
        public List<(NetCoordinates coordinates, Angle angle, SpriteSpecifier Sprite, float Distance)> Sprites = [];
    }

    /// <summary>
    /// Get the ammo count for a given EntityUid. Can be a firearm or magazine.
    /// </summary>
    public int GetAmmoCount(EntityUid uid)
    {
        var ammoEv = new GetAmmoCountEvent();
        RaiseLocalEvent(uid, ref ammoEv);
        return ammoEv.Count;
    }

    /// <summary>
    /// Get the ammo capacity for a given EntityUid. Can be a firearm or magazine.
    /// </summary>
    public int GetAmmoCapacity(EntityUid uid)
    {
        var ammoEv = new GetAmmoCountEvent();
        RaiseLocalEvent(uid, ref ammoEv);
        return ammoEv.Capacity;
    }

    public override void Update(float frameTime)
    {
        UpdateBattery(frameTime);
        UpdateBallistic(frameTime);
    }
}

/// <summary>
///     Raised directed on the gun before firing to see if the shot should go through.
/// </summary>
/// <remarks>
///     Handling this in server exclusively will lead to mispredicts.
/// </remarks>
/// <param name="User">The user that attempted to fire this gun.</param>
/// <param name="Cancelled">Set this to true if the shot should be cancelled.</param>
/// <param name="ThrowItems">Set this to true if the ammo shouldn't actually be fired, just thrown.</param>
[ByRefEvent]
public record struct AttemptShootEvent(EntityUid User, string? Message, bool Cancelled = false, bool ThrowItems = false);

/// <summary>
///     Raised directed on the gun after firing.
/// </summary>
/// <param name="User">The user that fired this gun.</param>
[ByRefEvent]
public record struct GunShotEvent(EntityUid User, List<(EntityUid? Uid, IShootable Shootable)> Ammo, EntityCoordinates FromCoordinates /* KS14 Addition */, EntityCoordinates ToCoordinates /* KS14 Addition */);

/// <summary>
/// Raised on an entity after firing a gun to see if any components or systems would allow this entity to be pushed
/// by the gun they're firing. If true, GunSystem will create an impulse on our entity.
/// </summary>
[ByRefEvent]
public record struct ShooterImpulseEvent()
{
    public bool Push;
};

public enum EffectLayers : byte
{
    Unshaded,
}

[Serializable, NetSerializable]
public enum AmmoVisuals : byte
{
    Spent,
    AmmoCount,
    AmmoMax,
    HasAmmo, // used for generic visualizers. c# stuff can just check ammocount != 0
    MagLoaded,
    BoltClosed,
}
