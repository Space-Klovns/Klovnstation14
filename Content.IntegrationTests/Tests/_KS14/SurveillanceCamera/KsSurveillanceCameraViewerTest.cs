using System.Collections.Generic;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.SurveillanceCamera;
using Content.Shared.SurveillanceCamera.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SurveillanceCamera;

/// <summary>
///     Who a camera takes to be watching it.
/// </summary>
[TestFixture]
[TestOf(typeof(SurveillanceCameraSystem))]
public sealed class KsSurveillanceCameraViewerTest : GameTest
{
    private readonly EntProtoId _cameraPrototype = "KsTestSurveillanceCameraViewed";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestSurveillanceCameraViewed
  components:
  - type: SurveillanceCamera
";

    /// <summary>
    ///     A monitor left open by someone who has gone from their body is still connected to the camera, which has to tell
    ///         it when it goes.
    /// </summary>
    [Test]
    public async Task AMonitorWhoseViewerLeftIsStillConnected()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var cameraUid = server.EntMan.SpawnEntity(_cameraPrototype, testMap.GridCoords);
            var monitorUid = server.EntMan.SpawnEntity(null, testMap.GridCoords);
            var emptyBodyUid = server.EntMan.SpawnEntity(null, testMap.GridCoords);

            server.System<SurveillanceCameraSystem>()
                .AddActiveViewers(cameraUid, new HashSet<EntityUid> { emptyBodyUid }, monitorUid);

            var cameraComponent = server.EntMan.GetComponent<SurveillanceCameraComponent>(cameraUid);
            Assert.That(cameraComponent.ActiveMonitors, Does.Contain(monitorUid));
            Assert.That(cameraComponent.ActivePvsViewers, Is.Empty, "nobody is there to be sent the picture");
        });
    }
}
