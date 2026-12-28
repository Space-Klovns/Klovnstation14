#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Atmos.Piping.Trinary.EntitySystems;
using Content.Shared.Atmos.Components;
using Content.Shared._KS14.Atmos.Piping.Trinary.Components;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     A molar mixer that stops working, as when it is unwrenched, shuts its window.
/// </summary>
[TestOf(typeof(MolarMixerSystem))]
public sealed class KsMolarMixerUiTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Mixer = "MolarMixer";

    [Test]
    public async Task TestUnanchoringShutsTheWindow()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            SEntMan.EnsureComponent<GridAtmosphereComponent>(map.Grid);
            var coordinates = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            var userUid = SEntMan.SpawnEntity(null, coordinates);
            var mixerUid = SEntMan.SpawnEntity(Mixer, coordinates);
            Assert.That(SEntMan.GetComponent<AtmosDeviceComponent>(mixerUid).JoinedGrid, Is.Not.Null, "precondition: the mixer is working");

            var userInterfaceSystem = SEntMan.System<UserInterfaceSystem>();
            userInterfaceSystem.OpenUi(mixerUid, MolarMixerUiKey.Key, userUid);
            Assert.That(userInterfaceSystem.IsUiOpen(mixerUid, MolarMixerUiKey.Key, userUid), "precondition: the window is open");

            SEntMan.System<SharedTransformSystem>().Unanchor(mixerUid);
            Assert.That(userInterfaceSystem.IsUiOpen(mixerUid, MolarMixerUiKey.Key, userUid), Is.False);
        });
    }
}
