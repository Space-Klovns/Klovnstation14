#nullable enable
using Content.IntegrationTests.Tests.Helpers;
using Content.Shared.Stunnable;

namespace Content.IntegrationTests.Tests._KS14.Mech;

/// <summary>
///     Records <see cref="StunnedEvent"/> on entities carrying a <see cref="TestListenerComponent"/>, so the locker
///         mech tip test can see how many times a re-predicted completion applies its self-stun.
/// </summary>
public sealed partial class KsLockerMechTipStunListenerSystem : TestListenerSystem<StunnedEvent>;
