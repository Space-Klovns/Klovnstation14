using Content.Server._KS14.TileEffects;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared._KS14.Atmos.FoamBlanket;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Atmos.Components;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Atmos.FoamBlanket;

/// <summary>
///     Supplies the atmos and flammable state only the server has to the shared system, and runs the fight between foam
///         and a chemfire that resists it.
/// </summary>
public sealed partial class KsFoamSmotherSystem : KsSharedFoamSmotherSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsFoamBlanketSystem _foamBlanketSystem = default!;
    [Dependency] private KsTileEffectAtmosSystem _tileEffectAtmosSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedChemicalFireSystem _chemicalFireSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    [Dependency] private EntityQuery<KsFoamContestComponent> _contestQuery = default!;

    /// <summary>
    ///     How often a chemfire burning on under foam may play its <see cref="ChemicalFireComponent.FoamResistSound"/>:
    ///         about the length of the default sound, so that it roars on without piling up.
    /// </summary>
    private static readonly TimeSpan ResistSoundInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How often foam landing on a chemfire it does not put out at once may say so.
    /// </summary>
    private static readonly TimeSpan PopupInterval = TimeSpan.FromSeconds(5);

    protected override bool IsBurning(Entity<FlammableComponent> flammable)
        => flammable.Comp.OnFire && flammable.Comp.CanExtinguish;

    /// <remarks>
    ///     Only while the air is cooler than the foam's boiling point
    ///         (<see cref="KsFoamBlanketSystem.HoldsBackGasFire"/>). A gas fire whose air is hotter burns in the air
    ///         itself, which foam on the floor does nothing about: putting its flame out would only hide it until the air
    ///         lit it again.
    /// </remarks>
    protected override bool SmotherTileAtmos(Entity<KsFoamBlanketComponent> blanket, EntityUid gridUid, Vector2i tile)
    {
        // Not IsHotspotActive: chemfires answer that for their tiles too, which would sizzle over one the foam cannot
        //     touch. The chemfires on the tile are the shared system's to deal with.
        if (!_atmosphereSystem.HasGasHotspot(gridUid, tile) ||
            !KsFoamBlanketSystem.HoldsBackGasFire(blanket.Comp, _tileEffectAtmosSystem.GetTileAir(gridUid, tile)))
            return false;

        _atmosphereSystem.HotspotExtinguish(gridUid, tile);
        return true;
    }

    public override bool ProtectsOccupants(Entity<KsFoamBlanketComponent> blanket)
    {
        if (blanket.Comp.LocalGridUid is not { } gridUid)
            return true;

        return KsFoamBlanketSystem.HoldsBackGasFire(blanket.Comp, _tileEffectAtmosSystem.GetTileAir(gridUid, blanket.Comp.LocalTile));
    }

    /// <summary>
    ///     Foam has landed on a chemfire it does not put out at once: says so, at most every
    ///         <see cref="PopupInterval"/>. One that fights the foam starts losing to it on its next heat tick, through
    ///         <see cref="ContestFire"/>, and roars from there; one the foam cannot touch roars now.
    /// </summary>
    protected override void OnFoamReachedResistingFire(Entity<ChemicalFireComponent> fire)
    {
        var contestComponent = EnsureComp<KsFoamContestComponent>(fire.Owner);
        var curTime = _gameTiming.CurTime;

        if (!fire.Comp.FoamSmotherable)
            TryPlayResistSound(fire, contestComponent, curTime);

        if (curTime < contestComponent.NextPopupTime)
            return;

        contestComponent.NextPopupTime = curTime + PopupInterval;
        PopupAboutFire(fire, fire.Comp.FoamSmotherable ? "chemical-fire-foam-resisting" : "chemical-fire-foam-immune");
    }

    /// <summary>
    ///     A heat tick of a chemfire that fights foam: a blanket over it adds its foam over the fire's
    ///         <see cref="ChemicalFireComponent.FoamSmotherResistance"/> to the progress, and puts it out once that
    ///         reaches 1; without one, the fire recovers. The fire roars for as long as it is under foam.
    /// </summary>
    /// <remarks>
    ///     Called from <c>ChemicalFireSystem.OnHeatTile</c> rather than subscribed: only one system may take a
    ///         chemfire's heat tick, and the heat the fire spends on the foam comes out of the same budget.
    /// </remarks>
    /// <returns>Whether the foam put the fire out.</returns>
    public bool ContestFire(Entity<ChemicalFireComponent> fire, EntityUid gridUid, Vector2i tile, float seconds)
    {
        if (!fire.Comp.FoamSmotherable || fire.Comp.FoamSmotherResistance <= 0f)
            return false;

        if (_foamBlanketSystem.TryGetBlanket(gridUid, tile, out var blanket))
        {
            var contestComponent = EnsureComp<KsFoamContestComponent>(fire.Owner);
            contestComponent.Progress += blanket.Comp.Foam * seconds / fire.Comp.FoamSmotherResistance;

            if (contestComponent.Progress >= 1f)
            {
                PopupAboutFire(fire, "chemical-fire-foam-smothered");
                _audioSystem.PlayPvs(blanket.Comp.SmotherSound, Transform(fire.Owner).Coordinates);
                _chemicalFireSystem.ExtinguishChemicalFire(fire);
                return true;
            }

            TryPlayResistSound(fire, contestComponent, _gameTiming.CurTime);
            _chemicalFireSystem.SetSmotherProgress(fire, contestComponent.Progress);
            return false;
        }

        if (!_contestQuery.TryComp(fire.Owner, out var recoveringComponent) || recoveringComponent.Progress <= 0f)
            return false;

        recoveringComponent.Progress = MathF.Max(recoveringComponent.Progress - fire.Comp.SmotherRecoveryRate * seconds, 0f);
        _chemicalFireSystem.SetSmotherProgress(fire, recoveringComponent.Progress);
        return false;
    }

    /// <summary>
    ///     Plays the fire's <see cref="ChemicalFireComponent.FoamResistSound"/>, at most every
    ///         <see cref="ResistSoundInterval"/>: an extinguisher lands foam several times a second.
    /// </summary>
    private void TryPlayResistSound(Entity<ChemicalFireComponent> fire, KsFoamContestComponent contestComponent, TimeSpan curTime)
    {
        if (curTime < contestComponent.NextResistSoundTime)
            return;

        contestComponent.NextResistSoundTime = curTime + ResistSoundInterval;
        _audioSystem.PlayPvs(fire.Comp.FoamResistSound, Transform(fire.Owner).Coordinates);
    }

    /// <summary>
    ///     A popup over the fire, naming it, for everyone who can see it.
    /// </summary>
    private void PopupAboutFire(Entity<ChemicalFireComponent> fire, string messageId)
    {
        if (Prototype(fire.Owner) is not { } prototype)
            return;

        _popupSystem.PopupCoordinates(
            KsPopupMessage.Create(messageId, ("fire", new KsPopupPrototypeName(prototype.ID))),
            Transform(fire.Owner).Coordinates,
            PopupType.SmallCaution);
    }
}
