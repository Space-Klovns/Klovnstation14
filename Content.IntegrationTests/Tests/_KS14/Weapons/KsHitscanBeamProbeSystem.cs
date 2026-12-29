#nullable enable
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     Counts the hitscan beams the server told a client to show. One a client predicts itself is not among them.
/// </summary>
public sealed partial class KsHitscanBeamProbeSystem : EntitySystem
{
    public int Received;

    [SubscribeNetworkEvent]
    private void OnBeam(SharedGunSystem.HitscanEvent args)
    {
        Received++;
    }
}
