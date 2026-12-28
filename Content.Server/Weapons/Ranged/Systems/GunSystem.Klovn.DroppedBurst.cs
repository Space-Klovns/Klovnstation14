using Content.Shared.Hands;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server.Weapons.Ranged.Systems;

public sealed partial class GunSystem
{
    /// <summary>
    ///     A burst ends when the gun leaves the hand: one dropped or put away would fire the rest of it by itself.
    /// </summary>
    /// <remarks>Not an <see cref="Entity{T}"/> handler: the event is raised by value.</remarks>
    [SubscribeLocalEvent]
    private void OnBurstingGunUnequipped(EntityUid uid, GunComponent component, GotUnequippedHandEvent args)
    {
        if (component.BurstActivated)
            KsInterruptShooting((uid, component));
    }
}
