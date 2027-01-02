using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Random.Helpers;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Weapons.Ranged.AimRecoil;

/// <summary>
///     Works out <see cref="KsAimRecoilComponent"/>. The server decides it like the client does, from the same state, so
///         the client's word is only ever where the mouse is.
/// </summary>
public sealed partial class KsAimRecoilSystem : EntitySystem
{
    /// <summary>
    ///     Tells this system's roll from the gun's own spread roll, made on the same tick for the same gun.
    /// </summary>
    private const int RandomDiscriminator = 0x41494D;

    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<KsAimRecoilComponent> _aimRecoilQuery = default!;

    private float _scale;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.GunAimRecoilScale, value => _scale = MathF.Max(value, 0f), true);
    }

    /// <summary>
    ///     How far off the mouse the aim of <paramref name="gun"/> is right now. Zero for a gun without recoil.
    /// </summary>
    public Angle GetOffset(Entity<KsAimRecoilComponent?> gun)
    {
        if (!_aimRecoilQuery.Resolve(gun.Owner, ref gun.Comp, logMissing: false))
            return Angle.Zero;

        return gun.Comp.Offset * GetRemaining(gun.Comp);
    }

    /// <summary>
    ///     Where <paramref name="gun"/> really shoots when fired from <paramref name="from"/> with the mouse at
    ///         <paramref name="aim"/>: as far away, turned by its recoil.
    /// </summary>
    public MapCoordinates GetPushedAim(Entity<KsAimRecoilComponent?> gun, MapCoordinates from, MapCoordinates aim)
    {
        var offset = GetOffset(gun);
        if (offset == Angle.Zero || from.MapId != aim.MapId)
            return aim;

        var pushed = from.Position + offset.RotateVec(aim.Position - from.Position);

        // A client may send any finite position, and turning a far enough one overflows.
        return float.IsFinite(pushed.X) && float.IsFinite(pushed.Y) ? new MapCoordinates(pushed, aim.MapId) : aim;
    }

    /// <summary>
    ///     Pushes the aim for a round just fired.
    /// </summary>
    /// <param name="gun">The gun it was fired from.</param>
    /// <param name="readyAt">When the gun can fire its next round.</param>
    public void Kick(Entity<KsAimRecoilComponent?> gun, TimeSpan readyAt)
    {
        if (!_aimRecoilQuery.Resolve(gun.Owner, ref gun.Comp, logMissing: false) || gun.Comp.Pattern.Count == 0)
            return;

        var remaining = GetRemaining(gun.Comp);
        if (remaining <= 0.0)
            gun.Comp.ShotIndex = 0;

        var random = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
            (int)_gameTiming.CurTick.Value,
            KsSharedRandomExtensions.GetNetId(gun.Owner, EntityManager),
            RandomDiscriminator);
        var chance = 1.0 + (double)random.NextFloat(-gun.Comp.Variance, gun.Comp.Variance);
        var push = gun.Comp.Pattern[gun.Comp.ShotIndex % gun.Comp.Pattern.Count].Theta * chance * (double)_scale;
        var maxOffset = Math.Abs(gun.Comp.MaxOffset.Theta);

        gun.Comp.Offset = new Angle(Math.Clamp(gun.Comp.Offset.Theta * remaining + push, -maxOffset, maxOffset));
        gun.Comp.RecoveryStart = readyAt + gun.Comp.RecoveryDelay;
        gun.Comp.ShotIndex++;
        Dirty(gun.Owner, gun.Comp);
    }

    /// <summary>
    ///     How much of the last push is left, 1 to 0: all of it until recovery starts, then easing out to none.
    /// </summary>
    private double GetRemaining(KsAimRecoilComponent aimRecoilComponent)
    {
        var recovering = (_gameTiming.CurTime - aimRecoilComponent.RecoveryStart).TotalSeconds;
        if (recovering <= 0.0)
            return 1.0;

        var recoveryTime = aimRecoilComponent.RecoveryTime.TotalSeconds;
        if (recovering >= recoveryTime)
            return 0.0;

        var left = 1.0 - recovering / recoveryTime;
        return left * left;
    }
}
