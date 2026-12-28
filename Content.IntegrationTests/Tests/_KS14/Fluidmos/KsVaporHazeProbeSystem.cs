#nullable enable
using System.Collections.Generic;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Records the <see cref="KsVaporHazeUpdateEvent"/>s that reach the client.
/// </summary>
public sealed partial class KsVaporHazeProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsVaporHazeUpdateEvent> Updates = new();

    [SubscribeNetworkEvent]
    private void OnUpdate(KsVaporHazeUpdateEvent args)
    {
        if (_netManager.IsClient)
            Updates.Add(args);
    }
}
