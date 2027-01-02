namespace Content.Shared._KS14.Sensors;

// The server's sensor systems, as far as the shared sensor components know them: the only writers of theirs.

/// <inheritdoc cref="KsSensorComponent"/>
public abstract partial class KsSharedSensorSystem : EntitySystem;

/// <summary>
///     The line-of-sight sensors, ELINT among them.
/// </summary>
public abstract partial class KsSharedLosSensorSystem : EntitySystem;

/// <inheritdoc cref="KsDatalinkTransmitterComponent"/>
public abstract partial class KsSharedDatalinkSystem : EntitySystem;
