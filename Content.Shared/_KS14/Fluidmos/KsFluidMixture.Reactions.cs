using Content.Shared._KS14.Fluidmos.Reactions;

namespace Content.Shared._KS14.Fluidmos;

/// <content>
///     What the pipe reactions keep on a mixture between steps. Runtime only.
/// </content>
public sealed partial class KsFluidMixture
{
    /// <summary>
    ///     The pipe reactions any of whose reactants this mixture holds, valid while <see cref="_reactionTable"/> and
    ///         <see cref="_reactionKeysVersion"/> match <see cref="Reagents"/>. Runtime only, never saved or sent.
    /// </summary>
    [NonSerialized]
    private KsFluidReactionPrototype[] _reactionCandidates = [];

    [NonSerialized]
    private KsFluidReagentTable? _reactionTable;

    [NonSerialized]
    private int _reactionKeysVersion = -1;
    [NonSerialized]
    private int _reactionIndexVersion;
    [NonSerialized]
    private Dictionary<KsFluidReactionPrototype, float>? _deferredExtents;

    /// <summary>
    ///     Lowest <see cref="KsFluidReactionPrototype.MinTemp"/> among the candidates: colder than this, none can run.
    /// </summary>
    [ViewVariables, NonSerialized]
    public float ReactionFloorTemperature;

    /// <summary>
    ///     When the last reaction step ran, for its time step; null while no reaction can run.
    /// </summary>
    [ViewVariables, NonSerialized]
    public TimeSpan? LastReactionTime;

    /// <summary>
    ///     Whether <see cref="SetReactionCandidates"/> needs calling again: a reagent entered or left since, or the
    ///         reactions were reloaded.
    /// </summary>
    public bool ReactionCandidatesStale(int indexVersion)
    {
        return !ReferenceEquals(_reactionTable, Reagents) || _reactionKeysVersion != Reagents.KeysVersion || _reactionIndexVersion != indexVersion;
    }

    [ViewVariables]
    public KsFluidReactionPrototype[] ReactionCandidates => _reactionCandidates;

    public void SetReactionCandidates(KsFluidReactionPrototype[] candidates, float floorTemperature, int indexVersion)
    {
        _reactionIndexVersion = indexVersion;
        _reactionCandidates = candidates;
        _reactionTable = Reagents;
        _reactionKeysVersion = Reagents.KeysVersion;
        ReactionFloorTemperature = floorTemperature;
    }

    /// <summary>
    ///     Extent of a reaction too small so far to leave its products, which waits here rather than being lost.
    /// </summary>
    public float DeferredExtent(KsFluidReactionPrototype reaction)
    {
        return _deferredExtents != null && _deferredExtents.TryGetValue(reaction, out var extent) ? extent : 0f;
    }

    public void SetDeferredExtent(KsFluidReactionPrototype reaction, float extent)
    {
        if (extent > 0f)
            (_deferredExtents ??= new Dictionary<KsFluidReactionPrototype, float>())[reaction] = extent;
        else
            _deferredExtents?.Remove(reaction);
    }
}
