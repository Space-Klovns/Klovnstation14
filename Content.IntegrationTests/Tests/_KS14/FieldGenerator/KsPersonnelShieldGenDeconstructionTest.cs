using Content.IntegrationTests.Tests.Interaction;
using NUnit.Framework;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.FieldGenerator;

/// <summary>
///     Content check on the live prototypes: the personnel forcefield generators (the extraction ones included) are
///         fixtures, so no tool takes them apart or unbolts them, while the atmospheric shield generator they were
///         split from stays an ordinary machine.
/// </summary>
public sealed class KsPersonnelShieldGenDeconstructionTest : InteractionTest
{
    private const string AtmosGen = "KsAtmosShieldGen";

    [Test]
    public async Task PersonnelGeneratorsStayAnchoredAndIntact([Values("KsPersonnelShieldGen", "KsRaidPersonnelShieldGen")] string id)
    {
        if (!Server.ProtoMan.HasIndex<EntityPrototype>(id))
            Assert.Ignore($"{id} is module data and the module is not here.");

        await SpawnTarget(id);

        await InteractUsing(Wrench);
        await InteractUsing(Screw);
        await InteractUsing(Pry);
        await InteractUsing(Weld);

        Assert.That(Xform(Target!.Value).Anchored, Is.True, "a wrench must not unanchor it");
        AssertPrototype(id);
    }

    [Test]
    public async Task AtmosGeneratorCanStillBeUnanchored()
    {
        await SpawnTarget(AtmosGen);

        await InteractUsing(Wrench);

        Assert.That(Xform(Target!.Value).Anchored, Is.False, "the atmos generator stays a normal machine");
    }
}
