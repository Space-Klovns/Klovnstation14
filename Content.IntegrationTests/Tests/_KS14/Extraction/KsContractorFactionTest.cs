#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What the contractors' faction fights. Hostility needs both factions to list each other, so each pair is read
///         through the faction system, which asks both. A content test: it is the faction data that is checked. The
///         contractors' faction is the module's, so without the module the tests are ignored.
/// </summary>
[TestFixture]
[TestOf(typeof(NpcFactionSystem))]
public sealed class KsContractorFactionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = false };

    private readonly ProtoId<NpcFactionPrototype> _contractor = "KsContractor";
    private readonly ProtoId<NpcFactionPrototype> _nanoTrasen = "NanoTrasen";
    private readonly ProtoId<NpcFactionPrototype> _nanoTrasenOperative = "KsNanoTrasenOperative";
    private readonly ProtoId<NpcFactionPrototype> _redacted = "KsRedacted";
    private readonly ProtoId<NpcFactionPrototype> _syndicate = "Syndicate";

    private readonly ProtoId<NpcFactionPrototype>[] _enemies =
    [
        "KsNanoTrasenOperative", "KsRedacted", "Syndicate", "SimpleHostile", "Xeno", "Zombie", "Dragon", "AllHostile", "Wizard",
        "Xenoborg",
    ];

    private void RequireModule()
    {
        if (!SProtoMan.HasIndex(_contractor))
            Assert.Ignore("The contractors' faction is module data and the module is not here.");
    }

    [Test]
    public async Task ContractorsAndTheFightingFactionsAreHostileToEachOther()
    {
        RequireModule();
        await Server.WaitAssertion(() =>
        {
            var factions = Server.System<NpcFactionSystem>();
            foreach (var enemy in _enemies)
            {
                Assert.That(factions.IsFactionHostile(_contractor, enemy), Is.True, $"{enemy} and the contractors should fight on sight");
            }
        });
    }

    [Test]
    public async Task ContractorsAreNotHostileToTheirOwnOrToNanoTrasen()
    {
        RequireModule();
        await Server.WaitAssertion(() =>
        {
            var factions = Server.System<NpcFactionSystem>();
            Assert.That(factions.IsFactionHostile(_contractor, _contractor), Is.False, "contractors may fight each other, but not by faction");
            Assert.That(factions.IsFactionHostile(_contractor, _nanoTrasen), Is.False, "the station's crew is not their quarrel");
        });
    }

    [Test]
    public async Task TheNanoTrasenParamilitaryAndTheRedactedAreNotHostileToEachOther()
    {
        await Server.WaitAssertion(() =>
        {
            var factions = Server.System<NpcFactionSystem>();
            Assert.That(factions.IsFactionHostile(_nanoTrasenOperative, _redacted), Is.False);
            Assert.That(factions.IsFactionHostile(_redacted, _nanoTrasenOperative), Is.False);
        });
    }

    /// <summary>
    ///     The upstream factions got their half of the hostility from a partial: it adds to what they had, not replaces.
    /// </summary>
    [Test]
    public async Task TheFactionsKeepTheirOtherHostility()
    {
        RequireModule();
        await Server.WaitAssertion(() =>
        {
            var factions = Server.System<NpcFactionSystem>();
            Assert.That(factions.IsFactionHostile(_syndicate, _nanoTrasen), Is.True, "Syndicate should still fight NanoTrasen");
            Assert.That(factions.IsFactionHostile(_redacted, _nanoTrasen), Is.True, "the Redacted should still fight NanoTrasen");
        });
    }
}
