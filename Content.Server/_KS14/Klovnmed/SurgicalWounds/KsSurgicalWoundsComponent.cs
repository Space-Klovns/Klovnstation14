using Content.Shared.Body;
using Content.Shared.Damage;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Klovnmed.SurgicalWounds;

/// <summary>
///     On a body: the wounds left where parts were taken off by surgery, healed when something is put back in their
///         place (<see cref="KsSurgicalWoundsSystem"/>).
/// </summary>
[RegisterComponent, Access(typeof(KsSurgicalWoundsSystem))]
public sealed partial class KsSurgicalWoundsComponent : Component
{
    [ViewVariables]
    public Dictionary<ProtoId<OrganCategoryPrototype>, KsSurgicalWound> Wounds = new();
}

/// <summary>
///     What taking a part off did, undone when it, or anything else, goes back in its place.
/// </summary>
public sealed class KsSurgicalWound
{
    public DamageSpecifier Damage = new();

    public float Bleed;
}
