using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Shared._KS14.DodgingEffect;

[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState(fieldDeltas: true), AutoGenerateComponentPause]
[Access(typeof(DodgingEffectSystem))]
public sealed partial class DodgingEffectComponent : Component
{
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    [AutoNetworkedField]
    public TimeSpan Interval = TimeSpan.FromSeconds(0.1d);

    [DataField, ViewVariables(VVAccess.ReadWrite)]
    [AutoNetworkedField, AutoPausedField]
    public TimeSpan StartTime = TimeSpan.MinValue;

    [DataField, ViewVariables(VVAccess.ReadWrite)]
    [AutoNetworkedField, AutoPausedField]
    public TimeSpan TimeUntilNextEffect = TimeSpan.MinValue;

    [DataField, ViewVariables(VVAccess.ReadWrite)]
    [AutoNetworkedField, AutoPausedField]
    public TimeSpan TimeUntilFinished = TimeSpan.MaxValue;

    /// <summary>
    ///     Where it has been and when, oldest first, no further back than one effect lasts. Only on a client, which
    ///         draws them.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public List<DodgingEffectPoint> Data = [];
}

/// <summary>
///     An afterimage: where something dodging was, and when.
/// </summary>
public readonly record struct DodgingEffectPoint(EntityCoordinates Coordinates, TimeSpan Time);
