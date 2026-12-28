using Content.Shared._KS14.Mirror;
using Content.Shared.Chemistry.Components;
using Content.Shared.Fluids.Components;

namespace Content.Client.Fluids;

public sealed partial class PuddleSystem
{
    [Dependency] private EntityQuery<KsMirrorReflectorComponent> _ksReflectorQuery = default!;

    /// <summary>
    ///     Puddles reflect by what is in them (<see cref="Content.Client._KS14.Mirror.KsMirrorOverlay"/>). Worked out here
    ///         from the solution, which the client has anyway, so it costs no network traffic.
    /// </summary>
    protected override void KsOnPuddleSolutionChanged(Entity<PuddleComponent> entity, Solution solution)
    {
        var reflectivity = KsGetReflectivity(solution);
        if (!_ksReflectorQuery.TryComp(entity, out var reflectorComponent))
        {
            if (reflectivity <= 0f || TerminatingOrDeleted(entity))
                return;

            // The server knows nothing of it, and prediction would take it off again if it were expected to.
            reflectorComponent = new KsMirrorReflectorComponent { NetSyncEnabled = false };
            AddComp(entity.Owner, reflectorComponent);
        }

        reflectorComponent.Reflectivity = reflectivity;
    }
}
