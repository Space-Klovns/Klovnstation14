using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Light;

/// <summary>
///     Appearance keys of a light an alarm holds in its own look.
/// </summary>
[Serializable, NetSerializable]
public enum KsAlarmLightVisuals : byte
{
    /// <summary>
    ///     A <see cref="Color"/>: what the light's lamp sprite shows, the alarm's colour while one holds the light and
    ///         the light's own when none does.
    /// </summary>
    LampColor,
}
