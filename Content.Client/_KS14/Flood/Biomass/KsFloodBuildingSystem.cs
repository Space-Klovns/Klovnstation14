using Content.Client._KS14.Graphics;
using Content.Client.Actions;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Prototypes;
using Content.Shared.Actions.Components;
using Content.Shared.Atmos;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Flood.Biomass;

/// <inheritdoc/>
public sealed partial class KsFloodBuildingSystem : KsSharedFloodBuildingSystem
{
    [Dependency] private ActionsSystem _clientActionsSystem = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private KsSharedFloodFormSystem _floodFormSystem = default!;
    [Dependency] private EntityQuery<KsFloodBuilderComponent> _builderQuery = default!;
    [Dependency] private EntityQuery<KsFloodHiveStatusComponent> _statusQuery = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlayManager.AddOverlay(new KsFloodBuildPreviewOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayManager.KsRemoveAndDisposeOverlay<KsFloodBuildPreviewOverlay>();
    }

    private const string AirtightComponentName = "Airtight";
    private const string AirtightSidesField = "airBlockedDirection";

    private readonly Dictionary<string, AtmosDirection> _airtightSides = new();

    /// <inheritdoc/>
    /// <remarks>
    /// Airtightness is a server-only component, so it is read from the prototype's resolved YAML.
    /// </remarks>
    protected override AtmosDirection GetAirtightSides(EntityUid uid)
    {
        if (Prototype(uid) is not { } prototype)
            return AtmosDirection.Invalid;

        if (_airtightSides.TryGetValue(prototype.ID, out var sides))
            return sides;

        sides = ProtoMan.KsTryGetRawComponent(prototype.ID, AirtightComponentName, out var mapping)
            ? ReadSides(mapping)
            : AtmosDirection.Invalid;
        _airtightSides[prototype.ID] = sides;
        return sides;
    }

    private static AtmosDirection ReadSides(MappingDataNode airtightMapping)
    {
        // The component's own default.
        if (!airtightMapping.TryGet<SequenceDataNode>(AirtightSidesField, out var sideNodes))
            return AtmosDirection.All;

        var sides = AtmosDirection.Invalid;
        foreach (var node in sideNodes.Sequence)
        {
            if (node is ValueDataNode sideNode && Enum.TryParse<AtmosDirection>(sideNode.Value, out var side))
                sides |= side;
        }

        return sides;
    }

    [SubscribeLocalEvent]
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>())
            _airtightSides.Clear();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A player's body is told the stage with the hive's report. Until that arrives, the server decides.
    /// </remarks>
    public override bool HasReachedStage(EntityUid builderUid, int stage)
        => !_statusQuery.TryComp(builderUid, out var statusComponent) ||
           statusComponent.Report is not { } report || report.Stage >= stage;

    /// <summary>
    /// What aiming an action at coordinates would build, and whether it is allowed there.
    /// </summary>
    /// <param name="actionUid">The action being aimed.</param>
    /// <param name="userUid">The player's entity.</param>
    /// <param name="target">Where it is aimed.</param>
    /// <param name="preview">What to show.</param>
    /// <returns>False if the action builds nothing there.</returns>
    public bool TryGetPreview(
        EntityUid actionUid,
        EntityUid userUid,
        EntityCoordinates target,
        out KsFloodBuildPreview preview)
    {
        preview = default;
        if (_clientActionsSystem.GetEvent(actionUid) is not KsFloodBuildActionEvent ev ||
            !_builderQuery.TryComp(userUid, out var builderComponent) ||
            !TryGetBuildSpot(ev.Prototype.Id, target, out var grid, out var spot))
            return false;

        var allowed = HasReachedStage(userUid, ev.MinimumStage) &&
                      _floodFormSystem.TryGetAbilityOrigin(userUid, out var originUid) &&
                      GetTargetRefusal((userUid, builderComponent), originUid, ev.Prototype.Id, target, out _, out _, out _) == null;
        preview = new KsFloodBuildPreview(ev.Prototype.Id, grid.Owner, spot, allowed);
        return true;
    }

    /// <remarks>
    /// The action system reports any sent request as a found target, which ends the aim. A build that was refused left
    /// no cooldown, so report it as a miss and the player can click again.
    /// </remarks>
    [SubscribeLocalEvent(after: [typeof(ActionsSystem)])]
    private void OnTargetAttempt(Entity<TargetActionComponent> entity, ref ActionTargetAttemptEvent args)
    {
        if (args.FoundTarget &&
            _clientActionsSystem.GetEvent(entity.Owner) is KsFloodBuildActionEvent &&
            !_clientActionsSystem.IsCooldownActive(args.Action, _timing.CurTime))
            args.FoundTarget = false;
    }
}

/// <summary>
/// Where an aimed Flood structure would grow.
/// </summary>
public readonly record struct KsFloodBuildPreview(
    EntProtoId Prototype,
    EntityUid GridUid,
    EntityCoordinates Spot,
    bool Allowed);
