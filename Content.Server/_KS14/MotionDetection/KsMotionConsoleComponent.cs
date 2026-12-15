using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Server._KS14.MotionDetection;

[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsMotionDetectionSystem))]
public sealed partial class KsMotionConsoleComponent : Component
{
    [DataField]
    public SoundSpecifier DetectionSound = new SoundPathSpecifier("/Audio/_KS14/Machines/MotionDetection/motion_detector.ogg");

    [ViewVariables, AutoPausedField]
    public TimeSpan NextSound;
}
