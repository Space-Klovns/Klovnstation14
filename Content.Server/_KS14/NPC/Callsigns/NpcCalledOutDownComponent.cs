namespace Content.Server._KS14.NPC.Callsigns;

/// <summary>
///     On one who has been called out as down, until it is alive again.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(NpcCallsignSystem))]
public sealed partial class NpcCalledOutDownComponent : Component;
