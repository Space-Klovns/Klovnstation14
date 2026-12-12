using Content.Server._Starlight.Plumbing.Components;

namespace Content.Server._Starlight.Plumbing.EntitySystems;

public sealed partial class PlumbingDeviceSystem
{
    /// <summary>
    ///     The devices due this tick, kept between ticks so the update allocates nothing.
    /// </summary>
    private readonly List<(EntityUid Uid, PlumbingDeviceComponent Device)> _devicesToUpdate = new();
}
