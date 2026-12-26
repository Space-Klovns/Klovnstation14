using Content.Shared._KS14.Power;

namespace Content.Server._KS14.Extraction.Power;

// The plant's generator, which every strip hangs on: a job of its own, and nothing for any other job until it is on.
public sealed partial class KsRaidRepairDispatchSystem
{
    [Dependency] private EntityQuery<KsRaidPowerComponent> _raidPowerQuery = default!;

    [SubscribeLocalEvent]
    private void OnPowerSwitched(ref KsPowerSwitchedEvent args)
    {
        if (Transform(args.MachineUid).MapUid is { } raidMapUid &&
            _raidPowerQuery.TryComp(raidMapUid, out var powerComponent) &&
            powerComponent.Generator == args.MachineUid)
            _raidMapsToLookOver.Add(raidMapUid);
    }

    /// <summary>
    ///     A machine bolted or unbolted, or going with its deletion, need not change any district's power: the generator
    ///         bolted down again with every relay open lights nothing.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<KsPowerSwitchComponent> entity, ref AnchorStateChangedEvent args)
    {
        if (Transform(entity).MapUid is { } raidMapUid)
            _raidMapsToLookOver.Add(raidMapUid);
    }

    /// <summary>
    ///     The raid map's generator, if the crew may work with it: not gone, bolted down, and not cut from afar.
    /// </summary>
    private bool TryGetWorkableGenerator(EntityUid raidMapUid, out EntityUid generatorUid)
    {
        generatorUid = default;
        if (!_raidPowerQuery.TryComp(raidMapUid, out var powerComponent) ||
            powerComponent.CutRemotely ||
            powerComponent.Generator is not { } uid ||
            !IsStanding(uid))
            return false;

        generatorUid = uid;
        return true;
    }
}
