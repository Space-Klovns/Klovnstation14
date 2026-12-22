using Content.Server.Chat.Systems;

namespace Content.Server._KS14.Flood.Hive;

/// <summary>
/// Warns a station's crew when the infestation on their station reaches a new stage.
/// </summary>
public sealed partial class KsFloodAlertSystem : EntitySystem
{
    [Dependency] private ChatSystem _chatSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private EntityQuery<KsFloodStationAlertComponent> _stationAlertQuery = default!;

    private static readonly LocId Sender = "ks-flood-alert-sender";

    [SubscribeLocalEvent]
    private void OnKsFloodHiveCensus(ref KsFloodHiveCensusEvent args)
    {
        var state = _hiveSystem.GetState();
        foreach (var (stationUid, carpet) in args.StationCarpet)
        {
            var stage = _hiveSystem.GetStage(carpet.Count, state.InfectedHosts);
            var announcedStage = _stationAlertQuery.CompOrNull(stationUid)?.AnnouncedStage ?? 0;
            if (stage <= announcedStage)
                continue;

            EnsureComp<KsFloodStationAlertComponent>(stationUid).AnnouncedStage = stage;
            _chatSystem.DispatchStationAnnouncement(
                carpet.SampleUid,
                Loc.GetString(state.Stages[stage - 1].Announcement),
                Loc.GetString(Sender),
                colorOverride: Color.Orange);
        }
    }
}
