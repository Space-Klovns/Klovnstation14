using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Content.Shared.NameModifier.EntitySystems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Forms;

/// <summary>
/// Evolves forms, and produces the forms that the hive has room for.
/// </summary>
public sealed partial class KsFloodEvolutionSystem : KsSharedFloodEvolutionSystem
{
    [Dependency] private KsFloodBodySystem _bodySystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private NameModifierSystem _nameModifierSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;

    /// <inheritdoc/>
    protected override KsPopupMessage? GetEvolveRefusal(Entity<KsFloodFormComponent> entity, KsFloodEvolveActionEvent args)
    {
        if (base.GetEvolveRefusal(entity, args) is { } reason)
            return reason;

        if (_hiveSystem.GetState().Stage < args.MinimumStage)
            return KsPopupMessage.Create("ks-flood-refused-stage", ("stage", args.MinimumStage));

        return args.NeedsLeadership && !_leadershipSystem.CanLead() ? KsPopupMessage.Create("ks-flood-reserved") : null;
    }

    /// <inheritdoc/>
    protected override KsPopupMessage? GetSpawnRefusal(KsFloodSpawnActionEvent args)
        => _hiveSystem.CanSpawn(args.Prototype) ? null : KsPopupMessage.Create("ks-flood-refused-full");

    /// <inheritdoc/>
    protected override void Evolve(EntityUid uid, KsFloodEvolveActionEvent args)
    {
        var previousForm = _formQuery.CompOrNull(uid);
        var wasSpent = _formSystem.IsSpent(uid);
        // Left where it happens: the old body is about to be deleted.
        _audioSystem.PlayPvs(args.Sound, Transform(uid).Coordinates);
        _bodySystem.Replace(uid, args.Prototype, next =>
        {
            _formSystem.SetReanimated(next, wasSpent);

            // An evolving body only hands on a name that it was given, not the one of the form it is leaving.
            if (_nameModifierSystem.GetBaseName(uid) != Prototype(uid)?.Name)
                _bodySystem.CarryName(uid, next);

            if (previousForm is { HostBonus: true })
                _bodySystem.GiveHostBonus(next);

            // It stays as wounded and as spent as it was, and produces nothing until a full cooldown has passed.
            _bodySystem.CarryWounds(uid, next);
            StartProductionCooldowns(next);
        });
    }

    /// <inheritdoc/>
    protected override void Spawn(EntityUid originUid, KsFloodSpawnActionEvent args)
    {
        // The origin may be a view, anywhere within its tile. The new form starts at its centre.
        var coordinates = Transform(originUid).Coordinates;
        if (_transformSystem.GetGrid(coordinates) is { } gridUid && TryComp<MapGridComponent>(gridUid, out var gridComponent))
            coordinates = _mapSystem.GridTileToLocal(gridUid, gridComponent, _mapSystem.TileIndicesFor(gridUid, gridComponent, coordinates));

        _audioSystem.PlayPvs(args.Sound, SpawnAtPosition(args.Prototype, coordinates));
    }

    private void StartProductionCooldowns(EntityUid uid)
    {
        foreach (var action in _actionsSystem.GetActions(uid))
        {
            if (_actionsSystem.GetEvent(action.Owner) is KsFloodSpawnActionEvent)
                _actionsSystem.StartUseDelay((action, action));
        }
    }
}
