namespace Content.Server._KS14.Procedural;

internal static class KsProcgenNativeRetryPolicy
{
    internal static bool GeometryConflict(string? code) => code is
        "PinnedFixtureForeignOverlap" or "PinnedPortNeighborBlocked" or "MissingCardinalHullCorner";

    internal static bool HostedCandidateConflict(string? code) => GeometryConflict(code) ||
        (code != null && GasInitialization(code)) || code is
        "HostRoundTripWriteConflict" or "OwnedSceneTerrainConflict" or "HostedElectricalNetworkJoin" or
        "HostedGasRequiredDomainOpen" or "HostedProtectedPassageObstructed" or "HostedSealedEntranceUnverified" or
        "RequiredEntranceGroupDisconnected" or "SplitWideEntranceApproach" or "ForbiddenEntranceGroupJoin" or
        "RoomActorTerminalsDisconnected" or "RoomForbiddenNetworkJoin" or "HostedActorConditionalNetworkJoin";

    // Only candidate-dependent gas topology/state conflicts. No suffix-based exception,
    // unsupported-operation, drift, cancellation or resource-budget retry is permitted.
    internal static bool GasInitialization(string code) => code is
        "OwnedGasDomainLeaks" or "OwnedGasDomainSplit" or "ConflictingBoundGasAssignments" or
        "ConflictingGasDomainStates" or "GasDomainWritePermissionRequired" or "GasRequestHasNoVolume";
}
