using Robust.Client.UserInterface;

namespace Content.Client.Weapons.Ranged.Components;

public sealed partial class AmmoCounterComponent
{
    /// <summary>
    ///     On a gun that switches guns, what the status panel shows, with <see cref="Control"/> inside. The panel collects
    ///         its controls only when it is rebuilt, so one put in <see cref="Control"/> later would never show.
    /// </summary>
    public Control? KsHolder;

    /// <summary>
    ///     The gun <see cref="Control"/> was made for.
    /// </summary>
    [ViewVariables]
    public EntityUid KsCounterGunUid;
}
