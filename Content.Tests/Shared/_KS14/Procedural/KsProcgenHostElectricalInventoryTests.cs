using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.NodeContainer.NodeGroups;
using NUnit.Framework;
using Robust.Shared.Maths;
using System.Threading;

namespace Content.Tests.Shared._KS14.Procedural;

[TestFixture]
public sealed class KsProcgenHostElectricalInventoryTests
{
    [Test]
    public void DraftCannotMergeIndependentHostCablesOfTheSameTier()
    {
        var origin = new Vector2i(0, 0);
        var far = new Vector2i(2, 0);
        var bridge = new Vector2i(1, 0);
        var inventory = new KsProcgenHostElectricalInventory(
            [new(origin, KsProcgenElectricalVoltage.High, true), new(far, KsProcgenElectricalVoltage.High, true)], [], [], []);

        Assert.That(inventory.PreservesSeparateNetworks([new("CableHV", bridge, KsProcgenElectricalVoltage.High)],
            CancellationToken.None), Is.False);
        Assert.That(inventory.PreservesSeparateNetworks([new("CableMV", bridge, KsProcgenElectricalVoltage.Medium)],
            CancellationToken.None), Is.True);
        Assert.That(inventory.PreservesSeparateNetworks([new("CableHV", new(1, 1), KsProcgenElectricalVoltage.High)],
            CancellationToken.None), Is.True);
    }

    [Test]
    public void ConverterLandingRequiresBothUnambiguousAnchoredCableTiersOnItsTile()
    {
        var cell = new Vector2i(-1, 2);
        var high = new KsProcgenHostCableFact(cell, KsProcgenElectricalVoltage.High, true);
        var medium = new KsProcgenHostCableFact(cell, KsProcgenElectricalVoltage.Medium, true);
        var neighbor = medium with { Cell = cell + new Vector2i(1, 0) };
        var converter = new KsProcgenHostConverterFact(cell, Substation: true, Anchored: true, WallMounted: true,
            InputEnabled: true, OutputEnabled: true);
        var complete = new KsProcgenHostElectricalInventory([high, medium], [converter], [], []);
        var adjacent = new KsProcgenHostElectricalInventory([high, neighbor], [converter], [], []);
        var duplicate = new KsProcgenHostElectricalInventory([high, medium, medium], [converter], [], []);
        var loose = new KsProcgenHostElectricalInventory([high, medium with { AnchoredNode = false }], [converter], [], []);

        Assert.That(complete.ConverterLandings, Is.EqualTo(1));
        Assert.That(adjacent.ConverterLandings, Is.Zero);
        Assert.That(duplicate.ConverterLandings, Is.Zero);
        Assert.That(duplicate.AmbiguousCableCells, Is.EqualTo(1));
        Assert.That(loose.ConverterLandings, Is.Zero);
        Assert.That(complete.PreservesCableLandings(duplicate), Is.False);
    }

    [Test]
    public void TerminalOrientationParticipatesInSnapshotIdentity()
    {
        var terminal = new KsProcgenHostTerminalFact(new Vector2i(0, 1), Angle.Zero, NodeGroupID.MVPower, true);
        var original = new KsProcgenHostElectricalInventory([], [], [], [terminal]);
        var rotated = new KsProcgenHostElectricalInventory([], [], [],
            [terminal with { Rotation = Angle.FromDegrees(90) }]);

        Assert.That(original.Matches(rotated), Is.False);
    }
}
