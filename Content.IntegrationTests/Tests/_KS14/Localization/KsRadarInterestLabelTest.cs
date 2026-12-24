#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.RadarInterest;
using Content.Shared._KS14.ScanDiscoverable.Base;
using Content.Shared.Interaction;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Localization;

/// <summary>
///     A mass scanner's labels are in the language of whoever reads them, whether the text comes from the prototype or
///         from the name of something discovered.
/// </summary>
[TestOf(typeof(KsRadarInterestSystem))]
public sealed class KsRadarInterestLabelTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Instance fields: these ids exist only in the test prototypes.
    private readonly EntProtoId _labelled = "KsTestLabelledInterest";
    private readonly EntProtoId _discoverable = "KsTestInterestDiscoverable";
    private readonly EntProtoId _scanner = "KsTestInterestScanner";

    private const string Label = "ks-scan-discovered-crude-oil-geyser";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestLabelledInterest
  components:
  - type: KsRadarInterest
    data:
      text: ks-scan-discovered-crude-oil-geyser

- type: entity
  id: KsTestInterestDiscoverable
  components:
  - type: KsScanDiscoverable
    trueName: ks-scan-discovered-crude-oil-geyser

- type: entity
  id: KsTestInterestScanner
  components:
  - type: KsDiscoveringScanner
";

    [Test]
    public async Task LabelsAreInTheReadersLanguage([Values] bool fromDiscoveredName)
    {
        var map = await Pair.CreateTestMap();
        await Client.WaitPost(() =>
            Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, "ru-RU"));

        var targetUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            if (!fromDiscoveredName)
            {
                targetUid = SEntMan.SpawnEntity(_labelled, map.GridCoords);
                return;
            }

            targetUid = SEntMan.SpawnEntity(_discoverable, map.GridCoords);
            var scannerUid = SEntMan.SpawnEntity(_scanner, map.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(targetUid, new InteractUsingEvent(scannerUid, scannerUid, targetUid, map.GridCoords));
            SEntMan.System<KsRadarInterestSystem>().AddInterest(targetUid, new KsRadarInterestData());
        });
        await RunUntilSynced();

        var netEntity = SEntMan.GetNetEntity(targetUid);
        await Client.WaitAssertion(() =>
        {
            var interestSystem = CEntMan.System<KsRadarInterestSystem>();
            Assert.That(interestSystem.StaticInterests.TryGetValue(netEntity, out var interest), Is.True, "precondition: sent");
            Assert.That(interestSystem.GetLabel(interest.Data),
                Is.EqualTo(Client.ResolveDependency<ILocalizationManager>().GetString(Label)));
        });
    }
}
