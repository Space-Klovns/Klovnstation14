namespace Content.Server._KS14.Entry;

public static class KsIgnoredComponents
{
    public static string[] List => [
        "DirectionalSpriteManipulation",
        "KsWaveDistortion",
        "KsShadow",
        "KsRcdPlacementNoHint",
        "KsAlwaysDisplaced",
        "SupplyPodDrawDepth",
        "LimbDamageVisuals",
        "KsShaderStatusEffect",
        "KsPostShaderStatusEffect",
        "KsAudioStatusEffect",
        "KsAudioPitchStatusEffect",
        "KsDissolveVisuals",
        "KsDistressBeaconVisuals",
        "KsFieldCommanderDownFlashVisuals",
        "KsLineSmooth",
        "KsTemperatureGate" // The threshold gate's old name; its saved settings are dropped
    ];
}
