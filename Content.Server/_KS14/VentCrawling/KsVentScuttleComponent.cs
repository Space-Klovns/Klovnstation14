using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.VentCrawling;

/// <summary>
/// When someone in the pipes is next heard.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsVentScuttleSystem))]
public sealed partial class KsVentScuttleComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSound;
}
