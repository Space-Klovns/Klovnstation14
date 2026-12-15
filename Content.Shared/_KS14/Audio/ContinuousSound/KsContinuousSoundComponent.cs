using Content.Shared._KS14.Serialization;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Audio.ContinuousSound;

/// <summary>
///     Which continuous sounds an entity is making, and since when. Only state: each client plays the clips.
///     Change it through <see cref="KsSharedContinuousSoundSystem.SetActive"/>, which adds this component when needed;
///         it stays once every sound is off.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true), AutoGenerateComponentPause]
[Access(typeof(KsSharedContinuousSoundSystem))]
public sealed partial class KsContinuousSoundComponent : Component
{
    /// <summary>
    ///     The sounds that are on, and when each turned on. Sounds listed in YAML are on from map init.
    /// </summary>
    [DataField(customTypeSerializer: typeof(KsTimeOffsetDictionarySerializer<ProtoId<KsContinuousSoundPrototype>>))]
    [AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<ProtoId<KsContinuousSoundPrototype>, TimeSpan> ActiveSince = new();

    /// <summary>
    ///     The sounds that turned off recently, and when. A client that hears of the change late joins the end clip
    ///         part way through, and a stop with no record here (a refused prediction, or one heard of long after)
    ///         is silent. Kept for <see cref="KsSharedContinuousSoundSystem.StoppedRecordLifetime"/>, pruned on the
    ///         next change and while idle by the server.
    /// </summary>
    [AutoNetworkedField, AutoPausedField, ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<ProtoId<KsContinuousSoundPrototype>, TimeSpan> StoppedAt = new();
}
