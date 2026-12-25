using Robust.Shared.Player;

namespace Content.Server._KS14.ZLevel;

/// <summary>
///     On a sound sent to players on the z-levels below it: which of them <see cref="KsZLevelAudioPvsSystem"/> sends it
///         to, so that it takes back only the overrides it gave.
/// </summary>
[RegisterComponent, Access(typeof(KsZLevelAudioPvsSystem))]
public sealed partial class KsZLevelLeakedAudioComponent : Component
{
    [ViewVariables]
    public HashSet<ICommonSession> Listeners = [];
}
