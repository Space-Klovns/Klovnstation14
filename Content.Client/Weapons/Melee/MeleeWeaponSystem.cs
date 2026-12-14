using System.Linq;
using Content.Client.Gameplay;
using Content.Shared.CCVar;
using Content.Shared._KS14.Weapons.Melee; // KS14
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components; // KS14
using Content.Shared.Effects;
using Content.Shared.Hands.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.StatusEffect;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Components;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.State;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Client.Weapons.Melee;

public sealed partial class MeleeWeaponSystem : SharedMeleeWeaponSystem
{
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IStateManager _stateManager = default!;
    [Dependency] private AnimationPlayerSystem _animation = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private SharedColorFlashEffectSystem _color = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private Content.Client._KS14.Weapons.Melee.KsHoldOutMeleeSystem _holdOutMelee = default!; // KS14
    [Dependency] private KsSweepComboSystem _ksSweepCombo = default!; // KS14
    [Dependency] private Content.Client._KS14.Weapons.Melee.KsSweepComboVisualsSystem _ksSweepVisuals = default!; // KS14

    /// <summary>
    /// KS14: the sweep-combo weapon whose wide swing is held now, to swing when it is let go.
    /// </summary>
    private EntityUid? _ksSweepHeld;

    private const string MeleeLungeKey = "melee-lunge";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<MeleeLungeEvent>(OnMeleeLunge);
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        UpdateEffects();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!Timing.IsFirstTimePredicted)
            return;

        var entityNull = _player.LocalEntity;

        if (entityNull == null)
            return;

        var entity = entityNull.Value;

        if (!TryGetWeapon(entity, out var weaponUid, out var weapon))
            return;

        if (!CombatMode.IsInCombatMode(entity) || !Blocker.CanAttack(entity, weapon: (weaponUid, weapon), pure: true /* KS14: added arg, runs every frame */))
        {
            weapon.Attacking = false;
            _ksSweepHeld = null; // KS14: a held sweep is dropped, not swung later
            return;
        }

        var useDown = _inputSystem.CmdStates.GetState(EngineKeyFunctions.Use);
        var altDown = _inputSystem.CmdStates.GetState(EngineKeyFunctions.UseSecondary);

        if (weapon.AutoAttack || useDown != BoundKeyState.Down && altDown != BoundKeyState.Down /* KS14: removed hold-to-attack cvar, free autoclicker */)
        {
            if (weapon.Attacking)
            {
                RaisePredictiveEvent(new StopAttackEvent(GetNetEntity(weaponUid)));
            }
        }

        if (weapon.Attacking || weapon.NextAttack > Timing.CurTime)
        {
            return;
        }

        // TODO using targeted actions while combat mode is enabled should NOT trigger attacks.

        var mousePos = _eyeManager.PixelToMap(_inputManager.MouseScreenPosition);

        if (mousePos.MapId == MapId.Nullspace)
        {
            return;
        }

        EntityCoordinates coordinates;

        if (Maps.TryFindGridAt(mousePos, out var gridUid, out _))
        {
            coordinates = TransformSystem.ToCoordinates(gridUid, mousePos);
        }
        else
        {
            coordinates = TransformSystem.ToCoordinates(_map.GetMap(mousePos.MapId), mousePos);
        }

        // If the gun has AltFireComponent, it can be used to attack.
        if (TryComp<GunComponent>(weaponUid, out var gun) && gun.UseKey
            && !HasComp<Content.Shared._KS14.Weapons.Ranged.KsGunFiresOutOfCombatComponent>(weaponUid) /* KS14: fires out of combat mode, so it can melee in it */)
        {
            if (!TryComp<AltFireMeleeComponent>(weaponUid, out var altFireComponent) || altDown != BoundKeyState.Down)
                return;

            switch (altFireComponent.AttackType)
            {
                case AltFireAttackType.Light:
                    ClientLightAttack(entity, mousePos, coordinates, weaponUid, weapon);
                    break;

                case AltFireAttackType.Heavy:
                    ClientHeavyAttack(entity, coordinates, weaponUid, weapon);
                    break;

                case AltFireAttackType.Disarm:
                    ClientDisarm(entity, mousePos, coordinates);
                    break;
            }

            return;
        }

        // KS14 start: a sweep-combo weapon's wide swing is held, and swings from where it was pressed when let go
        if (HasComp<KsSweepComboComponent>(weaponUid))
        {
            if (altDown == BoundKeyState.Down)
            {
                if (_ksSweepHeld != weaponUid)
                {
                    _ksSweepHeld = weaponUid;
                    RaisePredictiveEvent(new KsSweepStartEvent(GetNetEntity(weaponUid), GetNetCoordinates(coordinates)));
                }

                return;
            }

            if (_ksSweepHeld == weaponUid)
            {
                _ksSweepHeld = null;
                ClientHeavyAttack(entity, coordinates, weaponUid, weapon);
                return;
            }
        }
        // KS14 end

        // Heavy attack.
        if (altDown == BoundKeyState.Down)
        {
            // If it's an unarmed attack then do a disarm
            if (weapon.AltDisarm && (weaponUid == entity || HasComp<Content.Shared._KS14.ShoveWeapon.KsShoveWeaponComponent>(weaponUid) /* KS14: held items that shove */))
            {
                ClientDisarm(entity, mousePos, coordinates);
                return;
            }

            ClientHeavyAttack(entity, coordinates, weaponUid, weapon);
            return;
        }

        // KS14 start: weapons held out hit whatever is along them
        if (useDown == BoundKeyState.Down && HasComp<KsHoldOutMeleeComponent>(weaponUid))
        {
            ClientHoldOutAttack(entity, mousePos, coordinates, weaponUid, weapon);
            return;
        }
        // KS14 end

        // Light attack
        if (useDown == BoundKeyState.Down)
            ClientLightAttack(entity, mousePos, coordinates, weaponUid, weapon);
    }

    protected override bool InRange(EntityUid user, EntityUid target, float range, ICommonSession? session)
    {
        var xform = Transform(target);
        var targetCoordinates = xform.Coordinates;
        var targetLocalAngle = xform.LocalRotation;

        return Interaction.InRangeUnobstructed(user, target, targetCoordinates, targetLocalAngle, range, overlapCheck: false);
    }

    protected override void DoDamageEffect(List<EntityUid> targets, EntityUid? user, TransformComponent targetXform)
    {
        // Server never sends the event to us for predictiveeevent.
        _color.RaiseEffect(Color.Red, targets, Filter.Local());
    }

    /// <summary>
    /// Raises a heavy attack event with the relevant attacked entities.
    /// This is to avoid lag effecting the client's perspective too much.
    /// </summary>
    private void ClientHeavyAttack(EntityUid user, EntityCoordinates coordinates, EntityUid meleeUid, MeleeWeaponComponent component)
    {
        // Only run on first prediction to avoid the potential raycast entities changing.
        if (!TryComp(user, out TransformComponent? userXform) ||
            !Timing.IsFirstTimePredicted)
        {
            return;
        }

        var targetMap = TransformSystem.ToMapCoordinates(coordinates);

        if (targetMap.MapId != userXform.MapID)
            return;

        var userPos = TransformSystem.GetWorldPosition(userXform);
        var direction = targetMap.Position - userPos;
        var distance = MathF.Min(component.Range, direction.Length());

        // This should really be improved. GetEntitiesInArc uses pos instead of bounding boxes.
        // Server will validate it with InRangeUnobstructed.
        // KS14 start: a held sweep hits everything between where it started and where it is let go
        /*
        var entities = GetNetEntityList(ArcRayCast(userPos, direction.ToWorldAngle(), component.Angle, distance, userXform.MapID, user).ToList());
        */
        var arcAngle = direction.ToWorldAngle();
        var arcWidth = component.Angle;

        if (_ksSweepCombo.TryGetSweep(meleeUid, arcAngle, out var sweepCentre, out var sweepArc))
        {
            arcAngle = sweepCentre;
            arcWidth = new Angle(Math.Abs(sweepArc.Theta));
            distance = component.Range;
        }

        var entities = GetNetEntityList(ArcRayCast(userPos, arcAngle, arcWidth, distance, userXform.MapID, user).ToList());
        // KS14 end
        RaisePredictiveEvent(new HeavyAttackEvent(GetNetEntity(meleeUid), entities.GetRange(0, Math.Min(MaxTargets, entities.Count)), GetNetCoordinates(coordinates)));
    }

    private void ClientDisarm(EntityUid attacker, MapCoordinates mousePos, EntityCoordinates coordinates)
    {
        EntityUid? target = null;

        if (_stateManager.CurrentState is GameplayStateBase screen)
            target = screen.GetClickedEntity(mousePos);

        RaisePredictiveEvent(new DisarmAttackEvent(GetNetEntity(target), GetNetCoordinates(coordinates)));
    }

    private void ClientLightAttack(EntityUid attacker, MapCoordinates mousePos, EntityCoordinates coordinates, EntityUid weaponUid, MeleeWeaponComponent meleeComponent)
    {
        var attackerPos = TransformSystem.GetMapCoordinates(attacker);

        if (mousePos.MapId != attackerPos.MapId || (attackerPos.Position - mousePos.Position).Length() > meleeComponent.Range)
            return;

        EntityUid? target = null;

        if (_stateManager.CurrentState is GameplayStateBase screen)
            target = screen.GetClickedEntity(mousePos);

        // Don't light-attack if interaction will be handling this instead
        if (Interaction.CombatModeCanHandInteract(attacker, target))
            return;

        RaisePredictiveEvent(new LightAttackEvent(GetNetEntity(target), GetNetEntity(weaponUid), GetNetCoordinates(coordinates)));
    }

    // KS14 start
    /// <summary>
    /// Light-attacks the first damageable thing along a held-out weapon, towards the cursor however far it is.
    /// The server still checks the target is in range and sight.
    /// </summary>
    private void ClientHoldOutAttack(EntityUid attacker, MapCoordinates mousePos, EntityCoordinates coordinates, EntityUid weaponUid, MeleeWeaponComponent meleeComponent)
    {
        var attackerPos = TransformSystem.GetMapCoordinates(attacker);

        if (mousePos.MapId != attackerPos.MapId)
            return;

        var direction = mousePos.Position - attackerPos.Position;

        if (direction.LengthSquared() <= 0f)
            return;

        EntityUid? target = null;

        foreach (var hit in ArcRayCast(attackerPos.Position, direction.ToWorldAngle(), Angle.Zero, meleeComponent.Range, attackerPos.MapId, attacker))
        {
            if (!HasComp<DamageableComponent>(hit))
                continue;

            target = hit;
            break;
        }

        RaisePredictiveEvent(new LightAttackEvent(GetNetEntity(target), GetNetEntity(weaponUid), GetNetCoordinates(coordinates)));
    }
    // KS14 end

    private void OnMeleeLunge(MeleeLungeEvent ev)
    {
        var ent = GetEntity(ev.Entity);
        var entWeapon = GetEntity(ev.Weapon);

        // Entity might not have been sent by PVS.
        if (Exists(ent) && Exists(entWeapon))
            DoLunge(ent, entWeapon, ev.Angle, ev.LocalPos, ev.Animation);
    }
}
