using Content.Shared._KS14.Extraction.Response;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Response;

/// <summary>
///     On the extraction rule, next to <see cref="KsRaidResponseComponent"/>: the Redacted, once at the core, bring the
///         purge forward from a console there (<see cref="KsRaidOverrideSystem"/>). While they work it the countdown is
///         untouched; when they finish, it is cut to <see cref="Countdown"/>. Killing the crew or cutting the plant's
///         power stops it, and puts the time back as it was.
/// </summary>
[RegisterComponent, Access(typeof(KsRaidOverrideSystem), Other = AccessPermissions.Read)]
public sealed partial class KsRaidOverrideComponent : Component
{
    /// <summary>
    ///     The console, put at a raid's start on the free wall tile nearest the centre.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId<KsRaidResonatorControlComponent> Console;

    /// <summary>
    ///     Tiles, square, round the centre, searched for the console's place.
    /// </summary>
    [DataField]
    public int ConsoleSearchRadius = 6;

    /// <summary>
    ///     Tiles. A crew member this close to the console is working it.
    /// </summary>
    [DataField]
    public float WorkRange = 2f;

    /// <summary>
    ///     Tiles. A contractor may not stop the override while any of the crew is this close to the console.
    /// </summary>
    [DataField]
    public float DefenseRange = 5f;

    /// <summary>
    ///     How long the crew work before the countdown is cut. When it is up and none of them is within
    ///         <see cref="WorkRange"/>, the wind-up starts over.
    /// </summary>
    [DataField]
    public TimeSpan WindUp = TimeSpan.FromSeconds(45);

    /// <summary>
    ///     The time left once the override runs.
    /// </summary>
    [DataField]
    public TimeSpan Countdown = TimeSpan.FromMinutes(3);

    /// <summary>
    ///     It does not run unless it would cut at least this much off the raid. Asked as the wind-up starts, counting the
    ///         wind-up, and again as it completes.
    /// </summary>
    [DataField]
    public TimeSpan MinGain = TimeSpan.FromSeconds(60);

    /// <summary>
    ///     Whether the Redacted keep the plant on from the core: on arriving, and again <see cref="RestoreDelay"/> after
    ///         the power goes down while they hold the console, they switch the plant's generator and injector back on
    ///         (whoever switched them off). That undoes switches only: a cut cable, an unanchored or a destroyed machine
    ///         keeps the plant down until a contractor repairs it, and the override starts when they do.
    /// </summary>
    [DataField]
    public bool RestorePower = true;

    /// <summary>
    ///     How long after the power goes down, with the crew at the core, they switch it back on: what flipping a switch
    ///         off buys the contractors.
    /// </summary>
    [DataField]
    public TimeSpan RestoreDelay = TimeSpan.FromSeconds(20);

    /// <summary>
    ///     Whether each arriving member's post becomes the tile in front of the console, so the squad keeps coming back to it.
    /// </summary>
    [DataField]
    public bool HomeOnConsole = true;
}
