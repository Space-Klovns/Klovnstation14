using Content.Server._KS14.Flood.Forms;
using Content.Server.GameTicking.Rules.VariationPass.Components.ReplacementMarkers;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.ActionBlocker;
using Content.Shared.Interaction;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Replaces ordinary station walls with biomass. Only the server's autonomous constructor plan performs this work.
/// </summary>
public sealed partial class KsFloodWallConversionSystem : EntitySystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodBiomassSystem _biomassSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;

    /// <summary>
    /// Uses the station variation system's ordinary-wall marker, not the reinforced-wall marker.
    /// This also excludes windows, machinery, diagonal walls and special walls without that marker.
    /// </summary>
    public bool IsConvertible(EntityUid wall)
        => !TerminatingOrDeleted(wall) && !EntityManager.IsQueuedForDeletion(wall) &&
           HasComp<WallReplacementMarkerComponent>(wall) &&
           !HasComp<ReinforcedWallReplacementMarkerComponent>(wall) &&
           _biomassSystem.IsSupported(wall);

    /// <summary>
    /// Whether this autonomous constructor can work on the wall from where it stands.
    /// </summary>
    public bool CanWork(Entity<KsFloodFormComponent?> builder, EntityUid wall)
        => !TerminatingOrDeleted(builder) &&
           Resolve(builder.Owner, ref builder.Comp, logMissing: false) &&
           builder.Comp.Form == KsFloodFormKind.Constructor &&
           _formSystem.IsActive(builder.Owner) && _formSystem.IsAutonomous(builder.Owner) &&
           IsConvertible(wall) && Transform(builder.Owner).GridUid == Transform(wall).GridUid &&
           _actionBlockerSystem.CanInteract(builder.Owner, wall) &&
           _interactionSystem.InRangeUnobstructed(builder.Owner, wall, SharedInteractionSystem.InteractionRange);

    /// <summary>
    /// The final conversion revalidates the target so two constructors cannot replace the same wall.
    /// </summary>
    public bool TryConvert(Entity<KsFloodFormComponent?> builder, EntityUid wall, EntProtoId replacement)
    {
        if (!CanWork(builder, wall))
            return false;

        var coordinates = Transform(wall).Coordinates;
        Del(wall);
        SpawnAtPosition(replacement, coordinates);
        return true;
    }
}
