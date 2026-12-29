using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Shared._KS14.Atmos.FoamBlanket;

/// <summary>
///     What a foam blanket does to fire: smothers what burns on its tile when it is laid, puts out what walks onto it, and
///         keeps chemfires from starting under it. Shared, since chemfires spawn through prediction and the client has to
///         give the same answer, and so that a blanket can be stepped on in prediction.
/// </summary>
/// <remarks>
///     What only the server can see (atmos hotspots, the flammable component's fire state) is behind
///         <see cref="SmotherTileAtmos"/> and <see cref="IsBurning"/>.
/// </remarks>
public abstract partial class KsSharedFoamSmotherSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsSharedFoamBlanketSystem _foamBlanketSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedChemicalFireSystem _chemicalFireSystem = default!;

    [Dependency] private EntityQuery<FlammableComponent> _flammableQuery = default!;

    private readonly HashSet<Entity<FlammableComponent>> _flammableEntities = [];
    private readonly List<Entity<ChemicalFireComponent>> _smotheredFires = [];
    private readonly List<Entity<ChemicalFireComponent>> _resistingFires = [];

    /// <summary>
    ///     Whether something is on fire in a way a blanket can put out. The client only knows what the appearance
    ///         data tells it, the server reads the flammable component.
    /// </summary>
    protected abstract bool IsBurning(Entity<FlammableComponent> flammable);

    /// <summary>
    ///     Puts out the atmos fire on a blanket's tile. Atmos is server-only, so nothing happens by default.
    /// </summary>
    /// <returns>Whether there was a fire to put out.</returns>
    protected virtual bool SmotherTileAtmos(Entity<KsFoamBlanketComponent> blanket, EntityUid gridUid, Vector2i tile) => false;

    /// <summary>
    ///     Whether the blanket keeps what is in it from catching fire. Only the server, which has the air, ever says no.
    /// </summary>
    public virtual bool ProtectsOccupants(Entity<KsFoamBlanketComponent> blanket) => true;

    /// <summary>
    ///     Foam has landed on a chemfire it does not put out at once: one that fights it
    ///         (<see cref="ChemicalFireComponent.FoamSmotherResistance"/>), or one it cannot smother at all
    ///         (<see cref="ChemicalFireComponent.FoamSmotherable"/>). The server runs the fight and tells whoever can see.
    /// </summary>
    protected virtual void OnFoamReachedResistingFire(Entity<ChemicalFireComponent> fire)
    {
    }

    /// <summary>
    ///     Puts out the tile's fire and everything burning on it, with a sizzle if there was anything to put out.
    ///         Chemfires that fight the foam are not put out here, but start losing to it (see
    ///         <see cref="OnFoamReachedResistingFire"/>).
    /// </summary>
    public void Smother(Entity<KsFoamBlanketComponent> blanket, EntityUid gridUid, Vector2i tile, EntityCoordinates coordinates, bool playSound)
    {
        var smothered = SmotherTileAtmos(blanket, gridUid, tile);
        smothered |= SmotherChemicalFires(gridUid, tile);

        _flammableEntities.Clear();
        _entityLookupSystem.GetLocalEntitiesIntersecting(gridUid, tile, _flammableEntities, flags: LookupFlags.Uncontained);

        foreach (var flammable in _flammableEntities)
            smothered |= TryExtinguish(flammable);

        _flammableEntities.Clear();

        // No predicted user: Deploy is called by the server, or by a client that has chosen to stay quiet.
        if (smothered && playSound)
            _audioSystem.PlayPredicted(blanket.Comp.SmotherSound, coordinates, user: null);
    }

    /// <summary>
    ///     Puts out the chemfires on the tile that foam puts out at once, and lets foam start on the others.
    /// </summary>
    /// <returns>Whether any was put out, or hisses against the foam.</returns>
    private bool SmotherChemicalFires(EntityUid gridUid, Vector2i tile)
    {
        if (_chemicalFireSystem.GetTileChemicalFires((gridUid, null), tile) is not { } tileFires)
            return false;

        // Collected first: putting a fire out changes the tile's fire data.
        _smotheredFires.Clear();
        _resistingFires.Clear();
        foreach (var fire in tileFires.Fires.Values)
        {
            if (fire.Comp.FoamSmotherable && fire.Comp.FoamSmotherResistance <= 0f)
                _smotheredFires.Add(fire);
            else
                _resistingFires.Add(fire);
        }

        var hissed = _smotheredFires.Count > 0;
        foreach (var fire in _smotheredFires)
            _chemicalFireSystem.ExtinguishChemicalFire(fire);

        foreach (var fire in _resistingFires)
        {
            OnFoamReachedResistingFire(fire);
            // It hisses against the foam; one that ignores the foam entirely does not, and only roars on.
            hissed |= fire.Comp.FoamSmotherable;
        }

        _smotheredFires.Clear();
        _resistingFires.Clear();
        return hissed;
    }

    private bool TryExtinguish(Entity<FlammableComponent> flammable)
    {
        if (!IsBurning(flammable))
            return false;

        // Smothering puts the fire out and zeroes the fire stacks, so there is nothing left to adjust them by.
        var extinguishEvent = new ExtinguishEvent { FireStacksAdjustment = 0f, KsSmother = true };
        RaiseLocalEvent(flammable.Owner, ref extinguishEvent);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnStepTriggerAttempt(Entity<KsFoamBlanketComponent> entity, ref StepTriggerAttemptEvent args)
    {
        args.Continue = _foamBlanketSystem.IsActive(entity);
    }

    /// <summary>
    ///     Puts out whatever walks onto the blanket on fire.
    /// </summary>
    /// <remarks>
    ///     Step triggers can be raised again when prediction re-runs; the client's audio system only plays a
    ///         predicted sound on the first time predicted (<c>IsFirstTimePredicted</c>), so the sound is not repeated.
    ///     Step triggers also run on the client outside prediction, for every tripper it can see, and
    ///         <c>IsFirstTimePredicted</c> is true there. The server plays the sound to everyone but the tripper, so a
    ///         client only plays it for its own player, or anyone watching would hear it twice.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnStepTriggered(Entity<KsFoamBlanketComponent> entity, ref StepTriggeredOffEvent args)
    {
        if (!_foamBlanketSystem.IsActive(entity) ||
            !_flammableQuery.TryComp(args.Tripper, out var flammableComponent) ||
            !TryExtinguish((args.Tripper, flammableComponent)))
            return;

        if (_netManager.IsClient && _playerManager.LocalEntity != args.Tripper)
            return;

        _audioSystem.PlayPredicted(entity.Comp.SmotherSound, args.Tripper, args.Tripper);
    }

    /// <summary>
    ///     A chemfire foam can smother cannot start, or be refreshed, under a blanket. One the foam cannot smother at
    ///         all (an electrical fire) burns under it regardless.
    /// </summary>
    /// <remarks>
    ///     A fire that fights the foam (<see cref="ChemicalFireComponent.FoamSmotherResistance"/>) and is already
    ///         burning on the tile is still refreshed, so that it burns on while the fight lasts, rather than being put
    ///         out by its own fuel no longer topping it up. Once the foam has won, nothing relights it while the foam
    ///         holds.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnChemicalFireCanSustain(Entity<ChemicalFireComponent> entity, ref ChemicalFireCanSustainEvent args)
    {
        if (!entity.Comp.FoamSmotherable || !_foamBlanketSystem.TryGetBlanket(args.GridUid, args.Tile, out _))
            return;

        if (entity.Comp.FoamSmotherResistance > 0f &&
            _chemicalFireSystem.TryGetChemicalFire((args.GridUid, null), args.Tile, _chemicalFireSystem.GetConnectionKey(entity), out _))
            return;

        args.Deny();
    }
}
