#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle.Drive;
using Content.Shared._KS14.CrewVehicle.Intercom;
using Content.Shared._KS14.CrewVehicle.Interior;
using Content.Shared.Audio.Jukebox;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using NUnit.Framework;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using ClientPopupSystem = Content.Client.Popups.PopupSystem;
using ClientVerbSystem = Content.Client.Verbs.VerbSystem;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     The humvee's dash: its jukebox, and the switch of the hull's intercom. Every number comes from the prototypes.
/// </summary>
[TestOf(typeof(KsCrewVehicleIntercomSystem))]
public sealed class KsCrewVehicleIntercomTest : KsCrewVehicleDriveTestBase
{
    private static readonly EntProtoId Humvee = "KsCrewVehicleHumvee";

    private readonly EntProtoId _bareHull = "KsCrewVehicleIntercomTestHullBare";

    // A hull of the drive tests with the humvee's interior, and so a panel, but no intercom.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsCrewVehicleDriveTestHull
  id: KsCrewVehicleIntercomTestHullBare
  components:
  - type: KsCrewVehicleInterior
    interiorPath: /Maps/_KS14/CrewVehicle/humvee.yml
";

    private EntityUid DashOf(HullScene scene)
    {
        var interiorMap = SComp<KsCrewVehicleInteriorComponent>(scene.Hull).InteriorMap;
        return SEntMan.AllEntities<KsCrewVehicleIntercomPanelComponent>()
            .Single(panel => SComp<TransformComponent>(panel).MapUid == interiorMap).Owner;
    }

    private bool IntercomIsOn(EntityUid hull) => SComp<KsCrewVehicleIntercomComponent>(hull).Enabled;

    private string VerbText(bool isOn, ILocalizationManager localization) =>
        localization.GetString("ks-crew-vehicle-intercom-verb", ("enabled", isOn));

    /// <summary>
    ///     The dash's alternative verb for the intercom, as <paramref name="userUid"/>'s own side would list it.
    /// </summary>
    private Verb FindSwitchVerb(EntityUid dash, EntityUid userUid, bool isOn, bool onClient)
    {
        var verbSystem = onClient ? CEntMan.System<SharedVerbSystem>() : SEntMan.System<SharedVerbSystem>();
        var localization = onClient ? Client.ResolveDependency<ILocalizationManager>() : Server.ResolveDependency<ILocalizationManager>();
        var text = VerbText(isOn, localization);
        return verbSystem.GetLocalVerbs(dash, userUid, typeof(AlternativeVerb)).Single(verb => verb.Text == text);
    }

    /// <summary>
    ///     A scene with the humvee parked, the player seated at its wheel.
    /// </summary>
    private async Task<HullScene> SeatedInHumveeAsync()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, Humvee);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        return scene;
    }

    /// <summary>
    ///     The dash is in the interior ahead of every seat, and the driver, from the seat, opens its jukebox with the
    ///         ordinary activation.
    /// </summary>
    [Test]
    public async Task DashIsAheadOfTheSeatsAndOpensTheJukeboxFromTheDriversSeat()
    {
        var scene = await SeatedInHumveeAsync();

        await Server.WaitAssertion(() =>
        {
            var dash = DashOf(scene);
            var dashY = SComp<TransformComponent>(dash).LocalPosition.Y;
            foreach (var seat in SEntMan.AllEntities<Content.Shared.Buckle.Components.StrapComponent>()
                         .Where(seat => SComp<TransformComponent>(seat).MapUid == SComp<TransformComponent>(dash).MapUid))
            {
                Assert.That(dashY, Is.GreaterThan(SComp<TransformComponent>(seat).LocalPosition.Y), $"the dash is ahead of {SEntMan.ToPrettyString(seat)}");
            }

            Assert.That(SEntMan.HasComponent<JukeboxComponent>(dash), Is.True, "the dash has the jukebox");
            Assert.That(SEntMan.System<SharedInteractionSystem>().InteractionActivate(SPlayer, dash), Is.True, "the driver activates it");
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().IsUiOpen(dash, JukeboxUiKey.Key, SPlayer), Is.True,
                "and its jukebox opens for them");
        });
    }

    /// <summary>
    ///     Anyone who can reach the dash switches the intercom from its alternative verb, driver or not, and the verb
    ///         says which way it will switch it.
    /// </summary>
    [Test]
    public async Task AlternativeVerbSwitchesTheHullsIntercomForAnyone()
    {
        var scene = await SeatedInHumveeAsync();
        EntityUid passenger = default;
        await Server.WaitPost(() =>
        {
            // Standing beside the dash, not driving: the humvee's own seats are the only thing they have to do with it.
            var dash = DashOf(scene);
            passenger = SEntMan.SpawnAtPosition(Human, SComp<TransformComponent>(dash).Coordinates);
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var dash = DashOf(scene);
            var verbSystem = SEntMan.System<SharedVerbSystem>();
            Assert.That(IntercomIsOn(scene.Hull), Is.False, "precondition: off, as the humvee ships");

            verbSystem.ExecuteVerb(FindSwitchVerb(dash, SPlayer, isOn: false, onClient: false), SPlayer, dash);
            Assert.That(IntercomIsOn(scene.Hull), Is.True, "the driver switches it on");

            verbSystem.ExecuteVerb(FindSwitchVerb(dash, passenger, isOn: true, onClient: false), passenger, dash);
            Assert.That(IntercomIsOn(scene.Hull), Is.False, "and somebody beside the dash, not at the wheel, switches it off");
        });
    }

    /// <summary>
    ///     The client switches the intercom at once, a round trip before the server's state could say so.
    /// </summary>
    [Test]
    public async Task SwitchingIsPredicted()
    {
        await SimulateLatencyAsync(4);
        var scene = await SeatedInHumveeAsync();
        var dash = default(EntityUid);
        await Server.WaitPost(() => dash = DashOf(scene));
        await RunTicks(5);

        await Client.WaitPost(() =>
        {
            var verb = FindSwitchVerb(ToClient(dash), CPlayer, isOn: false, onClient: true);
            CEntMan.System<ClientVerbSystem>().ExecuteVerb(ToClient(dash), verb);
        });

        var clientLed = false;
        var serverOn = false;
        for (var tick = 0; tick < 30 && !serverOn; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => serverOn = IntercomIsOn(scene.Hull));
            var clientOn = false;
            await Client.WaitPost(() => clientOn = CEntMan.GetComponent<KsCrewVehicleIntercomComponent>(ToClient(scene.Hull)).Enabled);
            clientLed |= clientOn && !serverOn;
        }

        Assert.That(serverOn, "precondition: the server switched it on");
        Assert.That(clientLed, "the client should show it on before the server's state reaches it");

        // The client's own popup and the server's copy of it are one.
        await RunTicks(5);
        var switchedOn = Client.ResolveDependency<ILocalizationManager>().GetString("ks-crew-vehicle-intercom-switched", ("enabled", true));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<ClientPopupSystem>().WorldLabels.Count(label => label.Text == switchedOn), Is.EqualTo(1),
                "the switcher is told once"));
    }

    /// <summary>
    ///     Examining the dash says whether the intercom is on, in the examiner's own client.
    /// </summary>
    [Test]
    public async Task ExamineSaysWhetherTheIntercomIsOn()
    {
        var scene = await SeatedInHumveeAsync();
        var dash = default(EntityUid);
        await Server.WaitPost(() => dash = DashOf(scene));
        await RunTicks(2);

        string Expected(bool on) => Client.ResolveDependency<ILocalizationManager>().GetString("ks-crew-vehicle-intercom-examine", ("enabled", on));
        string Examined() => CEntMan.System<ExamineSystemShared>().GetExamineText(ToClient(dash), CPlayer).ToMarkup();

        var off = string.Empty;
        await Client.WaitPost(() => off = Examined());
        Assert.That(off, Does.Contain(Expected(false)), "off");
        Assert.That(off, Does.Not.Contain(Expected(true)), "off, not on");

        await Server.WaitPost(() => SEntMan.System<KsCrewVehicleIntercomSystem>().SetEnabled(SEntity<KsCrewVehicleIntercomComponent>(scene.Hull), true));
        await RunTicks(3);
        var on = string.Empty;
        await Client.WaitPost(() => on = Examined());
        Assert.That(on, Does.Contain(Expected(true)), "on");
    }

    /// <summary>
    ///     A hull that has no intercom refuses the switch, and says so, rather than doing nothing.
    /// </summary>
    [Test]
    public async Task HullWithoutAnIntercomRefusesAndSaysSo()
    {
        var scene = await SeatedInHumveeAsync();
        var dash = default(EntityUid);
        await Server.WaitPost(() =>
        {
            dash = DashOf(scene);
            SEntMan.RemoveComponent<KsCrewVehicleIntercomComponent>(scene.Hull);
        });
        await RunTicks(3);

        var refusal = Client.ResolveDependency<ILocalizationManager>().GetString("ks-crew-vehicle-intercom-none");
        await Server.WaitAssertion(() =>
        {
            var verbSystem = SEntMan.System<SharedVerbSystem>();
            var verb = FindSwitchVerb(dash, SPlayer, isOn: false, onClient: false);
            verbSystem.ExecuteVerb(verb, SPlayer, dash);
            Assert.That(SEntMan.HasComponent<KsCrewVehicleIntercomComponent>(scene.Hull), Is.False, "nothing is added to the hull");
            Assert.That(SEntMan.System<KsCrewVehicleIntercomSystem>().TryGetEnabledIntercom(dash, out _), Is.False);
        });

        await RunTicks(3);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.System<ClientPopupSystem>().WorldLabels.Count(label => label.Text == refusal), Is.EqualTo(1),
                "the one who tried is told the vehicle has no intercom"));
    }

    /// <summary>
    ///     A panel in an interior whose hull has no intercom is an error, and the interior is refused.
    /// </summary>
    [Test]
    public async Task PanelWithoutAnIntercomOnItsHullRefusesTheInterior()
    {
        var errors = new List<string>();
        await Server.WaitPost(() => errors = RefusedInterior(_bareHull));
        Assert.That(errors, Has.Some.Contains("intercom"), "the refusal says why: " + string.Join("; ", errors));
    }

    /// <summary>
    ///     The interior map saved and loaded again keeps the dash where it was, with its jukebox and its switch; the hull
    ///         saved with its intercom on keeps that on.
    /// </summary>
    [Test]
    public async Task SavingKeepsTheDashAndTheIntercomState()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, Humvee);
        Vector2 dashPosition = default;
        string savedInterior = string.Empty;
        string savedHull = string.Empty;
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<KsCrewVehicleIntercomSystem>().SetEnabled(SEntity<KsCrewVehicleIntercomComponent>(scene.Hull), true);
            dashPosition = SComp<TransformComponent>(DashOf(scene)).LocalPosition;

            var mapLoader = SEntMan.System<MapLoaderSystem>();
            var interiorWriter = new StringWriter();
            Assert.That(mapLoader.TrySaveGrid(scene.InteriorGrid, interiorWriter), Is.True, "precondition: the interior saves");
            savedInterior = interiorWriter.ToString();
            var hullWriter = new StringWriter();
            Assert.That(mapLoader.TrySaveGrid(MapData.Grid.Owner, hullWriter), Is.True, "precondition: the hull's grid saves");
            savedHull = hullWriter.ToString();
        });

        await Server.WaitAssertion(() =>
        {
            var mapLoader = SEntMan.System<MapLoaderSystem>();
            var options = DeserializationOptions.Default with { InitializeMaps = true };

            using (var reader = new StringReader(savedInterior))
            {
                Assert.That(mapLoader.TryLoadGrid(reader, "ks-intercom-interior", out _, out var grid, options), Is.True, "the interior loads");
                var dash = SEntMan.AllEntities<KsCrewVehicleIntercomPanelComponent>()
                    .Single(panel => SComp<TransformComponent>(panel).GridUid == grid!.Value.Owner).Owner;
                Assert.That(SEntMan.HasComponent<JukeboxComponent>(dash), Is.True, "the saved dash has its jukebox");
                Assert.That((SComp<TransformComponent>(dash).LocalPosition - dashPosition).Length(), Is.LessThan(0.001f), "and is where it was");
            }

            using (var reader = new StringReader(savedHull))
            {
                Assert.That(mapLoader.TryLoadGrid(reader, "ks-intercom-hull", out _, out var grid, options), Is.True, "the hull's grid loads");
                var loadedHull = SEntMan.AllEntities<KsCrewVehicleIntercomComponent>()
                    .Single(hull => SComp<TransformComponent>(hull).GridUid == grid!.Value.Owner).Owner;
                Assert.That(IntercomIsOn(loadedHull), Is.True, "the saved hull's intercom is still on");
            }
        });
    }
}
