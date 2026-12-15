using System.Numerics;
using Robust.Shared.Audio;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.MotionDetection;

[Serializable, NetSerializable]
public enum KsMotionDetectionUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class KsMotionDetectorToggleMessage(NetEntity target, bool enabled) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
    public readonly bool Enabled = enabled;
}

[Serializable, NetSerializable]
public sealed class KsMotionDetectionSoundMessage(SoundSpecifier sound) : BoundUserInterfaceMessage
{
    public readonly SoundSpecifier Sound = sound;
}

[Serializable, NetSerializable]
public sealed class KsMotionDetectionUiState(List<KsMotionDetectorMarker> detectors) : BoundUserInterfaceState
{
    public readonly List<KsMotionDetectorMarker> Detectors = detectors;
}

[Serializable, NetSerializable]
public readonly record struct KsMotionDetectorMarker(NetEntity Id, Vector2 Position, bool Enabled, bool Detecting);
