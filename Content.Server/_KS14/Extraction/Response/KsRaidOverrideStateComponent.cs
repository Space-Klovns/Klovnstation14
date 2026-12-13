using Content.Server._KS14.Extraction.Events;
using Robust.Shared.Map;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     On a raid map whose rule has a <see cref="KsRaidOverrideComponent"/>: how far the override has got. Raid maps are
///         never saved, so nothing here is data.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidOverrideSystem), Other = AccessPermissions.Read)]
public sealed partial class KsRaidOverrideStateComponent : Component
{
    [ViewVariables]
    public EntityUid RuleUid;

    /// <remarks>
    ///     <see cref="KsRaidOverrideStage.Aborted"/> is not final (owner ruling): <c>OnRaidPowerChanged</c> and
    ///         <c>OnArrived</c> start the crew again from the beginning.
    /// </remarks>
    [ViewVariables]
    public KsRaidOverrideStage Stage;

    [ViewVariables]
    public EntityUid? ConsoleUid;

    /// <summary>
    ///     The tile the crew stand at to work the console.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates ConsoleFront;

    /// <summary>
    ///     The living members of the squads that have reached the core.
    /// </summary>
    [ViewVariables]
    public HashSet<EntityUid> Crew = new();

    /// <summary>
    ///     While winding up, when it completes.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan WindUpEnd;

    /// <summary>
    ///     The rule's end time as it was before the override cut it; mirrors the rule's, so not paused with the entity.
    ///         Null when nothing is cut.
    /// </summary>
    [ViewVariables]
    public TimeSpan? OriginalEnd;

    /// <summary>
    ///     Started by an admin: the crew's death does not stop it.
    /// </summary>
    [ViewVariables]
    public bool Forced;

    /// <summary>
    ///     The Redacted have announced switching the power back on, once, and do not again.
    /// </summary>
    [ViewVariables]
    public bool PowerRestored;

    /// <summary>
    ///     The crew's switch-on has been sent and the bus has not followed yet: if it comes live as a remote change it
    ///         is theirs to announce. Cleared by any change of the bus.
    /// </summary>
    [ViewVariables]
    public bool RestoreRequested;

    /// <summary>
    ///     When the crew switch the plant back on, after the power went down while they held the console; null when
    ///         nothing is scheduled.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan? RestoreAt;
}
