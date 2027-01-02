using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Administration.Logs;
using Content.Shared.Audio;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Power;

/// <summary>
///     Switching a <see cref="KsPowerSwitchComponent"/> machine, run by both: the client predicts the switch, its popup,
///         sound and hum, and a power receiver going off or on. What a supplier supplies is the server's
///         (<see cref="OnSwitched"/>), as suppliers are not networked.
/// </summary>
/// <remarks>
///     A receiver is switched through its <c>PowerDisabled</c>, so a machine with a switch should have no other writer
///         of it (a power wire, the stock power verb).
/// </remarks>
public abstract partial class KsSharedPowerSwitchSystem : EntitySystem
{
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedAmbientSoundSystem _ambientSoundSystem = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;
    [Dependency] private ISharedAdminLogManager _adminLogManager = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsPowerSwitchComponent> entity, ref MapInitEvent args)
    {
        Apply(entity);
    }

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsPowerSwitchComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;
        SetOn(entity.AsNullable(), !entity.Comp.On, args.User);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsPowerSwitchComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(entity.Comp.ExamineText, ("on", entity.Comp.On)));
    }

    /// <summary>
    ///     Switches the machine on or off. <paramref name="userUid"/> is whoever did it by hand, null when it was done
    ///         from afar; the popup and sound are predicted for them.
    /// </summary>
    public void SetOn(Entity<KsPowerSwitchComponent?> entity, bool on, EntityUid? userUid = null)
    {
        if (!Resolve(entity.Owner, ref entity.Comp, logMissing: false) || entity.Comp.On == on)
            return;

        entity.Comp.On = on;
        Dirty(entity.Owner, entity.Comp);
        Apply((entity.Owner, entity.Comp));

        var ev = new KsPowerSwitchedEvent(entity.Owner, on);
        RaiseLocalEvent(entity.Owner, ref ev, broadcast: true);

        var popup = on ? entity.Comp.SwitchedOnPopup : entity.Comp.SwitchedOffPopup;
        _popupSystem.PopupEntity(KsPopupMessage.Create(popup, ("machine", entity.Owner)), entity.Owner);
        _audioSystem.PlayPredicted(entity.Comp.SwitchSound, entity.Owner, userUid);

        if (userUid is { } user)
            _adminLogManager.Add(LogType.Action, LogImpact.Medium, $"{ToPrettyString(user):player} switched {ToPrettyString(entity.Owner)} {(on ? "on" : "off")}");
    }

    private void Apply(Entity<KsPowerSwitchComponent> entity)
    {
        // A receiver hums by its power (AmbientOnPowered, say), which the switch only sets; a machine without one, by
        // the switch.
        SharedApcPowerReceiverComponent? receiverComponent = null;
        if (_powerReceiverSystem.ResolveApc(entity.Owner, ref receiverComponent))
            _powerReceiverSystem.SetPowerDisabled(entity.Owner, !entity.Comp.On, receiver: receiverComponent);
        else
            _ambientSoundSystem.SetAmbience(entity.Owner, entity.Comp.On);
        OnSwitched(entity);
    }

    /// <summary>
    ///     The machine's switch was set, or read at map init.
    /// </summary>
    protected virtual void OnSwitched(Entity<KsPowerSwitchComponent> entity)
    {
    }
}

/// <summary>
///     A <see cref="KsPowerSwitchComponent"/> machine was switched, by hand or from afar, and its power set to match.
///         Raised on the machine and broadcast, only when the switch really moved (not at map init), on whichever side
///         ran the switch.
/// </summary>
[ByRefEvent]
public readonly record struct KsPowerSwitchedEvent(EntityUid MachineUid, bool On);
