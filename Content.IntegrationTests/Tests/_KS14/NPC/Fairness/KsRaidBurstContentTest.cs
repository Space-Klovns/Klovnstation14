#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.NPC.Fairness;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     The burst settings the extraction module gives its NPCs reach them: the regular NT troopers and the Redacted (through the
///         response rule's arrival components) fire in bursts, the elites do not. Ignored when the private module is not checked
///         out, since the ids belong to it.
/// </summary>
public sealed class KsRaidBurstContentTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly ProtoId<RandomHumanoidSettingsPrototype> _regularTrooper = "KsRaidOperativeNtArmedPistol";
    private readonly ProtoId<RandomHumanoidSettingsPrototype> _eliteTrooper = "KsRaidEliteOperativeNtArmedXL8";

    [Test]
    public async Task TestBurstsReachTheRegularsAndTheRedactedButNotTheElites()
    {
        var protoMan = Pair.Server.ProtoMan;
        var factory = Pair.Server.EntMan.ComponentFactory;
        var fairnessName = factory.GetComponentName<KsNpcFairnessComponent>();

        // Read on the server thread, asserted (or ignored) on the test's: an ignore raised inside the callback kills the server.
        var hasModule = false;
        var regularRounds = 0;
        var eliteRounds = 0;
        var redactedResponseRules = 0;

        await Pair.Server.WaitPost(() =>
        {
            var hasRegular = protoMan.TryIndex(_regularTrooper, out var regular);
            var hasElite = protoMan.TryIndex(_eliteTrooper, out var elite);
            if (!hasRegular || !hasElite || regular == null || elite == null)
                return;

            hasModule = true;
            regularRounds = GetBurst(regular.Components, fairnessName)?.MaxRounds ?? 0;
            eliteRounds = GetBurst(elite.Components, fairnessName)?.MaxRounds ?? 0;

            foreach (var prototype in protoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract || !prototype.TryComp<KsRaidResponseComponent>(out var responseComponent, factory))
                    continue;

                if (GetBurst(responseComponent.ArrivalComponents, fairnessName) is { MaxRounds: > 0 })
                    redactedResponseRules++;
            }
        });

        if (!hasModule)
            Assert.Ignore("The extraction module is not checked out.");

        Assert.That(regularRounds, Is.GreaterThan(0), "the regular NT trooper fires in bursts");
        Assert.That(eliteRounds, Is.EqualTo(0), "the NT elite is left as it was");
        Assert.That(redactedResponseRules, Is.GreaterThan(0), "a response rule's arrival components give the Redacted bursts");
    }

    private static KsNpcBurstSettings? GetBurst(ComponentRegistry? registry, string fairnessName)
    {
        return registry != null && registry.TryGetValue(fairnessName, out var entry) && entry.Component is KsNpcFairnessComponent fairness
            ? fairness.Burst
            : null;
    }
}
