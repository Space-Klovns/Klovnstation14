using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._KS14.GunBalance;

/// <summary>
///     <c>ks_gunbalance</c>: tables of how guns and rounds do against armour at range, and the scrip prices they work out to. Run
///         it from the server console of a headless server (<c>dotnet run --project Content.Server</c>, then type it), or as an
///         admin. This class only reads the arguments (<see cref="KsGunBalanceOptions"/>), picks the table
///         (<see cref="KsGunBalanceReport"/>) and saves it; <see cref="KsGunBalanceSystem"/> says what the numbers are and are not.
/// </summary>
[AdminCommand(AdminFlags.Debug)]
public sealed partial class KsGunBalanceCommand : LocalizedEntityCommands
{
    [Dependency] private KsGunBalanceSystem _gunBalanceSystem = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IResourceManager _resourceManager = default!;

    private static readonly string[] SubCommands = [ "guns", "ttk", "ammo", "mags", "price" ];

    public override string Command => "ks_gunbalance";

    // Looked up by name: the base's ids are built from the command's, whose underscores no locale id may have.
    public override string Description => Loc.GetString("cmd-ks-gunbalance-desc");
    public override string Help => Loc.GetString("cmd-ks-gunbalance-help");

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 0 || Array.IndexOf(SubCommands, args[0]) < 0)
        {
            shell.WriteLine(Help);
            return;
        }

        var options = new KsGunBalanceOptions(args.Skip(1), Loc, _prototypeManager);
        var settings = options.ReadSettings(out var armors);
        var givenIds = options.GivenIds();
        var priceSettings = options.ReadPriceSettings(forMagazines: args[0] == "mags");
        var saveName = options.Text("save");
        if (saveName != null && (saveName.Length == 0 || saveName.Contains('/') || saveName.Contains('\\') || saveName.Contains("..")))
            options.Errors.Add(Loc.GetString("cmd-ks-gunbalance-bad-file", ("file", saveName)));

        if (options.Errors.Count > 0)
        {
            foreach (var error in options.Errors)
                shell.WriteError(error);

            return;
        }

        var report = new KsGunBalanceReport(_gunBalanceSystem, _prototypeManager, EntityManager.ComponentFactory, Loc);
        string text;
        string? refusal = null;
        using (_gunBalanceSystem.BeginSession())
        {
            switch (args[0])
            {
                case "guns":
                    text = report.Guns(GetGuns(options, givenIds), settings);
                    break;
                case "ttk":
                    text = report.Ttk(GetGuns(options, givenIds), settings, armors);
                    break;
                case "ammo":
                    text = report.Ammo(options.HasGivenIds ? givenIds : GetCartridges(options), armors);
                    break;
                case "mags":
                    if (!report.TryMagazines(givenIds, settings, armors, priceSettings, out text, out refusal))
                    {
                        shell.WriteError(refusal!);
                        return;
                    }

                    break;
                default:
                    if (!report.TryPrices(GetGuns(options, givenIds), settings, armors, priceSettings, out text, out refusal))
                    {
                        shell.WriteError(refusal!);
                        return;
                    }

                    break;
            }
        }

        shell.WriteLine(text.TrimEnd());
        if (saveName == null)
            return;

        var path = new ResPath("/ks_gunbalance") / saveName;
        _resourceManager.UserData.CreateDir(path.Directory);
        _resourceManager.UserData.WriteAllText(path, text);
        shell.WriteLine(Loc.GetString("cmd-ks-gunbalance-saved", ("path", path.ToString())));
    }

    /// <summary>
    ///     The guns a command is about: those given, or by default every gun (cut by <c>filter=</c> either way).
    /// </summary>
    private List<EntProtoId> GetGuns(KsGunBalanceOptions options, List<EntProtoId> givenIds)
    {
        return options.HasGivenIds
            ? givenIds
            : options.Filter(_gunBalanceSystem.GetGunPrototypes().Select(prototype => new EntProtoId(prototype.ID)));
    }

    /// <summary>
    ///     Every cartridge, for <c>ammo</c> with no ids.
    /// </summary>
    private List<EntProtoId> GetCartridges(KsGunBalanceOptions options)
    {
        return options.Filter(_prototypeManager.EnumeratePrototypes<EntityPrototype>()
            .Where(prototype => !prototype.Abstract && prototype.TryComp<CartridgeAmmoComponent>(out _, EntityManager.ComponentFactory))
            .OrderBy(prototype => prototype.ID, StringComparer.Ordinal)
            .Select(prototype => new EntProtoId(prototype.ID)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(SubCommands, Loc.GetString("cmd-ks-gunbalance-hint-subcommand"))
            : CompletionResult.FromHint(Loc.GetString("cmd-ks-gunbalance-hint-options"));
    }
}
