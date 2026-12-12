#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Chemistry.Components;
using Content.Shared._Starlight.Plumbing;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     What a pill holds is set in one place, its prototype. Everything that presses pills must stay within it, or it
///         makes pills that are truncated, and the plumbing press must be able to stage as much as it presses.
/// </summary>
[TestFixture]
[TestOf(typeof(ChemMasterComponent))]
public sealed class KsPillCapacityTest : GameTest
{
    private static readonly EntProtoId PillPrototype = "Pill";
    private static readonly EntProtoId ChemMasterPrototype = "ChemMaster";
    private static readonly EntProtoId PillPressPrototype = "PlumbingPillPress";
    private static readonly string[] PressBuffers = ["buffer", "stagingEast", "stagingWest"];

    [Test]
    public async Task PillPressesStayWithinWhatAPillHolds()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;

            Assert.That(SProtoMan.Index(PillPrototype).TryGetComponent<SolutionComponent>(out var pill, factory), Is.True);
            var capacity = pill!.Solution.MaxVolume;

            Assert.That(SProtoMan.Index(ChemMasterPrototype).TryGetComponent<ChemMasterComponent>(out var chemMaster, factory), Is.True);
            Assert.That(FixedPoint2.New(chemMaster!.PillDosageLimit), Is.LessThanOrEqualTo(capacity),
                "The ChemMaster must not press more into a pill than it holds.");

            var pressLimit = FixedPoint2.New(PlumbingPillPressSetDosageMessage.KsMaxDosage);
            Assert.That(pressLimit, Is.LessThanOrEqualTo(capacity), "The plumbing press must not press more into a pill than it holds.");

            Assert.That(SProtoMan.Index(PillPressPrototype).TryGetComponent<SolutionManagerComponent>(out var press, factory), Is.True);
            var buffers = press!.SolutionData.ToDictionary(pair => pair.Key, pair => pair.Value);
            foreach (var name in PressBuffers)
            {
                Assert.That(buffers.TryGetValue(name, out var buffer), Is.True, $"The plumbing press has no {name} solution.");
                Assert.That(buffer!.MaxVolume, Is.GreaterThanOrEqualTo(pressLimit), $"The {name} solution must hold the biggest pill the press makes.");
                Assert.That(buffer.MaxVolume, Is.LessThanOrEqualTo(capacity), $"The {name} solution is bigger than a pill, which could never be pressed whole.");
            }
        });
    }
}
