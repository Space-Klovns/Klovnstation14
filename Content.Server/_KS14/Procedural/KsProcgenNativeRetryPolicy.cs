namespace Content.Server._KS14.Procedural;

internal static class KsProcgenNativeRetryPolicy
{
    // Only candidate-dependent gas topology/state conflicts. No suffix-based exception,
    // unsupported-operation, drift, cancellation or resource-budget retry is permitted.
    internal static bool GasInitialization(string code) => code is
        "OwnedGasDomainLeaks" or "OwnedGasDomainSplit" or "ConflictingBoundGasAssignments" or
        "ConflictingGasDomainStates" or "GasDomainWritePermissionRequired" or "GasRequestHasNoVolume";
}
