#nullable enable
using System;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.Systems;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     <see cref="NPCUtilitySystem.GetAdjustedScore"/> skips the power for 0 and 1, and must answer the same bits.
/// </summary>
public sealed class KsNpcAdjustedScoreTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task TestSameAsThePower()
    {
        var server = Pair.Server;

        await server.WaitAssertion(() =>
        {
            var utilitySystem = server.System<NPCUtilitySystem>();
            var random = new System.Random(1);

            for (var count = 1; count <= 14; count++)
            {
                for (var i = 0; i < 200; i++)
                {
                    var score = i switch
                    {
                        0 => 0f,
                        1 => 1f,
                        2 => float.NaN,
                        _ => random.NextSingle(),
                    };

                    var expected = Math.Clamp(MathF.Pow(score, 1 / (float)count), 0f, 1f);
                    Assert.That(BitConverter.SingleToInt32Bits(utilitySystem.GetAdjustedScore(score, count)),
                        Is.EqualTo(BitConverter.SingleToInt32Bits(expected)),
                        $"score {score}, {count} considerations");
                }
            }
        });
    }
}
