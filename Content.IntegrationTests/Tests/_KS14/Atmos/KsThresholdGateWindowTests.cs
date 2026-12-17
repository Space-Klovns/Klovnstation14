#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Atmos.ThresholdGate;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Atmos.ThresholdGate;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     What the gate's window does with the state it's given.
/// </summary>
[TestOf(typeof(KsThresholdGateWindow))]
public sealed class KsThresholdGateWindowTests : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task AChangeToOneFieldLeavesWhatIsBeingTypedInTheOther()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var gateUid = client.EntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var gate = client.EntMan.AddComponent<KsThresholdGateComponent>(gateUid);
            var gateSystem = client.System<KsThresholdGateSystem>();

            var window = new KsThresholdGateWindow();
            window.UpdateState(gate);

            // Dragging the box is the same as typing in it: the gate's state mustn't pull it away.
            window.SecondInput.BeginDrag(100f);
            window.SecondInput.DragMove(0f);
            window.SecondInput.DragMove(-300f);
            var typed = window.SecondInput.Value;
            Assert.That(typed, Is.Not.EqualTo(gate.Tolerance), "The drag changed nothing.");

            gateSystem.SetTarget((gateUid, gate), 500f);
            window.UpdateState(gate);

            Assert.Multiple(() =>
            {
                Assert.That(window.FirstInput.Value, Is.EqualTo(500f), "The field that changed wasn't updated.");
                Assert.That(window.SecondInput.Value, Is.EqualTo(typed), "A change to the other field threw away what was typed.");
            });

            window.SecondInput.EndDrag();
            window.Dispose();
            client.EntMan.DeleteEntity(gateUid);
        });
    }

    /// <summary>
    ///     The window offers the criteria the gate allows and no others, and keeps both sections on screen, the unused one inactive.
    /// </summary>
    private static readonly EntProtoId TemperatureOnly = "KsThresholdGateTemperature";
    private static readonly EntProtoId PressureOnly = "KsThresholdGatePressure";

    private static IEnumerable<object[]> RestrictedGates()
    {
        yield return [TemperatureOnly, KsThresholdGateCriteria.Temperature, 1];
        yield return [PressureOnly, KsThresholdGateCriteria.Pressure, 1];
    }

    [TestCaseSource(nameof(RestrictedGates))]
    public async Task ARestrictedGateOffersOnlyItsOwnCriterion(EntProtoId prototype, KsThresholdGateCriteria allowed, int options)
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var gateUid = client.EntMan.SpawnEntity(prototype, MapCoordinates.Nullspace);
            var gate = client.EntMan.GetComponent<KsThresholdGateComponent>(gateUid);

            var window = new KsThresholdGateWindow();
            window.UpdateState(gate);

            var criteria = window.CriteriaOption;
            Assert.Multiple(() =>
            {
                Assert.That(criteria.ItemCount, Is.EqualTo(options));
                Assert.That(window.CriteriaRow.Visible, Is.False, "There is nothing to choose.");
                Assert.That(window.TemperatureSection.Visible);
                Assert.That(window.PressureSection.Visible);
                Assert.That(SectionIsActive(window.TemperatureDimmer), Is.EqualTo((allowed & KsThresholdGateCriteria.Temperature) != 0));
                Assert.That(SectionIsActive(window.PressureDimmer), Is.EqualTo((allowed & KsThresholdGateCriteria.Pressure) != 0));
            });

            window.Dispose();
            client.EntMan.DeleteEntity(gateUid);
        });
    }

    [Test]
    public async Task AFullGateOffersTemperaturePressureAndBoth()
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var gateUid = client.EntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var gate = client.EntMan.AddComponent<KsThresholdGateComponent>(gateUid);

            var window = new KsThresholdGateWindow();
            window.UpdateState(gate);
            Assert.That(window.CriteriaOption.ItemCount, Is.EqualTo(3));

            client.System<KsThresholdGateSystem>().SetCriteria((gateUid, gate), KsThresholdGateCriteria.Both);
            window.UpdateState(gate);
            Assert.Multiple(() =>
            {
                Assert.That(window.TemperatureSection.Visible);
                Assert.That(window.PressureSection.Visible);
            });

            window.Dispose();
            client.EntMan.DeleteEntity(gateUid);
        });
    }

    /// <summary>
    ///     Whether a section can be used: it is not under its dimmer, which takes the clicks.
    /// </summary>
    private static bool SectionIsActive(KsTguiDimmer dimmer) => !dimmer.Visible;

    /// <summary>
    ///     What the text inside a dropdown resolves its look to.
    /// </summary>
    private static string LabelStyleOf(OptionButton option)
    {
        var label = option.Children.SelectMany(child => child.Children).OfType<Label>().First();
        label.TryGetStyleProperty<Color>(Label.StylePropertyFontColor, out var color);
        return $"{color}";
    }

    /// <summary>
    ///     Each criteria shows both sections and leaves only the ones it uses to be changed.
    /// </summary>
    [TestCase(KsThresholdGateCriteria.Temperature, true, false)]
    [TestCase(KsThresholdGateCriteria.Pressure, false, true)]
    [TestCase(KsThresholdGateCriteria.Both, true, true)]
    public async Task OnlyTheSectionsTheCriteriaUsesCanBeChanged(KsThresholdGateCriteria criteria, bool temperature, bool pressure)
    {
        var client = Pair.Client;
        await client.WaitAssertion(() =>
        {
            var gateUid = client.EntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var gate = client.EntMan.AddComponent<KsThresholdGateComponent>(gateUid);
            client.System<KsThresholdGateSystem>().SetCriteria((gateUid, gate), criteria);

            var window = new KsThresholdGateWindow();
            window.OpenCentered();
            window.UpdateState(gate);

            Assert.Multiple(() =>
            {
                Assert.That(window.TemperatureSection.Visible);
                Assert.That(window.PressureSection.Visible);
                Assert.That(SectionIsActive(window.TemperatureDimmer), Is.EqualTo(temperature));
                Assert.That(SectionIsActive(window.PressureDimmer), Is.EqualTo(pressure));
                Assert.That(window.TemperatureSection.Buttons!.Visible, Is.EqualTo(!temperature),
                    "The notice sits in the title row, outside the dimming, and says why the section is inactive.");
                Assert.That(window.PressureSection.Buttons!.Visible, Is.EqualTo(!pressure),
                    "The notice sits in the title row, outside the dimming, and says why the section is inactive.");
            });

            // Going back to a mode that uses a section must turn it back on.
            client.System<KsThresholdGateSystem>().SetCriteria((gateUid, gate), KsThresholdGateCriteria.Temperature);
            window.UpdateState(gate);
            client.System<KsThresholdGateSystem>().SetCriteria((gateUid, gate), criteria);
            window.UpdateState(gate);
            Assert.Multiple(() =>
            {
                Assert.That(SectionIsActive(window.TemperatureDimmer), Is.EqualTo(temperature));
                Assert.That(SectionIsActive(window.PressureDimmer), Is.EqualTo(pressure));
            });

            window.Dispose();
            client.EntMan.DeleteEntity(gateUid);
        });
    }
}

/// <summary>
///     The window against a real server: what a change in a field sends, and what reaches the gate.
/// </summary>
[TestOf(typeof(KsThresholdGateWindow))]
public sealed class KsThresholdGateWindowSetTests : InteractionTest
{
    private static readonly EntProtoId GatePrototype = "KsThresholdGate";

    private async Task<KsThresholdGateWindow> OpenWindow()
    {
        await SpawnTarget(GatePrototype);
        await Server.WaitPost(() => SEntMan.System<PowerReceiverSystem>().SetNeedsPower(STarget!.Value, false));
        await RunTicks(5);
        await Activate();
        await RunTicks(5);

        KsThresholdGateWindow? window = null;
        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(CTarget!.Value, KsThresholdGateUiKey.Key, out var bui),
                "The gate's window didn't open.");
            window = ((KsThresholdGateBoundUserInterface)bui!).Window;
        });
        Assert.That(window, Is.Not.Null);
        return window!;
    }

    /// <summary>
    ///     A change runs the shared handler at once on the client, which writes the gate's values back into the
    ///         window before the next box is read, so each box's message has to carry the other box as it stood.
    /// </summary>
    [TestCase(KsThresholdGateCriteria.Temperature)]
    [TestCase(KsThresholdGateCriteria.Pressure)]
    [TestCase(KsThresholdGateCriteria.Both)]
    public async Task ChangingAFieldAppliesIt(KsThresholdGateCriteria criteria)
    {
        var window = await OpenWindow();
        await SendBui(KsThresholdGateUiKey.Key, new KsThresholdGateChangeCriteriaMessage(criteria));
        await RunTicks(5);

        const float target = 450f;
        const float tolerance = 33f;
        const float pressure = 123f;
        await Client.WaitPost(() =>
        {
            window.FirstInput.Edit.Text = target.ToString("0");
            window.FirstInput.Commit();
            window.SecondInput.Edit.Text = tolerance.ToString("0");
            window.SecondInput.Commit();
            window.PressureInput.Edit.Text = pressure.ToString("0");
            window.PressureInput.Commit();
        });
        await RunTicks(15);

        await Server.WaitAssertion(() =>
        {
            var gate = SEntMan.GetComponent<KsThresholdGateComponent>(STarget!.Value);
            using (Assert.EnterMultipleScope())
            {
                if ((criteria & KsThresholdGateCriteria.Temperature) != 0)
                {
                    Assert.That(gate.TargetTemperature, Is.EqualTo(target), "The target never reached the server.");
                    Assert.That(gate.Tolerance, Is.EqualTo(tolerance), "The tolerance never reached the server.");
                }

                if ((criteria & KsThresholdGateCriteria.Pressure) != 0)
                    Assert.That(gate.PressureThreshold, Is.EqualTo(pressure), "The pressure never reached the server.");
            }
        });
    }

    /// <summary>
    ///     The status section reads the inlet the server sends, and says whether the gate is letting anything through.
    /// </summary>
    [Test]
    public async Task TheStatusSectionShowsTheInletAndTheFlow()
    {
        var window = await OpenWindow();
        await RunTicks(40);

        await Client.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(window.InletTemperatureRow.Text, Is.Not.Empty, "The inlet temperature never arrived.");
                Assert.That(window.InletPressureRow.Text, Is.Not.Empty, "The inlet pressure never arrived.");
                Assert.That(window.FlowRow.Text, Is.EqualTo(Client.ResolveDependency<Robust.Shared.Localization.ILocalizationManager>().GetString("ks-threshold-gate-ui-closed")), "A gate that is off isn't closed.");
            }
        });
    }
}
