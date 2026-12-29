using Content.Shared._KS14.Atmos.FoamBlanket;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;

namespace Content.Client._KS14.Atmos.FoamBlanket;

/// <summary>
///     Answers whether something burns from the appearance data the client is sent.
/// </summary>
public sealed partial class KsFoamSmotherSystem : KsSharedFoamSmotherSystem
{
    [Dependency] private SharedAppearanceSystem _appearanceSystem = default!;

    protected override bool IsBurning(Entity<FlammableComponent> flammable)
        => _appearanceSystem.TryGetData<bool>(flammable.Owner, FireVisuals.OnFire, out var onFire) && onFire;
}
