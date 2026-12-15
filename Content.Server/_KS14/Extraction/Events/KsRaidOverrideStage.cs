namespace Content.Server._KS14.Extraction.Events;

public enum KsRaidOverrideStage : byte
{
    /// <summary>
    ///     Nothing under way: no crew has arrived, or the crew were wiped out. Starts when a squad reaches the core, or the
    ///         power comes back, with crew and power both there.
    /// </summary>
    Idle,

    /// <summary>
    ///     The crew are at the console, until <see cref="Response.KsRaidOverrideStateComponent.WindUpEnd"/>.
    /// </summary>
    WindingUp,

    /// <summary>
    ///     The purge is brought forward.
    /// </summary>
    Running,

    /// <summary>
    ///     Stopped by contractors or an admin, or the power cut. Not for good: it starts again, from the beginning,
    ///         when the power comes back or a new squad arrives at the core, while there are crew. Owner ruling: a stop is
    ///         never final, so contractors cannot end the override for good by stopping it once.
    /// </summary>
    Aborted,

    /// <summary>
    ///     Nothing more to gain: too little time left, no console, or the purge begun.
    /// </summary>
    Done,
}
