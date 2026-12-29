#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Windows.AirAlarm;
using Content.Client.Atmos.Monitor.UI.Widgets;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Monitor;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     Both air alarm windows show all reagent vapor in the air as one line of fumes.
/// </summary>
[TestOf(typeof(SensorInfo))]
public sealed class KsAirAlarmFumesTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task BothWindowsShowFumes()
    {
        await Pair.Client.WaitAssertion(() =>
        {
            var localization = Pair.Client.ResolveDependency<ILocalizationManager>();
            var stock = new SensorInfo(MakeData(0f), "sensor");
            stock.ChangeData(MakeData(2.5f));
            stock.ChangeData(MakeData(2.5f));
            var fresh = new SensorInfo(MakeData(2.5f), "sensor");
            var tgui = new KsTguiAirAlarmSensorSection(MakeData(2.5f), "sensor");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(FumesLines(fresh), Is.EqualTo(1), "The stock window opens without fumes: SensorInfo.xaml.cs's constructor lost its call to KsUpdateFumes.");
                Assert.That(FumesLines(stock), Is.EqualTo(1), "The stock window doesn't show fumes once: SensorInfo.xaml.cs ChangeData lost its call to KsUpdateFumes.");
                Assert.That(All<KsTguiLabeledListItem>(tgui).Count(item => item.Label == localization.GetString("ks-air-alarm-fumes") && item.Text?.Contains("2.5") == true),
                    Is.EqualTo(1), "The tgui window doesn't show fumes.");
            }

            int FumesLines(SensorInfo sensorInfo)
            {
                var line = localization.GetString("ks-air-alarm-fumes-line", ("amount", "2.5"), ("percentage", "20"));
                return All<RichTextLabel>(sensorInfo).Count(label => label.GetMessage() == line);
            }
        });
    }

    private static IEnumerable<T> All<T>(Control control) where T : Control
    {
        return control.Children.SelectMany(child => child is T found ? All<T>(child).Prepend(found) : All<T>(child));
    }

    private static AtmosSensorData MakeData(float vaporMoles)
    {
        var gases = new Dictionary<Gas, float> { [Gas.Oxygen] = 10f };
        return new AtmosSensorData(101f, 293f, 10f, AtmosAlarmType.Normal, gases, new AtmosAlarmThreshold(), new AtmosAlarmThreshold(),
            new Dictionary<Gas, AtmosAlarmThreshold> { [Gas.Oxygen] = new() })
        {
            KsVaporMoles = vaporMoles,
        };
    }
}
