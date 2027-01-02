using Content.Shared.Administration;
using Content.Shared.CCVar.CVarAccess;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Multiplier applied to impulse force when a projectile hits a structure.
    ///         Can be changed during runtime.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> GunImpulseMultiplier =
        CVarDef.Create("klovn.gun.impulse_multiplier", 0.125f, CVar.SERVER | CVar.REPLICATED);
    /// <summary>
    /// Controls how many hits a penetrating projectile has to do at the very least.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> GunPenetrationMinShots =
        CVarDef.Create("klovn.gun.penetration_min_shots", 2f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     The chance that someone who goes down while firing a full-auto gun clenches on it and keeps firing.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> GunTriggerSpasmChance =
        CVarDef.Create("klovn.gun.trigger_spasm_chance", 0.220f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     Whether letting go of the trigger with the selected gun of a gun-switching gun (an underbarrel launcher) empty
    ///         switches to the next loaded one, or back to the main gun. Each player's own choice, read by shared code.
    /// </summary>
    public static readonly CVarDef<bool> GunAutoSwitchWhenEmpty =
        CVarDef.Create("klovn.gun.auto_switch_when_empty", false, CVar.CLIENT | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    ///     The master switch for projectile damage falloff: off, nothing falls off. On, a projectile falls off if it
    ///         qualifies, see <see cref="ProjectileDamageFalloffEverywhere"/>. Read by shared code, and the client
    ///         predicts hits, so it is replicated.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<bool> ProjectileDamageFalloff =
        CVarDef.Create("klovn.projectile.damage_falloff", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     Which projectiles qualify for falloff while <see cref="ProjectileDamageFalloff"/> is on. True: every
    ///         projectile carrying a falloff component (the ballistic bullets). False (the default): only those fired by
    ///         a gun with a KsGunProjectileFalloff component, such as the Field Commander bots' guns.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<bool> ProjectileDamageFalloffEverywhere =
        CVarDef.Create("klovn.projectile.damage_falloff_everywhere", false, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     How hard guns push their shooter's aim (KsAimRecoil): 1 as each gun says, 0 not at all. Read by shared code, and
    ///         the client predicts its shots, so it is replicated.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> GunAimRecoilScale =
        CVarDef.Create("klovn.gun.aim_recoil_scale", 1f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     How much moving widens a player's shots (KsMovementSpread): 1 as each gun says, 0 not at all. Read by shared code,
    ///         and the client predicts its shots, so it is replicated.
    /// </summary>
    [CVarControl(AdminFlags.Debug)]
    public static readonly CVarDef<float> GunMovementSpreadScale =
        CVarDef.Create("klovn.gun.movement_spread_scale", 1f, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     Whether the mouse cursor is hidden over the game while the recoil crosshair stands in for it.
    /// </summary>
    public static readonly CVarDef<bool> GunCrosshairHidesCursor =
        CVarDef.Create("klovn.gun.crosshair_hides_cursor", true, CVar.CLIENTONLY | CVar.ARCHIVE);
}
