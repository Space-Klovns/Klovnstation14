using Content.Shared.DoAfter;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;

namespace Content.Shared._KS14.Tools;

/// <summary>
///     On the audio entity of a looping <see cref="ToolComponent.KsOperatingSound"/>: the sound stops once
///         <see cref="DoAfterId"/> is no longer running. Only on the server, which plays the sound.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(SharedToolSystem))]
public sealed partial class KsToolOperatingSoundComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public DoAfterId DoAfterId;
}
