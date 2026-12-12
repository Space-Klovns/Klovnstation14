#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Missions;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Ownership;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     The world the mission tests share: a rule with a ledger that posts the tests' missions, a board and a contractor.
/// </summary>
public abstract class KsRaidMissionFixture : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    protected const int ClaimScrip = 5;
    protected const int PostedCount = 2;

    private readonly EntProtoId DefaultRuleProto = "KsTestMissionRule";

    /// <summary>
    ///     The rule a test world starts with; a fixture with a rule of its own overrides it.
    /// </summary>
    protected virtual EntProtoId RuleProto => DefaultRuleProto;

    protected readonly EntProtoId BoardProto = "KsTestMissionBoard";
    protected static readonly EntProtoId HumanPrototype = "MobHuman";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMissionRule
  components:
  - type: KsRaidLedger
    pointsType: KsTestMissionScrip
    startingScrip: 0
    sellRate: 1
  - type: KsRaidMissionLedger
    generators:
    - !type:KsTestMissionGenerator
      count: 2
      scrip: 5

- type: entity
  id: KsTestMissionBoard
  components:
  - type: Appearance
  - type: KsRaidMissionBoard
";

    protected TestMapData MissionMap = default!;
    protected EntityUid RuleUid;
    protected EntityUid BoardUid;
    protected EntityUid Contractor;
    protected readonly NetUserId UserU = new(Guid.NewGuid());

    protected async Task SetUpWorld()
    {
        MissionMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            RuleUid = SSpawnAtPosition(RuleProto, MissionMap.GridCoords);
            BoardUid = SSpawnAtPosition(BoardProto, MissionMap.GridCoords);
            Contractor = SSpawnAtPosition(HumanPrototype, MissionMap.GridCoords);
            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(Contractor, UserU);
        });
    }

    protected void StartRaid(int raidIndex)
    {
        var ev = new KsRaidStartedEvent(RuleUid, MissionMap.MapUid, raidIndex, raidIndex + 1, TimeSpan.FromMinutes(5));
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    protected Entity<KsRaidMissionLedgerComponent> Ledger()
    {
        return (RuleUid, SEntMan.GetComponent<KsRaidMissionLedgerComponent>(RuleUid));
    }

    protected static List<string> Labels(IEnumerable<KsRaidMissionEntry> missions)
    {
        return missions.Select(entry => ((KsTestMissionObjective) entry.Objective).Label).ToList();
    }

    protected List<KsRaidMissionEntry> BoardMissions(EntityUid boardUid)
    {
        return SEntMan.GetComponent<KsRaidMissionBoardComponent>(boardUid).Missions;
    }

    protected int OpenCountShown(EntityUid boardUid)
    {
        Assert.That(SEntMan.System<SharedAppearanceSystem>().TryGetData<int>(boardUid, KsRaidMissionBoardVisuals.OpenCount, out var open),
            "the board shows no open count");
        return open;
    }

    protected int GetScrip()
    {
        var scoring = SEntMan.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, UserU, out var entry) ? entry.Scrip : ledger.Comp.StartingScrip;
    }
}
