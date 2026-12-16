namespace Content.Server._KS14.NPC.Storage;

/// <summary>
///     What an NPC believes about the lockers and crates it goes to for a gun: the ones that fooled it, which it leaves
///         alone for a while, and the ones it has seen standing open, which it knows to be worth a look.
///     <para>
///         Added when first needed: an NPC without one behaves as one with the defaults. Expired no-gos are dropped when
///             added to, not on a timer.
///     </para>
/// </summary>
[RegisterComponent]
[Access(typeof(NpcStorageSystem))]
public sealed partial class NpcStorageUserComponent : Component
{
    public static readonly TimeSpan DefaultForgetAfter = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     How long a storage that would not open for it, though it believed it would, stays a no-go.
    /// </summary>
    [DataField]
    public TimeSpan ForgetAfter = DefaultForgetAfter;

    /// <summary>
    ///     Each no-go storage, and when it stops being one.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> NoGoStorages = new();

    /// <summary>
    ///     Storages it has seen open, which it believes hold what they held then.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> SeenOpenStorages = new();
}
