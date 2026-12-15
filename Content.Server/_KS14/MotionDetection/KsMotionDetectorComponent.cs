using Robust.Shared.GameStates;

namespace Content.Server._KS14.MotionDetection;

[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsMotionDetectionSystem))]
public sealed partial class KsMotionDetectorComponent : Component
{
    [DataField]
    public bool Enabled;

    [ViewVariables, AutoPausedField]
    public TimeSpan DetectedUntil;
}
