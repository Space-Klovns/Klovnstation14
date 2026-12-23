using Content.Client._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;

namespace Content.Client._KS14.Flood.Infection;

/// <summary>
/// Predicts whether there is a fallen form to revive.
/// </summary>
public sealed partial class KsFloodInfectorSystem : KsSharedFloodInfectorSystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;

    private readonly List<Entity<KsFloodFormComponent>> _fallenForms = new();

    /// <inheritdoc/>
    public override bool TryReanimate(Entity<KsFloodInfectorComponent> entity)
    {
        if (!_formSystem.CanAct(entity))
            return false;

        _formSystem.GetFallenFormsInReach(entity, entity.Comp.ReanimateRange, _fallenForms);
        return _fallenForms.Count > 0;
    }
}
