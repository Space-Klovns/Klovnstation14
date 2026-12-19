#nullable enable
using System.Collections.Generic;
using Content.Client._KS14.Chemistry.ChemMaster;
using Content.Shared._KS14.Chemistry.ChemMaster;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     What both ChemMaster windows put in their output fields: a remembered value over the computed one, clamped to
///         what the field allows, and a remembered label only until the machine forgets it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsChemMasterOutputFields))]
public sealed class KsChemMasterOutputFieldsTest
{
    private const uint DosageLimit = 30;

    private static ChemMasterBoundUserInterfaceState State(KsChemMasterRemembered remembered, bool updateLabel = false)
    {
        return new ChemMasterBoundUserInterfaceState(
            ChemMasterMode.Transfer, ChemMasterSortingType.None, null, null, new List<ReagentQuantity>(), FixedPoint2.Zero,
            selectedPillType: 0, pillDosageLimit: DosageLimit, updateLabel: updateLabel, ChemMasterDrawSource.Internal, valveOpen: false)
        {
            KsRemembered = remembered,
        };
    }

    [Test]
    public void ComputedValuesWhenNothingIsRemembered()
    {
        var state = State(default);

        Assert.That(KsChemMasterOutputFields.PillDosage(state, outputVolume: 100), Is.EqualTo((int) DosageLimit), "All of the output, up to what a pill holds.");
        Assert.That(KsChemMasterOutputFields.PillDosage(state, outputVolume: 12), Is.EqualTo(12));
        Assert.That(KsChemMasterOutputFields.PillNumber(state, outputVolume: 100, pillNumberMax: 7, dosage: 10), Is.EqualTo(7), "As many as fit, up to the room.");
        Assert.That(KsChemMasterOutputFields.PillNumber(state, outputVolume: 100, pillNumberMax: 50, dosage: 10), Is.EqualTo(10));
        Assert.That(KsChemMasterOutputFields.BottleDosage(state, outputVolume: 100, bottleAmountMax: 60), Is.EqualTo(60));
    }

    [Test]
    public void RememberedValuesBeatComputedOnesAndAreClamped()
    {
        var state = State(new KsChemMasterRemembered { PillDosage = 5, PillNumber = 3, BottleDosage = 8 });

        Assert.That(KsChemMasterOutputFields.PillDosage(state, outputVolume: 100), Is.EqualTo(5));
        Assert.That(KsChemMasterOutputFields.PillNumber(state, outputVolume: 100, pillNumberMax: 50, dosage: 5), Is.EqualTo(3));
        Assert.That(KsChemMasterOutputFields.BottleDosage(state, outputVolume: 100, bottleAmountMax: 60), Is.EqualTo(8));

        // The container the output goes to may have less room now than when the numbers were remembered.
        Assert.That(KsChemMasterOutputFields.PillNumber(state, outputVolume: 100, pillNumberMax: 2, dosage: 5), Is.EqualTo(2));
        Assert.That(KsChemMasterOutputFields.BottleDosage(state, outputVolume: 100, bottleAmountMax: 4), Is.EqualTo(4));
        Assert.That(KsChemMasterOutputFields.PillNumber(state, outputVolume: 100, pillNumberMax: -1, dosage: 5), Is.EqualTo(0), "No room is no pills.");

        var tooBig = State(new KsChemMasterRemembered { PillDosage = DosageLimit + 10 });
        Assert.That(KsChemMasterOutputFields.PillDosage(tooBig, outputVolume: 100), Is.EqualTo((int) DosageLimit));
    }

    [Test]
    public void NoPillsWithAZeroDosage()
    {
        Assert.That(KsChemMasterOutputFields.PillNumber(State(default), outputVolume: 100, pillNumberMax: 50, dosage: 0), Is.EqualTo(0));
    }

    [Test]
    public void RememberedLabelStaysUntilForgotten()
    {
        var label = new KsRememberedLabel();
        var generated = 0;
        string Generate()
        {
            generated++;
            return "made";
        }

        Assert.That(label.TryGetLabel(State(new KsChemMasterRemembered { Label = "mine" }), typing: false, Generate, out var shown), Is.True);
        Assert.That(shown, Is.EqualTo("mine"));

        Assert.That(label.TryGetLabel(State(new KsChemMasterRemembered { Label = "mine" }), typing: true, Generate, out _), Is.False,
            "A label being typed is left alone.");

        Assert.That(label.TryGetLabel(State(default), typing: true, Generate, out _), Is.False,
            "A remembered label forgotten while typing waits until the player is done.");

        Assert.That(label.TryGetLabel(State(default), typing: false, Generate, out shown), Is.True, "A forgotten label is replaced by a made one.");
        Assert.That(shown, Is.EqualTo("made"));

        Assert.That(label.TryGetLabel(State(default), typing: false, Generate, out _), Is.False, "A made label is kept until the machine asks for a new one.");
        Assert.That(label.TryGetLabel(State(default, updateLabel: true), typing: false, Generate, out _), Is.True);
        Assert.That(generated, Is.EqualTo(2));
    }
}
