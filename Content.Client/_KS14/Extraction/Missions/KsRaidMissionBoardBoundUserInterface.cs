using Content.Client._KS14.Tgui.Windows.Missions;
using Content.Shared._KS14.Extraction.Missions;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Extraction.Missions;

/// <summary>
///     The client's end of the board's window. What it shows is the board's networked list, so there is no BUI state:
///         <see cref="KsRaidMissionSystem"/> calls <see cref="Update"/> when the list changes.
/// </summary>
public sealed partial class KsRaidMissionBoardBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private KsTguiMissionBoardWindow? _window;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<KsTguiMissionBoardWindow>();
        Update();
    }

    public override void Update()
    {
        base.Update();

        if (_window == null || !EntMan.TryGetComponent(Owner, out KsRaidMissionBoardComponent? boardComponent))
            return;

        var missionSystem = EntMan.System<KsRaidMissionSystem>();
        var lines = new List<KsRaidMissionLines>(boardComponent.Missions.Count);
        foreach (var entry in boardComponent.Missions)
        {
            lines.Add(missionSystem.Describe(entry));
        }

        _window.Update(lines);
    }
}
