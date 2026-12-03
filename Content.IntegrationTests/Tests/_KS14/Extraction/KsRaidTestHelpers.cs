#nullable enable
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.GameTicking;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

public static class KsRaidTestHelpers
{
    /// <summary>
    ///     Starts the rule, as a preset does.
    /// </summary>
    public static async Task<EntityUid> StartRule(TestPair pair, EntProtoId ruleId)
    {
        EntityUid ruleUid = default;
        await pair.Server.WaitPost(() =>
        {
            Assert.That(pair.Server.System<GameTicker>().StartGameRule(ruleId, out ruleUid), Is.True, "the extraction rule should start");
        });

        return ruleUid;
    }

    /// <summary>
    ///     Runs ticks until the rule is in <paramref name="phase"/>, for at most <paramref name="capSeconds"/> of game
    ///         time. Fails, saying which phase it was waiting for and where the rule was instead, if the cap is hit.
    /// </summary>
    public static async Task WaitForPhase(TestPair pair, EntityUid ruleUid, KsRaidPhase phase, float capSeconds)
    {
        var tickRate = (float) pair.Server.ResolveDependency<IGameTiming>().TickRate;
        var capTicks = (int) (capSeconds * tickRate);

        for (var tick = 0; tick < capTicks; tick++)
        {
            if (GetPhase(pair, ruleUid) == phase)
                return;

            await pair.RunTicksSync(1);
        }

        Assert.Fail($"the rule never reached {phase} within {capSeconds} s, it was in {GetPhase(pair, ruleUid)}");
    }

    public static int SecondsToTicks(TestPair pair, float seconds)
    {
        return (int) (seconds * (float) pair.Server.ResolveDependency<IGameTiming>().TickRate);
    }

    public static KsRaidPhase GetPhase(TestPair pair, EntityUid ruleUid)
    {
        return pair.Server.EntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Phase;
    }
}
