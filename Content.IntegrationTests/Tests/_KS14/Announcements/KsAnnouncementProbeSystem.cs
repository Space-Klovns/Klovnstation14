#nullable enable
using System.Collections.Generic;
using Content.Shared._KS14.Announcements;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Announcements;

/// <summary>
///     Records the <see cref="KsAnnouncementEvent"/>s that reach the client, as they came over the wire.
/// </summary>
public sealed partial class KsAnnouncementProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsAnnouncementEvent> Records = new();

    [SubscribeNetworkEvent]
    private void OnAnnouncement(KsAnnouncementEvent args)
    {
        if (_netManager.IsClient)
            Records.Add(args);
    }
}
