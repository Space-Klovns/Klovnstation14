using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Ranged.MovementSpread;

/// <summary>
///     Widens a gun's spread while its shooter moves, by how fast and which way they go relative to where they aim. Each
///         way has its own amount, and half the speed gives half of it: walking costs less than running.
///     Only what a player fires is widened, as with <see cref="AimRecoil.KsAimRecoilComponent"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsMovementSpreadSystem))]
public sealed partial class KsMovementSpreadComponent : Component
{
    /// <summary>
    ///     Added to the width of the spread, side to side, when running straight at what is aimed at.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle Toward;

    /// <summary>
    ///     Added when running straight away from it.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle Away;

    /// <summary>
    ///     Added when running straight across.
    /// </summary>
    [DataField, AutoNetworkedField]
    public Angle Sideways;

    /// <summary>
    ///     The speed that gives the full amounts, in tiles a second: a run. Going faster adds no more.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float FullSpeed = 5.5f;
}
