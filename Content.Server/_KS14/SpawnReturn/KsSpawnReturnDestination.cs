namespace Content.Server._KS14.SpawnReturn;

/// <summary>
///     Where <see cref="KsSpawnReturnSystem"/> put someone.
/// </summary>
public enum KsSpawnReturnDestination : byte
{
    Cryosleep,
    Arrivals,
    LateJoinPoint,
    ObserverPoint,
}
