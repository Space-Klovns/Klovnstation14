#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.Horn;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The playful HONK popup shown when the driver performs the clown car's horn action.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarHonkPopupTest : KsClownCarConnectedTestBase
{
    [Test]
    public async Task PerformingHornShowsLocalizedHonkPopupOnDriverClient()
    {
        EntityUid car = default;
        await Server.WaitPost(() => car = SEntMan.SpawnEntity(Car, Origin.Offset(new Vector2(1.5f, 0f))));
        await RunTicks(5);
        await EnterAsDriverAsync(car, SPlayer);
        await RunTicks(5);

        string expected = string.Empty;
        await Client.WaitPost(() =>
            expected = Client.ResolveDependency<ILocalizationManager>().GetString("ks-clown-car-honk-popup"));
        Assert.That(expected, Is.Not.EqualTo("ks-clown-car-honk-popup"), "the HONK popup locale string exists");

        await Server.WaitPost(() =>
        {
            var horn = SEntMan.GetComponent<KsCrewVehicleHornComponent>(car);
            var action = horn.ActionEntity!.Value;
            SEntMan.System<SharedActionsSystem>().PerformAction(SPlayer,
                (action, SEntMan.GetComponent<ActionComponent>(action)), predicted: false);
        });
        await RunTicks(5);

        await Client.WaitAssertion(() =>
        {
            var labels = CEntMan.System<Content.Client.Popups.PopupSystem>().WorldLabels;
            Assert.That(labels.Select(label => label.Text), Does.Contain(expected),
                "performing the clown car horn shows its HONK popup on the driver's client");
        });
    }
}
