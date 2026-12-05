using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared._KS14.LaserSight;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Tools.Systems;
using Robust.Shared.Audio.Systems;

namespace Content.Shared._KS14.Extraction.Hazards;

/// <summary>
///     The tripwire's beam and its cutting, run by both sides so the client predicts the cut. What crossing the beam
///         does is the server's alone.
/// </summary>
public abstract partial class SharedKsTripwireSystem : EntitySystem
{
    [Dependency] private SharedToolSystem _toolSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private KsLaserSightSystem _laserSightSystem = default!;
    [Dependency] private SharedPowerReceiverSystem _powerReceiverSystem = default!;

    [SubscribeLocalEvent]
    private void OnInteractUsing(Entity<KsTripwireComponent> entity, ref InteractUsingEvent args)
    {
        if (args.Handled || entity.Comp.Cut)
            return;

        args.Handled = _toolSystem.UseTool(
            args.Used,
            args.User,
            entity.Owner,
            entity.Comp.CutDelay,
            new[] { entity.Comp.CutQuality },
            new KsTripwireCutDoAfterEvent(),
            out _);
    }

    [SubscribeLocalEvent]
    private void OnCutDoAfter(Entity<KsTripwireComponent> entity, ref KsTripwireCutDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || entity.Comp.Cut)
            return;

        args.Handled = true;

        // Quiet: cutting is the way to disarm it without sounding it.
        entity.Comp.Cut = true;
        Dirty(entity);
        RefreshBeam(entity);
        _audioSystem.PlayPredicted(entity.Comp.CutSound, entity.Owner, args.User);
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsTripwireComponent> entity, ref ExaminedEvent args)
    {
        if (entity.Comp.Cut && args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString(entity.Comp.ExamineCut));
    }

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<KsTripwireComponent> entity, ref PowerChangedEvent args)
    {
        RefreshBeam(entity);
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsTripwireComponent> entity, ref MapInitEvent args)
    {
        RefreshBeam(entity);
    }

    /// <summary>
    ///     Whether the beam is lit and trips: powered, and not cut.
    /// </summary>
    public bool IsArmed(Entity<KsTripwireComponent> entity)
    {
        return !entity.Comp.Cut && _powerReceiverSystem.IsPowered(entity.Owner);
    }

    private void RefreshBeam(Entity<KsTripwireComponent> entity)
    {
        var armed = IsArmed(entity);
        _laserSightSystem.SetEnabled(entity.Owner, armed);
        OnArmedRefreshed(entity, armed);
    }

    /// <summary>
    ///     After the beam is lit or put out for its power or a cut: the server trips it on whoever is already in it.
    /// </summary>
    protected virtual void OnArmedRefreshed(Entity<KsTripwireComponent> entity, bool armed)
    {
    }
}
