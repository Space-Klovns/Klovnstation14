using System.Linq;
using System.Threading;
using Content.Server.Atmos.Components;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPlanningSystem
{
    [Dependency] private KsProcgenPrototypeManifestSystem _prototypeManifestSystem = default!;

    /// <summary>Capture all candidate initial defaults once, before any configuration chooses content.</summary>
    public bool TryCaptureGasContext(KsProcgenThemeCatalog catalog, out KsProcgenGasPlanningContext? context,
        out KsProcgenIssue? issue, KsProcgenElectricalProfile? electrical = null, KsProcgenThemeCatalog? utilityContent = null,
        KsProcgenPrototypeManifest? capturedDefinitions = null, CancellationToken cancellationToken = default)
    {
        context = null;
        var catalogs = utilityContent == null ? new[] { catalog } : new[] { catalog, utilityContent };
        var candidates = catalogs.SelectMany(item => item.CandidateEntityIds())
            .Concat(electrical == null ? [] : ElectricalPrototypeIds(electrical)).Distinct(StringComparer.Ordinal).ToArray();
        if (!_prototypeManifestSystem.TrySelectCandidates(capturedDefinitions, candidates,
                catalogs.SelectMany(item => item.CandidateTileIds()), out var manifest, out issue, cancellationToken: cancellationToken)) return false;
        var facts = new List<KsProcgenGasPrototypeFact>();
        foreach (var prototypeId in candidates)
        {
            if (!_prototypeManifestSystem.TryCreatePrototypeSnapshot(manifest!, prototypeId, out var prototype, out issue, cancellationToken: cancellationToken)) return false;
            prototype!.TryComp<TransformComponent>(out var transform, Factory);
            prototype.TryComp<AirtightComponent>(out var airtight, Factory);
            facts.Add(new(prototypeId, transform?.Anchored ?? false,
                airtight?.AirBlocked == true ? (AtmosDirection) airtight.InitialAirBlockedDirection : AtmosDirection.Invalid,
                airtight?.AirBlocked == true && airtight.NoAirWhenFullyAirBlocked, transform?.NoLocalRotation ?? false));
        }
        if (cancellationToken.IsCancellationRequested)
        { issue = new("OwnedPlanningCancelled", "Planning input inspection was cancelled."); return false; }
        return KsProcgenGasPlanningContext.TryCreate(facts, manifest!.ContentHash, out context, out issue);
    }
}
