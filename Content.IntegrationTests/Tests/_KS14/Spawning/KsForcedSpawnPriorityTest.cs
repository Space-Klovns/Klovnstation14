using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Station.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared.Preferences;
using NUnit.Framework;

namespace Content.IntegrationTests.Tests._KS14.Spawning;

/// <summary>
///     <c>klovn.spawn.forced_priority</c> decides where everyone spawns without touching what they have saved.
/// </summary>
[TestFixture]
[TestOf(typeof(StationSpawningSystem))]
public sealed class KsForcedSpawnPriorityTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true, Connected = false };

    private HumanoidCharacterProfile Apply(HumanoidCharacterProfile profile)
    {
        return Server.System<StationSpawningSystem>().KsApplyForcedSpawnPriority(profile)!;
    }

    [TestCase("cryosleep", SpawnPriorityPreference.Cryosleep)]
    [TestCase("Arrivals", SpawnPriorityPreference.Arrivals)]
    [TestCase("NONE", SpawnPriorityPreference.None)]
    public async Task EveryoneSpawnsByTheForcedPriority(string forced, SpawnPriorityPreference expected)
    {
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, forced);

        await Server.WaitAssertion(() =>
        {
            foreach (var own in new[] { SpawnPriorityPreference.None, SpawnPriorityPreference.Arrivals, SpawnPriorityPreference.Cryosleep })
            {
                var saved = HumanoidCharacterProfile.DefaultWithSpecies().WithSpawnPriorityPreference(own);

                Assert.That(Apply(saved).SpawnPriority, Is.EqualTo(expected), $"a character that chose {own}");
                Assert.That(saved.SpawnPriority, Is.EqualTo(own), "the saved character is left as it was");
            }
        });
    }

    [Test]
    public async Task NothingIsForcedByDefaultOrByNonsense([Values("", "  ", "sideways", "7")] string value)
    {
        await OverrideCVar(Side.Server, KsCCVars.ForcedSpawnPriority, value);

        await Server.WaitAssertion(() =>
        {
            var saved = HumanoidCharacterProfile.DefaultWithSpecies().WithSpawnPriorityPreference(SpawnPriorityPreference.Cryosleep);
            Assert.That(Apply(saved), Is.SameAs(saved), "each character keeps its own choice");
        });
    }
}
