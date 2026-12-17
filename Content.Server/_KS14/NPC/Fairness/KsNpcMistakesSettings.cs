namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     The mistakes a raid NPC now and then makes where a player can see them: reloading in the open
///         (<see cref="KsNpcOpenReloadSystem"/>), and freezing for a moment when a comrade drops beside it
///         (<see cref="KsNpcHesitationSystem"/>). Each is off at its defaults.
/// </summary>
[DataDefinition]
public sealed partial class KsNpcMistakesSettings
{
    /// <summary>
    ///     The chance, from 0 to 1, that once its magazine runs dry it reloads where it stands rather than from cover. Rolled
    ///         once per magazine run dry, for an HTN that asks (<c>OpenReloadDuePrecondition</c>: the operatives').
    /// </summary>
    [DataField]
    public float OpenReloadChance;

    /// <summary>
    ///     How long a roll of <see cref="OpenReloadChance"/> stands: the reload it was rolled for goes by it, and a magazine
    ///         run dry again within it is not rolled for again.
    /// </summary>
    [DataField]
    public TimeSpan OpenReloadRollCooldown = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     The least it holds fire when a comrade drops near it. Each fall draws a time between this and
    ///         <see cref="MaxHesitateTime"/>.
    /// </summary>
    [DataField]
    public TimeSpan MinHesitateTime;

    /// <summary>
    ///     The most it holds fire when a comrade drops near it. Zero: it never hesitates.
    /// </summary>
    [DataField]
    public TimeSpan MaxHesitateTime;

    /// <summary>
    ///     How near, in tiles, a comrade must drop for it to hesitate.
    /// </summary>
    [DataField]
    public float HesitateRange = 8f;

    /// <summary>
    ///     Whether it must have the comrade in sight as it drops: one it cannot see fall does not shake it.
    /// </summary>
    [DataField]
    public bool HesitateNeedsSight = true;

    /// <summary>
    ///     How long after its <c>Shaken</c> callout (its voice set's line as it hesitates, if it has one) it says it again.
    /// </summary>
    [DataField]
    public TimeSpan ShakenLineCooldown = TimeSpan.FromSeconds(5);
}
