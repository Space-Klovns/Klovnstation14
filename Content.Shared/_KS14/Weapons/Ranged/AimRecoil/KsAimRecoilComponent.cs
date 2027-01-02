using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Ranged.AimRecoil;

/// <summary>
///     Gives a gun recoil its shooter can fight: each round a player fires turns their aim about them, off where their
///         mouse points, and it comes back once they stop. The crosshair is drawn where the aim is. The gun's random
///         spread is a separate thing and goes on top.
///     Only what a player asks for is pushed. An NPC aims through the gun's own methods and never feels it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsAimRecoilSystem))]
public sealed partial class KsAimRecoilComponent : Component
{
    /// <summary>
    ///     How far each round of a spray turns the aim, in order, and over again from the start once it runs out.
    ///         Positive is counter-clockwise. A pattern adding up to about nothing swings out and back.
    /// </summary>
    [DataField(required: true)]
    public List<Angle> Pattern = [];

    /// <summary>
    ///     How much of each push is chance: 0.2 is anywhere from 80% to 120% of the pattern's.
    /// </summary>
    [DataField]
    public float Variance = 0.2f;

    /// <summary>
    ///     The furthest the aim is ever pushed, either way.
    /// </summary>
    [DataField]
    public Angle MaxOffset = Angle.FromDegrees(8);

    /// <summary>
    ///     How long after the gun could have fired again the aim starts to come back. Counted from then, and not from the
    ///         shot, so that holding the trigger never lets it recover, whatever the rate of fire.
    /// </summary>
    [DataField]
    public TimeSpan RecoveryDelay = TimeSpan.FromSeconds(0.1);

    /// <summary>
    ///     How long the aim takes to come all the way back.
    /// </summary>
    [DataField]
    public TimeSpan RecoveryTime = TimeSpan.FromSeconds(0.35);

    /// <summary>
    ///     How far the aim was pushed as of the last round. Read it with <see cref="KsAimRecoilSystem.GetOffset"/>, which
    ///         counts what has been recovered since.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public Angle Offset;

    /// <summary>
    ///     When <see cref="Offset"/> starts to come back.
    /// </summary>
    [ViewVariables, AutoNetworkedField, AutoPausedField]
    public TimeSpan RecoveryStart;

    /// <summary>
    ///     Rounds fired since the aim was last fully recovered: the place in <see cref="Pattern"/>.
    /// </summary>
    [ViewVariables, AutoNetworkedField]
    public int ShotIndex;
}
