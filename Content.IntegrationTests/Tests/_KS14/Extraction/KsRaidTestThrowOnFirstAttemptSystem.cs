#nullable enable
using Content.Server._KS14.Extraction.Generation;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Marks a test NPC whose spawn throws on the first attempt at a raid map, as a bug in one generated map would.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidTestThrowOnFirstAttemptComponent : Component;

public sealed partial class KsRaidTestThrowOnFirstAttemptSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsRaidTestThrowOnFirstAttemptComponent> entity, ref MapInitEvent args)
    {
        // The test assembly's systems are registered on both sides; raid maps are the server's alone.
        if (!_netManager.IsServer)
            return;

        if (Transform(entity).MapUid is { } mapUid
            && TryComp<KsRaidMapComponent>(mapUid, out var raidMapComponent)
            && raidMapComponent.Attempts == 1)
        {
            throw new InvalidOperationException("the first attempt at this raid map fails, on purpose");
        }
    }
}
