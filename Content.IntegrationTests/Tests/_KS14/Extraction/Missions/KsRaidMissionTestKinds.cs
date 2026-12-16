using System.Collections.Generic;
using Content.Server._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     A mission kind of the tests' own, so the framework is tested without any real kind: its label says which raid
///         posted it and how many missions were posted before.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsTestMissionObjective : KsRaidMissionObjective
{
    [DataField]
    public string Label = string.Empty;

    public override KsRaidMissionDisplay Describe()
    {
        return new KsRaidMissionDisplay("ks-test-mission");
    }
}

public sealed partial class KsTestMissionGenerator : KsRaidMissionGenerator
{
    [DataField]
    public int Count = 2;

    [DataField]
    public int Scrip = 5;

    public override void Generate(in KsRaidMissionGenerationArgs args, List<KsRaidMissionEntry> output)
    {
        for (var index = 0; index < Count; index++)
        {
            output.Add(new KsRaidMissionEntry(
                new KsTestMissionObjective { Label = $"{args.RaidIndex}:{index}:{args.Previous.Count}" },
                new KsRaidScripReward { Amount = Scrip }));
        }
    }
}
