#nullable enable
#pragma warning disable RA0002 // the test sets component state by hand
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Packet.Components;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.OreVent;
using Content.Shared.Interaction;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Localization;

/// <summary>
///     The player who did something is shown its popup, in their own language.
/// </summary>
public sealed class KsPopupRecipientTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";

    // Instance fields: these ids exist only in the test prototypes.
    private readonly EntProtoId _generator = "KsTestPopupGenerator";
    private readonly EntProtoId _vent = "KsTestPopupVent";
    private readonly EntProtoId _discoverable = "KsTestPopupDiscoverable";
    private readonly EntProtoId _scanner = "KsTestPopupScanner";
    private readonly EntProtoId _configurator = "KsTestPopupConfigurator";
    private readonly EntProtoId _frequencyPaper = "KsTestPopupFrequencyPaper";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsAtmosShieldGenEnabled
  id: KsTestPopupGenerator

- type: entity
  id: KsTestPopupVent
  components:
  - type: OreVent
    tappingProcessEntityProto: KsTestPopupScanner
    oreWellSettingId: KsTestPopupWell

- type: oreWellSetting
  id: KsTestPopupWell
  totalResourceRateRange: 0.5,0.5
  resourceCountRange: 1,1
  possibleResourceTypes:
  - SteelOre

- type: entity
  id: KsTestPopupDiscoverable
  components:
  - type: KsScanDiscoverable
    trueName: ks-scan-discovered-crude-oil-geyser
    discoveryPopupLoc: ks-specific-geyser-discovered

- type: entity
  id: KsTestPopupScanner
  components:
  - type: KsDiscoveringScanner

- type: entity
  id: KsTestPopupConfigurator
  components:
  - type: PacketNetworkConfigurator

- type: entity
  id: KsTestPopupFrequencyPaper
  components:
  - type: FrequenciesPaper
";

    [Test]
    public async Task TheTogglerSeesTheirFieldGeneratorPopup()
    {
        await AssertUserSees(_generator, "ks-field-generator-disabled", (user, target, _) =>
            SEntMan.EventBus.RaiseLocalEvent(target, new ActivateInWorldEvent(user, target, complex: true)));
    }

    [TestCase(true, "ks-specific-orevent-alreadytapped")]
    [TestCase(false, "ks-specific-orevent-whatareyoudoing")]
    public async Task TheUserSeesWhyAVentCannotBeTapped(bool tapped, string message)
    {
        await AssertUserSees(_vent, message, (user, target, coordinates) =>
        {
            var ventComponent = SEntMan.GetComponent<OreVentComponent>(target);
            ventComponent.Tapped = tapped;
            ventComponent.BeingTapped = !tapped;
            Use(user, _scanner, target, coordinates);
        });
    }

    [Test]
    public async Task TheDiscovererSeesTheDiscovery()
    {
        await AssertUserSees(_discoverable, "ks-specific-geyser-discovered",
            (user, target, coordinates) => Use(user, _scanner, target, coordinates),
            ("name", "ks-scan-discovered-crude-oil-geyser"));
    }

    [Test]
    public async Task ConfiguratorFrequencyPopupIsInTheUsersLanguage()
    {
        await AssertUserSees(_frequencyPaper, "packet-configurator-frequency-save", (user, target, coordinates) =>
        {
            var configuratorUid = SEntMan.SpawnEntity(_configurator, coordinates);
            var ev = new AfterInteractEvent(user, configuratorUid, target, coordinates, canReach: true);
            SEntMan.EventBus.RaiseLocalEvent(configuratorUid, ev);
        });
    }

    private void Use(EntityUid user, EntProtoId scanner, EntityUid target, EntityCoordinates coordinates)
    {
        var scannerUid = SEntMan.SpawnEntity(scanner, coordinates);
        SEntMan.EventBus.RaiseLocalEvent(target, new InteractUsingEvent(user, scannerUid, target, coordinates));
    }

    /// <summary>
    ///     Spawns <paramref name="targetPrototype"/> beside an attached player with a Russian client, has
    ///         <paramref name="act"/> use it, and looks for the popup on the client.
    /// </summary>
    private async Task AssertUserSees(
        EntProtoId targetPrototype,
        string message,
        System.Action<EntityUid, EntityUid, EntityCoordinates> act,
        (string Name, string Loc)? argument = null)
    {
        var map = await Pair.CreateTestMap();
        var targetUid = EntityUid.Invalid;
        var userUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            targetUid = SEntMan.SpawnEntity(targetPrototype, map.GridCoords);
            userUid = SEntMan.SpawnEntity(Human, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
        });
        await RunUntilSynced();

        await Client.WaitPost(() =>
            Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, "ru-RU"));
        await Server.WaitPost(() => act(userUid, targetUid, map.GridCoords));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var localization = Client.ResolveDependency<ILocalizationManager>();
            var expected = argument is { } value
                ? localization.GetString(message, (value.Name, localization.GetString(value.Loc)))
                : localization.GetString(message);
            var labels = CEntMan.System<Content.Client.Popups.PopupSystem>().WorldLabels.Select(label => label.Text);
            Assert.That(labels, Does.Contain(expected));
        });
    }
}
