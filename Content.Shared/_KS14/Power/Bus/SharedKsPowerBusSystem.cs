namespace Content.Shared._KS14.Power.Bus;

/// <summary>
///     The power bus is the server's (<c>KsPowerBusSystem</c>); this only lets it own the components, which are shared
///         because prototypes on both sides name them.
/// </summary>
public abstract partial class SharedKsPowerBusSystem : EntitySystem;
