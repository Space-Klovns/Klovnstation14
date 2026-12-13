#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Examine;
using Content.Shared.Examine;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Examine;

/// <summary>
///     Fork examine lines come out in the order of their bands, not in the order of their spelling.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExaminePriority))]
public sealed class KsExamineOrderTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task BandsOrderLinesWhateverTheirText()
    {
        await Server.WaitAssertion(() =>
        {
            var uid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var examinedEvent = new ExaminedEvent(new FormattedMessage(), uid, uid, true, false);

            // Spelled so that sorting the text alone gives the reverse of the bands.
            using (examinedEvent.PushKsGroup("Hint", KsExaminePriority.Hint))
                examinedEvent.PushMarkup("A hint line");
            using (examinedEvent.PushKsGroup("Property", KsExaminePriority.Property))
                examinedEvent.PushMarkup("M property line");
            using (examinedEvent.PushKsGroup("State", KsExaminePriority.State))
                examinedEvent.PushMarkup("Z state line");
            examinedEvent.PushMarkup("B upstream line at the default priority");
            examinedEvent.PushMarkup("A size line at the end", -2);

            var text = examinedEvent.GetTotalMessage().ToMarkup();
            var order = new[] { "Z state", "M property", "A hint", "B upstream", "A size" };
            var positions = order.Select(line => text.IndexOf(line, StringComparison.Ordinal)).ToArray();

            Assert.That(positions, Does.Not.Contain(-1), $"A line is missing from the examine text:\n{text}");
            Assert.That(positions, Is.Ordered, $"The lines are not in band order:\n{text}");
        });
    }
}
