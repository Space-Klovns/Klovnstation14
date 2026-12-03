namespace Content.Shared._KS14.Power.Bus;

/// <summary>
///     Draws its power from the power bus of its map, and from nothing else: at map init it is cut off from cables and
///         loses any battery of its own, and from then on it has power exactly while a
///         <see cref="KsPowerBusSourceComponent"/> on its map is live. A load with a power receiver is switched by
///         whether it needs power; one with only a light, by its light.
/// </summary>
[RegisterComponent, Access(typeof(SharedKsPowerBusSystem))]
public sealed partial class KsPowerBusLoadComponent : Component;
