using System.Linq;
using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Lobby;
using Content.Client.Lobby.UI.ProfileEditorControls;
using Content.Client.Station;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.CharacterCopy;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>
///     The viewer's own character as the game would copy them: their selected character after the minigame's species rules,
///         wearing the preview gear of the choice they made in the first player option that has any. While that option is
///         random it shows each choice in turn. Hidden when no player option has preview gear. The dummy is a client-side
///         entity that <see cref="ProfilePreviewSpriteView"/> deletes when it leaves the tree, or when this is hidden.
/// </summary>
public sealed partial class KsMinigameCharacterPreview : BoxContainer
{
    /// <summary>How long each choice is shown while the option is random.</summary>
    public static readonly TimeSpan CycleInterval = TimeSpan.FromSeconds(2);

    [Dependency] private IClientPreferencesManager _preferences = default!;
    [Dependency] private IEntityManager _entityManager = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly KsTguiSection _section = new()
    {
        Title = Loc.GetString("ks-tgui-minigames-preview-heading"),
        VerticalExpand = true,
    };
    private readonly ProfilePreviewSpriteView _view = new()
    {
        OverrideDirection = Direction.South,
        Scale = new Vector2(3f, 3f),
        SetSize = new Vector2(96f, 96f),
        Stretch = SpriteView.StretchMode.Fill,
        HorizontalAlignment = HAlignment.Center,
    };
    private readonly Label _caption = new() { Align = Label.AlignMode.Center, ClipText = true };

    private KsCharacterCopyRules _rules = new();
    private List<KsMinigameChoice> _cycle = [];
    private int _cycleIndex;
    private TimeSpan _nextCycle;

    private HumanoidCharacterProfile? _shownProfile;
    private KsCharacterCopyRules? _shownRules;

    /// <summary>The client-side entity shown, or invalid when nothing is.</summary>
    public EntityUid Dummy => _view.PreviewDummy;

    /// <summary>The choice whose gear is shown, or null when nothing is.</summary>
    public KsMinigameChoice? ShownChoice { get; private set; }

    public KsMinigameCharacterPreview()
    {
        IoCManager.InjectDependencies(this);
        Orientation = LayoutOrientation.Vertical;

        var rotate = new KsTguiButton
        {
            Icon = KsTguiIcons.Redo,
            Compact = true,
            ToolTip = Loc.GetString("ks-tgui-minigames-preview-rotate"),
        };
        rotate.OnPressed += _ => _view.OverrideDirection = _view.OverrideDirection switch
        {
            Direction.South => Direction.West,
            Direction.West => Direction.North,
            Direction.North => Direction.East,
            _ => Direction.South,
        };
        _section.Buttons = rotate;
        _section.AddChild(new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            MinWidth = 96f,
            Children = { _view, _caption },
        });
        AddChild(_section);
    }

    /// <summary>Follows the viewer's choices in their lobby.</summary>
    public void SetState(KsMinigameLobbyDetail lobby, KsCharacterCopyRules rules)
    {
        _rules = rules;
        var member = lobby.Members.FirstOrDefault(candidate => candidate.User == lobby.You);
        var option = lobby.Options
            .Select(state => state.Option)
            .FirstOrDefault(candidate => candidate.Scope == KsMinigameOptionScope.Player
                                         && candidate.Choices.Any(choice => choice.PreviewGear != null));

        if (member == null || option == null)
        {
            Hide();
            return;
        }

        Visible = true;
        var value = member.Choices.GetValueOrDefault(option.Id);
        var chosen = option.Choices.FirstOrDefault(choice => choice.Value == value);
        if (chosen == null && !option.AllowRandom)
            chosen = option.Choices.FirstOrDefault();

        if (chosen != null)
        {
            _cycle = [];
            _caption.Text = Loc.GetString(chosen.Name);
            Show(chosen);
            return;
        }

        var cycle = option.Choices.Where(choice => choice.PreviewGear != null).ToList();
        _caption.Text = Loc.GetString("ks-minigames-random");
        if (cycle.SequenceEqual(_cycle) && ShownChoice != null && _cycle.Contains(ShownChoice))
        {
            Show(ShownChoice);
            return;
        }

        _cycle = cycle;
        _cycleIndex = 0;
        _nextCycle = _timing.RealTime + CycleInterval;
        Show(_cycle[0]);
    }

    /// <summary>Moves a random preview on to its next choice now, as the timer would.</summary>
    public void AdvanceCycle()
    {
        if (_cycle.Count == 0)
            return;

        _cycleIndex = (_cycleIndex + 1) % _cycle.Count;
        _nextCycle = _timing.RealTime + CycleInterval;
        Show(_cycle[_cycleIndex]);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_cycle.Count > 1 && _timing.RealTime >= _nextCycle)
            AdvanceCycle();
    }

    private void Show(KsMinigameChoice choice)
    {
        var profile = _preferences.Preferences?.SelectedCharacter as HumanoidCharacterProfile
                      ?? HumanoidCharacterProfile.DefaultWithSpecies();

        // Rebuilding the dummy is costly, so only when what it shows has changed.
        if (_view.PreviewDummy.IsValid() && ReferenceEquals(profile, _shownProfile) && ReferenceEquals(_rules, _shownRules)
            && ShownChoice?.PreviewGear == choice.PreviewGear)
        {
            ShownChoice = choice;
            return;
        }

        _view.LoadPreview(_rules.ApplySpeciesFallback(profile), jobOverride: null, showClothes: false);
        if (choice.PreviewGear is { } gear)
            _entityManager.System<StationSpawningSystem>().EquipStartingGear(_view.PreviewDummy, gear);

        _shownProfile = profile;
        _shownRules = _rules;
        ShownChoice = choice;
    }

    private void Hide()
    {
        Visible = false;
        _cycle = [];
        _view.ClearPreview();
        _shownProfile = null;
        ShownChoice = null;
    }
}
