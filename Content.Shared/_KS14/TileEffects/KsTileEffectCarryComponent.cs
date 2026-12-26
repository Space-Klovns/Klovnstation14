using Content.Shared.Chemistry.Reagent;

namespace Content.Shared._KS14.TileEffects;

/// <summary>
///     What tile effects still owe this entity's solution: the part of a step too small for the solution to store, carried
///         to the next (<see cref="KsTileEffectContext.CarriedUnits"/>). It has not left the solution, so losing it loses
///         no matter. It is added the first time something is carried.
/// </summary>
/// <remarks>
///     It stays with the entity: a puddle that takes in another keeps its own and not the other's, and what is taken out of
///         one owes nothing. Not saved with maps, being less than 0.01u of each reagent.
/// </remarks>
[RegisterComponent, Access(typeof(KsTileEffectSystem), Other = AccessPermissions.ReadExecute)]
public sealed partial class KsTileEffectCarryComponent : Component
{
    /// <summary>
    ///     Units owed, by reagent; one that owes nothing has no entry.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<ReagentId, float> CarriedUnits = new();
}
