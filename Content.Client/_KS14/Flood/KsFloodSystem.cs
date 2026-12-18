using Content.Shared._KS14.Flood;

namespace Content.Client._KS14.Flood;

public sealed partial class KsFloodSystem : SharedKsFloodSystem
{
    // Predict the action cooldown only. The client cannot see the entire hive
    // to check population limits, and must never replace a player or their mind.
    protected override bool TryChangeHive(EntityUid uid, FloodAbility ability) => true;
}
