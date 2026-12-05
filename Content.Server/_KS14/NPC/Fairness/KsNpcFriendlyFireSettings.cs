namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Carelessness about friends in the line of fire (<see cref="KsNpcFriendlyFireSystem"/>), for the untrained: in some
///         spells of <see cref="SpellTime"/> the NPC fires with a friend in the way, and its rounds hit whoever they hit.
/// </summary>
[DataDefinition]
public sealed partial class KsNpcFriendlyFireSettings
{
    /// <summary>
    ///     The share of spells, from 0 to 1, in which it fires with a friend in the way rather than holding the shot.
    /// </summary>
    [DataField]
    public float FireAnywayChance = 0.5f;

    /// <summary>
    ///     How long one decision lasts: within a spell every shot, and every round of a burst, is held or taken alike.
    /// </summary>
    [DataField]
    public TimeSpan SpellTime = TimeSpan.FromSeconds(1);
}
