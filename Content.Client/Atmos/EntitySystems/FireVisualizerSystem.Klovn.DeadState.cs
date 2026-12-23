using Content.Client.Atmos.Components;
using Content.Shared.Mobs;
using Robust.Client.GameObjects;

namespace Content.Client.Atmos.EntitySystems;

public sealed partial class FireVisualizerSystem
{
    /// <summary>
    /// The state of the flames on something that is on fire.
    /// </summary>
    private string? KsGetFireState(EntityUid uid, FireVisualsComponent component, float fireStacks, AppearanceComponent appearance)
    {
        if (component.KsDeadState != null &&
            AppearanceSystem.TryGetData<MobState>(uid, MobStateVisuals.State, out var mobState, appearance) &&
            mobState == MobState.Dead)
        {
            return fireStacks > component.FireStackAlternateState && component.KsDeadAlternateState != null
                ? component.KsDeadAlternateState
                : component.KsDeadState;
        }

        return fireStacks > component.FireStackAlternateState && !string.IsNullOrEmpty(component.AlternateState)
            ? component.AlternateState
            : component.NormalState;
    }
}
