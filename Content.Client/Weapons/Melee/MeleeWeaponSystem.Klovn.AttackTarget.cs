using Content.Client.Gameplay;
using Robust.Shared.Map;

namespace Content.Client.Weapons.Melee;

public sealed partial class MeleeWeaponSystem
{
    /// <summary>
    ///     The topmost clickable entity that the server knows of. An attack naming a client-side one is thrown away
    ///         there, without a swing, so it goes through to whatever is behind.
    /// </summary>
    private EntityUid? KsGetAttackTarget(GameplayStateBase screen, MapCoordinates coordinates)
    {
        foreach (var uid in screen.GetClickableEntities(coordinates))
        {
            if (!IsClientSide(uid))
                return uid;
        }

        return null;
    }
}
