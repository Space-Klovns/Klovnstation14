using Content.Shared._KS14.Flood.Forms;

namespace Content.Client._KS14.Flood.Forms;

/// <inheritdoc/>
public sealed partial class KsFloodEvolutionSystem : KsSharedFloodEvolutionSystem
{
    /// <inheritdoc/>
    protected override void Evolve(EntityUid uid, KsFloodEvolveActionEvent args) { }

    /// <inheritdoc/>
    protected override void Spawn(EntityUid originUid, KsFloodSpawnActionEvent args) { }
}
