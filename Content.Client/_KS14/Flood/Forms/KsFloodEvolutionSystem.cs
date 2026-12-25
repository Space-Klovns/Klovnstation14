using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.PopupLocalization;

namespace Content.Client._KS14.Flood.Forms;

/// <inheritdoc/>
public sealed partial class KsFloodEvolutionSystem : KsSharedFloodEvolutionSystem
{
    // Not in the shared check: only a player's body is told the stage, and an autonomous form's would read as none.
    /// <inheritdoc/>
    protected override KsPopupMessage? GetEvolveRefusal(Entity<KsFloodFormComponent> entity, KsFloodEvolveActionEvent args)
    {
        if (base.GetEvolveRefusal(entity, args) is { } reason)
            return reason;

        return TryComp<KsFloodHiveStatusComponent>(entity, out var statusComponent) &&
               statusComponent.Report is { } report && report.Stage < args.MinimumStage
            ? KsPopupMessage.Create("ks-flood-refused-stage", ("stage", args.MinimumStage))
            : null;
    }

    /// <inheritdoc/>
    protected override void Evolve(EntityUid uid, KsFloodEvolveActionEvent args) { }

    /// <inheritdoc/>
    protected override void Spawn(EntityUid originUid, KsFloodSpawnActionEvent args) { }
}
