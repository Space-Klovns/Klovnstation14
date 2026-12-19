using Robust.Client.UserInterface;
using Robust.Shared.Console;

namespace Content.Client._KS14.ZLevel.Mapping;

/// <summary>
///     <c>zlevel_mappingwindow</c>: opens the z-level mapping window anywhere, for mapping in a running round rather than
///         in the mapping editor. Who may run it is in <c>clientCommandPerms.yml</c>.
/// </summary>
public sealed partial class KsZLevelMappingWindowCommand : LocalizedCommands
{
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;

    public override string Command => "zlevel_mappingwindow";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        _userInterfaceManager.GetUIController<KsZLevelMappingUIController>().OpenWindow();
    }
}
