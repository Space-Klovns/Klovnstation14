using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Speczones;
using Content.Server.GameTicking;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Speczones;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Speczones;

/// <summary>
///     Speczones through real rounds, one after another: other tests' rounds do without them (<c>PoolManager.TestCvars</c>),
///         and <see cref="KsSpeczoneTest"/> calls the round start itself.
/// </summary>
[TestFixture]
[TestOf(typeof(SpeczoneSystem))]
public sealed class KsSpeczoneRoundTest : GameTest
{
    public override PoolSettings PoolSettings => new() { DummyTicker = false, Dirty = true };

    [Test]
    public async Task EveryRoundLoadsEverySpeczoneAnew()
    {
        await OverrideCVar(Side.Server, KsCCVars.SpeczonesEnabled, true);

        var expected = SProtoMan.EnumeratePrototypes<SpeczonePrototype>().Select(prototype => prototype.ID).ToList();
        Assert.That(expected, Is.Not.Empty, "precondition: there are speczones to load");

        EntityUid[] lastRound = [];
        for (var round = 1; round <= 2; round++)
        {
            await Server.WaitPost(() => SEntMan.System<GameTicker>().RestartRound());
            await Pair.RunTicksSync(5);

            await Server.WaitAssertion(() =>
            {
                var speczones = SEntMan.AllEntities<SpeczoneComponent>().ToList();
                Assert.That(speczones.Select(speczone => speczone.Comp.PrototypeId.Id), Is.EquivalentTo(expected), $"round {round}");
                Assert.That(speczones.Select(speczone => speczone.Owner).Intersect(lastRound), Is.Empty, "none left from the round before");
                Assert.That(SEntMan.System<SpeczoneSystem>().GetSpeczoneEntities().Count(), Is.EqualTo(expected.Count));
                lastRound = speczones.Select(speczone => speczone.Owner).ToArray();
            });
        }
    }
}
