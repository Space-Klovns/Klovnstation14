namespace Content.Server._KS14.Power;

/// <summary>Raised while a power cable is still connected, immediately before a malfunction severs it.</summary>
[ByRefEvent]
public readonly record struct KsCableMalfunctionEvent;
