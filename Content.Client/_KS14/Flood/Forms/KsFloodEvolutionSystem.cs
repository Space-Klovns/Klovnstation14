using Content.Shared._KS14.Flood.Forms;

namespace Content.Client._KS14.Flood.Forms;

public sealed partial class KsFloodEvolutionSystem : KsSharedFloodEvolutionSystem
{
    // Predict the action cooldown only. The client cannot see the entire hive
    // to check population limits, and must never replace a player or their mind.
    protected override bool TryEvolve(EntityUid uid, KsFloodEvolveActionEvent args) => true;

    protected override bool TrySpawn(EntityUid originUid, KsFloodSpawnActionEvent args) => true;
}
