using Content.Shared._KS14.LaserSight;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Extraction.Hazards;

/// <summary>
///     The turret console and its turrets, run by both so the client predicts using the console: the do-after, the
///         screen, the spoken line and the turrets' lamps and laser sights. What the turrets do about their mode
///         (whom they shoot, whether they work) is the server's alone.
/// </summary>
public abstract partial class SharedKsRaidTurretSystem : EntitySystem
{
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private SharedPointLightSystem _lightSystem = default!;
    [Dependency] private KsLaserSightSystem _laserSightSystem = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] protected EntityQuery<KsRaidTurretComponent> TurretQuery = default!;
    [Dependency] protected EntityQuery<KsRaidTurretConsoleComponent> ConsoleQuery = default!;

    /// <summary>
    ///     Makes the console set the turret, from now on, and sets it to the console's mode.
    /// </summary>
    public void Link(Entity<KsRaidTurretConsoleComponent> console, Entity<KsRaidTurretComponent> turret)
    {
        if (turret.Comp.Console is { } previousConsole && previousConsole != console.Owner)
            Unlink(previousConsole, turret);

        if (!console.Comp.Turrets.Contains(turret.Owner))
        {
            console.Comp.Turrets.Add(turret.Owner);
            Dirty(console);
        }

        turret.Comp.Console = console.Owner;
        Dirty(turret);
        SetTurretMode(turret, console.Comp.Mode);
    }

    /// <summary>
    ///     Takes the turret off the console's list, if it is on it. The turret keeps its mode.
    /// </summary>
    protected void Unlink(EntityUid consoleUid, Entity<KsRaidTurretComponent> turret)
    {
        if (ConsoleQuery.TryComp(consoleUid, out var consoleComponent)
            && consoleComponent.Turrets.Remove(turret.Owner))
        {
            Dirty(consoleUid, consoleComponent);
        }

        if (turret.Comp.Console == consoleUid)
        {
            turret.Comp.Console = null;
            Dirty(turret);
        }
    }

    /// <summary>
    ///     Lets every turret on a console that is going away forget it. They keep their mode.
    /// </summary>
    protected void ReleaseTurrets(Entity<KsRaidTurretConsoleComponent> console)
    {
        foreach (var turretUid in console.Comp.Turrets)
        {
            if (TerminatingOrDeleted(turretUid) || !TurretQuery.TryComp(turretUid, out var turretComponent))
                continue;

            turretComponent.Console = null;
            Dirty(turretUid, turretComponent);
        }

        console.Comp.Turrets.Clear();
    }

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsRaidTurretConsoleComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;

        if (!_powerReceiverSystem.IsPowered(entity.Owner))
        {
            Deny(entity, args.User);
            return;
        }

        if (IsFinal(entity.Comp))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(entity.Comp.FinalLine), entity, args.User, type: PopupType.SmallCaution);
            Deny(entity, args.User);
            return;
        }

        var targetMode = entity.Comp.Mode == KsRaidTurretMode.Armed ? KsRaidTurretMode.Off : KsRaidTurretMode.Armed;
        TryStartDoAfter(entity, args.User, targetMode, entity.Comp.ToggleDelay);
    }

    [SubscribeLocalEvent]
    private void OnGetAlternativeVerbs(Entity<KsRaidTurretConsoleComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess
            || !args.CanInteract
            || entity.Comp.Mode == KsRaidTurretMode.Rogue
            || !_powerReceiverSystem.IsPowered(entity.Owner))
        {
            return;
        }

        var user = args.User;
        var consoleEntity = entity;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(entity.Comp.RogueVerb),
            Act = () => TryStartRogue(consoleEntity, user),
            Priority = -1,
        });
    }

    private void TryStartRogue(Entity<KsRaidTurretConsoleComponent> console, EntityUid user)
    {
        if (console.Comp.Mode == KsRaidTurretMode.Rogue || !_powerReceiverSystem.IsPowered(console.Owner))
            return;

        if (!TryStartDoAfter(console, user, KsRaidTurretMode.Rogue, console.Comp.RogueDelay))
            return;

        // The console says so aloud, and whoever is near hears it begin.
        _popupSystem.PopupEntity(KsPopupMessage.Create(console.Comp.RogueBeginLine), console, type: PopupType.LargeCaution);
        OnRogueOverrideBegin(console);
    }

    private bool TryStartDoAfter(Entity<KsRaidTurretConsoleComponent> console, EntityUid user, KsRaidTurretMode targetMode, TimeSpan delay)
    {
        var doAfter = new DoAfterArgs(EntityManager, user, delay, new KsRaidTurretConsoleDoAfterEvent(targetMode), console, target: console)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
        };

        if (!_doAfterSystem.TryStartDoAfter(doAfter))
            return false;

        // Only the user is told what they are doing.
        var startLine = targetMode switch
        {
            KsRaidTurretMode.Off => console.Comp.StartOffLine,
            KsRaidTurretMode.Rogue => console.Comp.StartRogueLine,
            _ => console.Comp.StartArmedLine,
        };

        _popupSystem.PopupEntity(KsPopupMessage.Create(startLine), console, user);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnDoAfter(Entity<KsRaidTurretConsoleComponent> entity, ref KsRaidTurretConsoleDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        // It may have lost its power while the user worked, or the turrets gone rogue by someone else's hand.
        if (!_powerReceiverSystem.IsPowered(entity.Owner))
        {
            Deny(entity, args.User);
            return;
        }

        if (IsFinal(entity.Comp) || entity.Comp.Mode == args.TargetMode)
            return;

        SetMode(entity, args.TargetMode, args.User);
    }

    /// <summary>
    ///     Sets the console and every turret on it to the mode, with the screen, the sound and the line it speaks.
    ///         Does not ask for power or for the user's patience: that is the console's using, above.
    /// </summary>
    public void SetMode(Entity<KsRaidTurretConsoleComponent> console, KsRaidTurretMode mode, EntityUid? user = null)
    {
        console.Comp.Mode = mode;
        Dirty(console);
        _appearanceSystem.SetData(console.Owner, KsRaidTurretConsoleVisuals.Mode, mode);

        var (line, sound) = mode switch
        {
            KsRaidTurretMode.Off => (console.Comp.OffLine, console.Comp.OffSound),
            KsRaidTurretMode.Rogue => (console.Comp.RogueLine, console.Comp.RogueSound),
            _ => (console.Comp.ArmedLine, console.Comp.ArmedSound),
        };

        _popupSystem.PopupEntity(KsPopupMessage.Create(line), console, type: mode == KsRaidTurretMode.Rogue ? PopupType.LargeCaution : PopupType.Medium);
        _audioSystem.PlayPredicted(sound, console, user);
        _adminLogger.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(user):user} set {ToPrettyString(console):console} to {mode}");

        foreach (var turretUid in console.Comp.Turrets)
        {
            if (TurretQuery.TryComp(turretUid, out var turretComponent))
                SetTurretMode((turretUid, turretComponent), mode);
        }
    }

    /// <summary>
    ///     Sets the turret's mode and what shows it: its lamp (dark when off) and its laser sight, amber or red.
    /// </summary>
    protected void SetTurretMode(Entity<KsRaidTurretComponent> turret, KsRaidTurretMode mode)
    {
        turret.Comp.Mode = mode;
        Dirty(turret);

        var color = mode == KsRaidTurretMode.Rogue ? turret.Comp.RogueColor : turret.Comp.ArmedColor;

        if (_lightSystem.TryGetLight(turret.Owner, out var lightComponent))
        {
            _lightSystem.SetColor(turret.Owner, color, lightComponent);
            _lightSystem.SetEnabled(turret.Owner, mode != KsRaidTurretMode.Off, lightComponent);
        }

        _laserSightSystem.SetColor(turret.Owner, color);

        // It only lights while the turret has a target, which it no longer works on.
        if (mode == KsRaidTurretMode.Off)
            _laserSightSystem.SetEnabled(turret.Owner, false);

        OnTurretModeChanged(turret, mode);
    }

    /// <summary>
    ///     What a turret does about its mode: whom it shoots and whether it works. Server only: the client has neither
    ///         the factions nor the AI.
    /// </summary>
    protected virtual void OnTurretModeChanged(Entity<KsRaidTurretComponent> turret, KsRaidTurretMode mode)
    {
    }

    /// <summary>
    ///     What hears the rogue override begin. Server only.
    /// </summary>
    protected virtual void OnRogueOverrideBegin(Entity<KsRaidTurretConsoleComponent> console)
    {
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidTurretConsoleComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var line = entity.Comp.Mode switch
        {
            KsRaidTurretMode.Off => entity.Comp.ExamineOff,
            KsRaidTurretMode.Rogue => entity.Comp.ExamineRogue,
            _ => entity.Comp.ExamineArmed,
        };

        args.PushMarkup(Loc.GetString(line));
    }

    private static bool IsFinal(KsRaidTurretConsoleComponent console)
    {
        return console.Mode == KsRaidTurretMode.Rogue && console.RogueIsFinal;
    }

    private void Deny(Entity<KsRaidTurretConsoleComponent> console, EntityUid user)
    {
        _audioSystem.PlayPredicted(console.Comp.DeniedSound, console, user);
    }
}
