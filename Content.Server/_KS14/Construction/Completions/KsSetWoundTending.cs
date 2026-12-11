using Content.Shared._KS14.Klovnmed.WoundTending;
using Content.Shared.Construction;

namespace Content.Server._KS14.Construction.Completions;

/// <summary>
///     Allows or stops tending wounds on the entity (<see cref="KsWoundTendingComponent"/>), such as while an
///     incision is open.
/// </summary>
[DataDefinition]
public sealed partial class KsSetWoundTending : IGraphAction
{
    [Dependency] private KsWoundTendingSystem _woundTendingSystem = default!;

    [DataField(required: true)]
    public bool Enabled;

    public void PerformAction(EntityUid uid, EntityUid? userUid, IEntityManager entityManager)
    {
        _woundTendingSystem.SetEnabled(uid, Enabled);
    }
}
