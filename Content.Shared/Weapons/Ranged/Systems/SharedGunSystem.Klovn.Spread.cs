using Content.Shared._KS14.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Events;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    /// <inheritdoc cref="KsGunSpread.Clamped"/>
    private static void KsClampSpread(ref GunRefreshModifiersEvent args)
    {
        var spread = new KsGunSpread(args.MinAngle, args.MaxAngle, args.AngleIncrease, args.AngleDecay).Clamped();
        args.MinAngle = spread.Min;
        args.MaxAngle = spread.Max;
        args.AngleIncrease = spread.Increase;
        args.AngleDecay = spread.Decay;
    }
}
