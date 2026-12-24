using System.Numerics;
using Content.Client.Animations;
using Content.Client.Gameplay;
using Content.Client.Items;
using Content.Client.Weapons.Ranged.Components;
using Content.Shared.Camera;
using Content.Shared.CCVar;
using Content.Shared.CombatMode;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Shared.Animations;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared.Mech.Components; // Goobstation
using SharedGunSystem = Content.Shared.Weapons.Ranged.Systems.SharedGunSystem;
using TimedDespawnComponent = Robust.Shared.Spawners.TimedDespawnComponent;

namespace Content.Client.Weapons.Ranged.Systems;

public sealed partial class GunSystem : SharedGunSystem
{
    [Dependency] private AnimationPlayerSystem _animPlayer = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IStateManager _state = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private Robust.Client.Timing.IClientGameTiming _ksClientTiming = default!; // KS14

    /// <summary>
    ///     KS14: the latest a flash may turn up after its shot and still be shown. See <see cref="CreateEffect"/>.
    /// </summary>
    private static readonly TimeSpan KsMaxFlashLateness = TimeSpan.FromSeconds(0.25);
    [Dependency] private SpriteSystem _sprite = default!;

    public static readonly EntProtoId HitscanProto = "HitscanEffect";

    public bool SpreadOverlay
    {
        get => _spreadOverlay;
        set
        {
            if (_spreadOverlay == value)
                return;

            _spreadOverlay = value;

            if (_spreadOverlay)
            {
                _overlayManager.AddOverlay(new GunSpreadOverlay(
                    EntityManager,
                    _eyeManager,
                    Timing,
                    _inputManager,
                    _player,
                    this,
                    TransformSystem));
            }
            else
            {
                _overlayManager.RemoveOverlay<GunSpreadOverlay>();
            }
        }
    }

    private bool _spreadOverlay;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        SubscribeLocalEvent<AmmoCounterComponent, ItemStatusCollectMessage>(OnAmmoCounterCollect);
        SubscribeAllEvent<MuzzleFlashEvent>(OnMuzzleFlash);

        // Plays animated effects on the client.
        SubscribeAllEvent<HitscanEvent>(OnHitscan); // Trauma - all instead of network

        InitializeMagazineVisuals();
        InitializeSpentAmmo();
    }


    private void OnMuzzleFlash(MuzzleFlashEvent args)
    {
        var gunUid = GetEntity(args.Uid);

        CreateEffect(gunUid, args, gunUid);
    }

    private void OnHitscan(HitscanEvent ev)
    {
        // ALL I WANT IS AN ANIMATED EFFECT

        // TODO EFFECTS
        // This is very jank
        // because the effect consists of three unrelatd entities, the hitscan beam can be split appart.
        // E.g., if a grid rotates while part of the beam is parented to the grid, and part of it is parented to the map.
        // Ideally, there should only be one entity, with one sprite that has multiple layers
        // Or at the very least, have the other entities parented to the same entity to make sure they stick together.
        foreach (var a in ev.Sprites)
        {
            if (a.Sprite is not SpriteSpecifier.Rsi rsi)
                continue;

            var coords = GetCoordinates(a.coordinates);

            if (!TryComp(coords.EntityId, out TransformComponent? relativeXform))
                continue;

            var ent = Spawn(HitscanProto, coords);
            var sprite = Comp<SpriteComponent>(ent);

            var xform = Transform(ent);
            var targetWorldRot = a.angle + _xform.GetWorldRotation(relativeXform);
            var delta = targetWorldRot - _xform.GetWorldRotation(xform);
            _xform.SetLocalRotationNoLerp(ent, xform.LocalRotation + delta, xform);

            sprite[EffectLayers.Unshaded].AutoAnimated = false;
            _sprite.LayerSetSprite((ent, sprite), EffectLayers.Unshaded, rsi);
            _sprite.LayerSetRsiState((ent, sprite), EffectLayers.Unshaded, rsi.RsiState);
            _sprite.SetScale((ent, sprite), new Vector2(a.Distance, 1f));
            sprite[EffectLayers.Unshaded].Visible = true;

            var anim = new Animation()
            {
                Length = TimeSpan.FromSeconds(0.48f),
                AnimationTracks =
                {
                    new AnimationTrackSpriteFlick()
                    {
                        LayerKey = EffectLayers.Unshaded,
                        KeyFrames =
                        {
                            new AnimationTrackSpriteFlick.KeyFrame(rsi.RsiState, 0f),
                        }
                    }
                }
            };

            _animPlayer.Play(ent, anim, "hitscan-effect");
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!Timing.IsFirstTimePredicted)
            return;

        var entityNull = _player.LocalEntity;

        if (entityNull == null || !TryComp<CombatModeComponent>(entityNull, out var combat) /* KS14: combat mode checked once the gun is known */)
        {
            return;
        }

        var entity = entityNull.Value;

        if (TryComp<Content.Shared.Vehicle.Components.VehicleOperatorComponent>(entity, out var vehicleOperator) && // KS14: MechPilot -> VehicleOperator
            vehicleOperator.Vehicle is { } mechUid && HasComp<MechComponent>(mechUid)) // Goobstation
            entity = mechUid;

        if (!KsTryGetAimedGun(entityNull.Value, ref entity, out var gun) /* KS14: TryGetGun(entity, out var gun) -> also a gun the player controls, aimed in its frame, see KsGetControlledGunEvent */)
        {
            return;
        }

        var useKey = gun.Comp.UseKey ? EngineKeyFunctions.Use : EngineKeyFunctions.UseSecondary;

        // KS14 start: some guns fire out of combat mode instead
        if (KsCombatModeBlocksFire(gun, entityNull.Value, combat.IsInCombatMode, _inputSystem.CmdStates.GetState(useKey) == BoundKeyState.Down))
        {
            if (gun.Comp.ShotCounter != 0)
                RaisePredictiveEvent(new RequestStopShootEvent { Gun = GetNetEntity(gun) });
            return;
        }
        // KS14 end

        if (_inputSystem.CmdStates.GetState(useKey) != BoundKeyState.Down && !gun.Comp.BurstActivated)
        {
            if (gun.Comp.ShotCounter != 0)
                RaisePredictiveEvent(new RequestStopShootEvent { Gun = GetNetEntity(gun) });
            return;
        }

        if (gun.Comp.NextFire > Timing.CurTime)
            return;

        var mousePos = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);

        if (mousePos.MapId == MapId.Nullspace)
        {
            if (gun.Comp.ShotCounter != 0)
                RaisePredictiveEvent(new RequestStopShootEvent { Gun = GetNetEntity(gun) });

            return;
        }

        // Define target coordinates relative to gun entity, so that network latency on moving grids doesn't fuck up the target location.
        var coordinates = TransformSystem.ToCoordinates(entity, mousePos);

        NetEntity? target = null;
        if (_state.CurrentState is GameplayStateBase screen)
            target = GetNetEntity(screen.GetClickedEntity(KsGetPushedAim(gun, entity, mousePos) /* KS14: mousePos -> where recoil has pushed the aim */));

        Log.Debug($"Sending shoot request tick {Timing.CurTick} / {Timing.CurTime}");


        RaisePredictiveEvent(new RequestShootEvent
        {
            Target = target,
            Coordinates = GetNetCoordinates(coordinates),
            Gun = GetNetEntity(gun),
            Continuous = false /* KS14: _cfg.GetCVar(CCVars.ControlHoldToAttackRanged) -> false, free autoclicker */
        });
    }

    // Trauma - predicted Shoot

    // Trauma - override virtual protected method
    protected override void Recoil(EntityUid? user, Vector2 recoil, float recoilScalar)
    {
        if (!Timing.IsFirstTimePredicted || user == null || recoil == Vector2.Zero || recoilScalar == 0)
            return;

        _recoil.KickCamera(user.Value, recoil.Normalized() * 0.5f * recoilScalar);
    }

    protected override void Popup(string message, EntityUid? uid, EntityUid? user)
    {
        if (uid == null || user == null || !Timing.IsFirstTimePredicted)
            return;

        PopupSystem.PopupEntity(message, uid.Value, user.Value);
    }

    protected override void CreateEffect(EntityUid gunUid, MuzzleFlashEvent message, EntityUid? tracked = null)
    {
        // KS14 start: "ghost shots". A flash that turns up long after its shot is a flash of nothing, so it is not shown.
        //
        //      What was seen: after a big NPC gunfight, guns kept flashing for seconds - from NPCs that had stopped, from
        //      bodies, from guns lying on the floor - with no sound and no bullet, each at the angle that gun had last fired
        //      at. These were the fight's own shots, arriving late. The server sent each one once, at the time; nothing
        //      replayed them.
        //
        //      Why they are late: a muzzle flash is a network event (MsgEntity), sent ReliableOrdered, so it waits behind
        //      everything else sent that way. The shot's sound and bullet are entities, and come with the game state, which
        //      does not wait. So when the reliable stream backs up, the sound plays and the bullet flies on time, and the
        //      flash plays whenever it gets here - on the gun, wherever the gun is by then.
        //
        //      What backs it up, as far as anyone has found: in a DEBUG build of the engine, the server sends every physics
        //      raycast to every client, for the debug ray overlay (Robust.Server/Debugging/DebugRayDrawingSystem, fed from
        //      SharedPhysicsSystem.Queries' IntersectRay; both #if DEBUG), whether or not anyone has the overlay on. NPCs
        //      raycast constantly to aim. One short test fight between eight NPCs sent 3,093 of those against 89 muzzle
        //      flashes. Release builds send none. It was also reported on remote servers, so something may do the same there.
        //      The engine is upstream's, so it is left alone; this check copes with any cause.
        //
        //      How "late" is told: the server stamps each flash with the tick it was fired on (MuzzleFlashEvent.FiredAt).
        //      The client applies the game state for a tick at LastRealTick, and plays a message for that tick at the same
        //      time; one that comes in after (ClientEntityManager.HandleEntityNetworkMessage, which plays a message for a past
        //      tick at once) is late by how far LastRealTick has got past it. KsGhostShotTest covers it.
        //
        //      Laser tracers (HitscanEvent), hit flashes (ColorFlashEffectEvent) and impact effects are sent the same way, and
        //      could turn up late in the same way.
        var tooLate = message.FiredAt != GameTick.Zero &&
            (int) _ksClientTiming.LastRealTick.Value - (int) message.FiredAt.Value > KsMaxFlashLateness.TotalSeconds * Timing.TickRate;

        if (tooLate)
            return;
        // KS14 end

        if (!Timing.IsFirstTimePredicted)
            return;

        // EntityUid check added to stop throwing exceptions due to https://github.com/space-wizards/space-station-14/issues/28252
        // TODO: Check to see why invalid entities are firing effects.
        if (gunUid == EntityUid.Invalid)
        {
            Log.Debug($"Invalid Entity sent MuzzleFlashEvent (proto: {message.Prototype}, gun: {ToPrettyString(gunUid)})");
            return;
        }

        var gunXform = Transform(gunUid);
        var gridUid = gunXform.GridUid;
        EntityCoordinates coordinates;

        if (TryComp(gridUid, out MapGridComponent? mapGrid))
        {
            coordinates = new EntityCoordinates(gridUid.Value, _maps.LocalToGrid(gridUid.Value, mapGrid, gunXform.Coordinates));
        }
        else if (gunXform.MapUid != null)
        {
            coordinates = new EntityCoordinates(gunXform.MapUid.Value, TransformSystem.GetWorldPosition(gunXform));
        }
        else
        {
            return;
        }

        var ent = Spawn(message.Prototype, coordinates);
        TransformSystem.SetWorldRotationNoLerp(ent, message.Angle);

        if (tracked != null)
        {
            var track = EnsureComp<TrackUserComponent>(ent);
            track.User = tracked;
            track.Offset = Vector2.UnitX / 2f;
        }

        // STDA14: Separated muzzle animation code into GunSystem.Stda14.DoMuzzleEffect
        var lifetime = 0.4f;

        // STDA14 start
        DoMuzzleEffect(gunUid, ent, lifetime);
        if (message.DetachedPrototype is { } detachedPrototype)
        {
            var detachedEnt = SpawnAtPosition(detachedPrototype, coordinates);
            TransformSystem.SetWorldRotationNoLerp(detachedEnt, message.Angle);

            DoMuzzleEffect(gunUid, detachedEnt, lifetime);
        }
        // STDA14 end


        if (!TryComp(gunUid, out PointLightComponent? light))
        {
            light = Factory.GetComponent<PointLightComponent>();
            light.NetSyncEnabled = false;
            AddComp(gunUid, light);
        }

        Lights.SetEnabled(gunUid, true, light);
        Lights.SetRadius(gunUid, 2f, light);
        Lights.SetColor(gunUid, Color.FromHex("#cc8e2b"), light);
        Lights.SetEnergy(gunUid, 5f, light);

        var animTwo = new Animation()
        {
            Length = TimeSpan.FromSeconds(lifetime),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(PointLightComponent),
                    Property = nameof(PointLightComponent.Energy),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(5f, 0),
                        new AnimationTrackProperty.KeyFrame(0f, lifetime)
                    }
                },
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(PointLightComponent),
                    Property = nameof(PointLightComponent.AnimatedEnable),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(true, 0),
                        new AnimationTrackProperty.KeyFrame(false, lifetime)
                    }
                }
            }
        };

        var uidPlayer = EnsureComp<AnimationPlayerComponent>(gunUid);

        _animPlayer.Stop(gunUid, uidPlayer, "muzzle-flash-light");
        _animPlayer.Play((gunUid, uidPlayer), animTwo, "muzzle-flash-light");
    }

    // Trauma - predicted PlayImpactSound
}
