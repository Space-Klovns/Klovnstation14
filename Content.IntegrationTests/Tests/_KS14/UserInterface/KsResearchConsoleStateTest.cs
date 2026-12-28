#nullable enable
using System.Collections.Generic;
using System.Reflection;
using Content.Client._KS14.Research.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Research;
using Content.Shared._KS14.Research.Components;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     The research console shows the points it is sent, also in a state that changes the technologies: the first one, and
///         any purchase.
/// </summary>
[TestFixture]
[TestOf(typeof(KlovnStationResearchConsoleBoundUserInterface))]
public sealed class KsResearchConsoleStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    [Test]
    public async Task PointsFollowAStateThatChangesTheTechnologies()
    {
        await Client.WaitAssertion(() =>
        {
            var owner = CEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var bui = new KlovnStationResearchConsoleBoundUserInterface(owner, ResearchConsoleUiKey.Key);
            typeof(BoundUserInterface).GetMethod("Open", Any)!.Invoke(bui, null);
            var menu = (FancyResearchConsoleMenu)typeof(KlovnStationResearchConsoleBoundUserInterface).GetField("_consoleMenu", Any)!.GetValue(bui)!;

            using (Assert.EnterMultipleScope())
            {
                foreach (var (points, availability) in new[] { (5000, ResearchAvailability.Available), (3000, ResearchAvailability.Researched) })
                {
                    // Any id does: one that is no technology only gets no card.
                    var state = new ResearchConsoleBoundInterfaceState(points, new Dictionary<string, ResearchAvailability> { ["KsNoTechnology"] = availability });
                    typeof(BoundUserInterface).GetMethod("UpdateState", Any)!.Invoke(bui, [state]);
                    Assert.That(menu.Points, Is.EqualTo(points), $"the points shown with the technology {availability}");
                }
            }

            bui.Dispose();
            CEntMan.DeleteEntity(owner);
        });
    }
}
