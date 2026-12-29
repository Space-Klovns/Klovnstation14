using Content.Server.Administration;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Administration;
using Content.Shared.Chemistry.Reagent;
using Robust.Server.GameObjects;
using Robust.Shared.Console;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     Puts a reagent's vapor into the air of the tile the user stands on.
/// </summary>
[AdminCommand(AdminFlags.Debug)]
public sealed partial class KsAddVaporCommand : LocalizedEntityCommands
{
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsTileVaporSystem _tileVaporSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    public override string Command => "ksaddvapor";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2 || !float.TryParse(args[1], out var units) || !float.IsFinite(units) || units <= 0f)
        {
            shell.WriteError(Help);
            return;
        }

        // A linked reagent's vapor is a gas, which has commands of its own.
        if (!_prototypeManager.TryIndex<ReagentPrototype>(args[0], out var reagent) ||
            !_propertiesSystem.TryGetProperties(reagent.ID, out var properties) ||
            properties.Linked)
        {
            shell.WriteError(Loc.GetString("cmd-ksaddvapor-bad-reagent", ("reagent", args[0])));
            return;
        }

        if (shell.Player?.AttachedEntity is not { } userUid ||
            _transformSystem.GetGrid(userUid) is not { } gridUid ||
            !_gridQuery.HasComp(gridUid) ||
            !_tileVaporSystem.TryAddVapor(gridUid, _transformSystem.GetGridOrMapTilePosition(userUid),
                new KsFluidReagentKey(reagent.ID, null), units * properties.MolesPerUnit))
            shell.WriteError(Loc.GetString("cmd-ksaddvapor-no-air"));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(CompletionHelper.PrototypeIDs<ReagentPrototype>(), Loc.GetString("cmd-ksaddvapor-arg-reagent"))
            : CompletionResult.Empty;
    }
}
