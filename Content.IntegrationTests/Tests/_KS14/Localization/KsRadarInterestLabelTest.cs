#nullable enable
using System.Numerics;
using System.Reflection;
using System.Text;
using Content.Client.Shuttles.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.UserInterface;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.RadarInterest;
using Content.Shared._KS14.ScanDiscoverable.Base;
using Content.Shared.Interaction;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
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

    /// <summary>
    ///     What the scanner's screen writes beside an interest is that label. Nothing headless draws, so the test calls the
    ///         control's Draw itself.
    /// </summary>
    [Test]
    public async Task TheScannerDrawsTheLabel()
    {
        var map = await Pair.CreateTestMap();
        await Client.WaitPost(() =>
            Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, "ru-RU"));
        await Server.WaitPost(() => SEntMan.SpawnEntity(_labelled, map.GridCoords));
        await RunUntilSynced();

        await Client.WaitAssertion(() =>
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            var control = new ShuttleNavControl();
            var font = new RecordingFont();
            typeof(BaseShuttleControl).GetField("Font", members)!.SetValue(control, font);
            control.Arrange(UIBox2.FromDimensions(Vector2.Zero, new Vector2(400f, 400f)));
            control.SetMatrix(new EntityCoordinates(map.CGridUid, map.GridCoords.Position), Angle.Zero);

            typeof(Control).GetMethod("Draw", members, [typeof(DrawingHandleScreen)])!
                .Invoke(control, [new KsRecordingDrawingHandle(Matrix3x2.Identity)]);

            Assert.That(font.Text.ToString(),
                Does.Contain(Client.ResolveDependency<ILocalizationManager>().GetString(Label)));
            control.Dispose();
        });
    }

    private sealed class RecordingFont : Font
    {
        public readonly StringBuilder Text = new();

        public override int GetAscent(float scale) => 1;
        public override int GetHeight(float scale) => 1;
        public override int GetDescent(float scale) => 0;
        public override int GetLineHeight(float scale) => 1;
        public override CharMetrics? GetCharMetrics(Rune rune, float scale, bool fallback = true) => null;
        public override float DrawCharOutline(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale, TextOutline outline, bool fallback = true) => 1f;

        public override float DrawChar(DrawingHandleBase handle, Rune rune, Vector2 baseline, float scale, Color color, bool fallback = true)
        {
            Text.Append(rune.ToString());
            return 1f;
        }
    }
}
