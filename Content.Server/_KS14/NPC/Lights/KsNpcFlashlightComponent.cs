using Content.Server._KS14.NPC.Perception;
using Content.Shared.Inventory;

namespace Content.Server._KS14.NPC.Lights;

/// <summary>
///     An NPC that switches on a flashlight it wears (in a pocket, on its belt, on its head) when it finds it hard to see
///         where it stands, and off again when it is lit, idle, hiding or as its fight goes. The lit light lets it see and
///         aim at what the cone covers, and gives it away. Does nothing without such a light; see
///         <see cref="KsNpcFlashlightSystem"/>.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsNpcFlashlightSystem))]
public sealed partial class KsNpcFlashlightComponent : Component
{
    /// <summary>
    ///     The worn slots a light is used from. A light in a bag or a storage belt is never used: the server counts a lit
    ///         light anywhere, players see it only in a worn slot.
    /// </summary>
    [DataField]
    public SlotFlags Slots = SlotFlags.POCKET | SlotFlags.BELT | SlotFlags.HEAD;

    /// <summary>
    ///     How often it looks at the light where it stands. The first look is spread over this from map init.
    /// </summary>
    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    ///     The light it sees where it stands, from 0 to 1, below which it switches its light on. Unset, its perception's
    ///         <see cref="NpcPerceptionComponent.DarkAimLightLevel"/>: where a hostile standing here would be shot at badly.
    ///         Unset with no perception, the light where it stands never switches it.
    /// </summary>
    [DataField]
    public float? OnBelowLevel;

    /// <summary>
    ///     It switches its light off once the light it sees passes <see cref="OnBelowLevel"/> times this; between the two
    ///         it leaves the light as it is.
    /// </summary>
    [DataField]
    public float OffAboveFactor = 2f;

    /// <summary>
    ///     How far behind its light's cone, in tiles, it samples the light where it stands, so its own light is not
    ///         counted. Small enough to stay inside the mob's own footprint.
    /// </summary>
    [DataField]
    public float SampleBehindDistance = 0.3f;

    /// <summary>
    ///     The least time its light stays on once switched on, and off once switched off: no flicker walking past a lamp.
    /// </summary>
    [DataField]
    public TimeSpan MinOnTime = TimeSpan.FromSeconds(4);

    /// <inheritdoc cref="MinOnTime"/>
    [DataField]
    public TimeSpan MinOffTime = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     How long it waits after its light refused to switch on (no cell, or a dead one) before it tries again, so the
    ///         fail click is not heard every check.
    /// </summary>
    [DataField]
    public TimeSpan FailedRetry = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     What it does with its light while it can see a hostile it has reacted to.
    /// </summary>
    [DataField]
    public KsNpcFlashlightCombatRule CombatRule = KsNpcFlashlightCombatRule.Keep;

    /// <summary>
    ///     Whether it switches its light off while it hides in a closet or holds still on purpose (playing dead, holding a
    ///         spot): an ambush waits dark.
    /// </summary>
    [DataField]
    public bool OffWhenConcealed = true;

    /// <summary>
    ///     Whether it switches its light off once it has stood still with no hostile in mind for <see cref="IdleTime"/>: a
    ///         guard standing in the dark listens in the dark, a patrol on the move shows a light.
    /// </summary>
    [DataField]
    public bool IdleOff = true;

    /// <inheritdoc cref="IdleOff"/>
    [DataField]
    public TimeSpan IdleTime = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The speed, in tiles per second, above which it counts as on the move rather than idle.
    /// </summary>
    [DataField]
    public float ActiveSpeed = 0.5f;

    /// <summary>
    ///     The light it wears in one of <see cref="Slots"/>, if any. Kept current as it equips and unequips things.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? LightUid;

    /// <summary>
    ///     When it next looks at the light where it stands.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan NextCheck;

    /// <summary>
    ///     Before this it leaves its light as it is: <see cref="MinOnTime"/>, <see cref="MinOffTime"/> and
    ///         <see cref="FailedRetry"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan NextSwitch;

    /// <summary>
    ///     When it was last seen moving faster than <see cref="ActiveSpeed"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan LastActiveAt;
}
