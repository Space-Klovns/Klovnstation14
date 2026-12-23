namespace Content.Server._KS14.ClientBench;

/// <summary>
///     A mob that <see cref="KsClientBenchSystem"/> walks back and forth as part of a client benchmark scene.
/// </summary>
[RegisterComponent, Access(typeof(KsClientBenchSystem))]
public sealed partial class KsClientBenchMobComponent : Component
{
    [ViewVariables]
    public int Index;

    /// <summary>
    ///     The direction it is walking in now, if any.
    /// </summary>
    [ViewVariables]
    public Direction? Direction;
}
