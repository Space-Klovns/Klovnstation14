using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Squish;

/// <summary>
///     On an entity currently squished to a silly scale; restored when <see cref="EndTime"/> passes or the
///         component shuts down.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSquishSystem))]
public sealed partial class KsSquishedComponent : Component
{
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan EndTime;

    [DataField, AutoNetworkedField]
    public bool Horizontal;

    /// <summary>
    ///     How many squishes have stacked, up to the maximum the last call allowed.
    /// </summary>
    [DataField, AutoNetworkedField]
    public int Level = 1;

    [DataField, AutoNetworkedField]
    public Vector2 OriginalScale = Vector2.One;
}
