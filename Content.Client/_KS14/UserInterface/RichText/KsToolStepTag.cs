using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.Tools;
using JetBrains.Annotations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._KS14.UserInterface.RichText;

/// <summary>
///     <c>[kstoolstep="Slicing"/]</c>: the line saying which tool to use next on something under construction, as
///         "Next, use a scalpel", with a big icon of a tool that does it and the words in the middle of its height.
/// </summary>
/// <remarks>
///     A whole line, not an icon in one: a control in rich text hangs down from the top of its line, while the words
///         stay at the top. Localised here, in the reader's language.
/// </remarks>
[UsedImplicitly]
public sealed partial class KsToolStepTag : IMarkupTagHandler
{
    public const string TagName = "kstoolstep";

    /// <summary>
    ///     Side of the icon in UI pixels: about three lines of text.
    /// </summary>
    public const float IconSize = 48f;

    /// <summary>
    ///     The engine's default tags (<c>RichTextEntry.DefaultTags</c>, internal) and this one, for text that may carry
    ///         it, as examine text.
    /// </summary>
    public static readonly Type[] WithDefaultTags =
    [
        typeof(BoldItalicTag),
        typeof(BoldTag),
        typeof(BulletTag),
        typeof(ColorTag),
        typeof(HeadingTag),
        typeof(ItalicTag),
        typeof(KsToolStepTag),
    ];

    [Dependency] private IPrototypeManager _prototypeManager = default!;

    public string Name => TagName;

    public bool TryCreateControl(MarkupNode node, [NotNullWhen(true)] out Control? control)
    {
        control = null;

        if (!node.Value.TryGetString(out var id) ||
            !_prototypeManager.TryIndex<ToolQualityPrototype>(id, out var quality))
            return false;

        var line = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
        };

        var label = new RichTextLabel
        {
            VerticalAlignment = Control.VAlignment.Center,
        };
        label.SetMessage(FormattedMessage.FromMarkupPermissive(
            Loc.GetString("construction-use-tool-entity", ("toolName", Loc.GetString(quality.ToolName)))));
        line.AddChild(label);

        if (_prototypeManager.HasIndex<EntityPrototype>(quality.Spawn))
        {
            var icon = new EntityPrototypeView
            {
                SetSize = new Vector2(IconSize, IconSize),
                Stretch = SpriteView.StretchMode.Fit,
                VerticalAlignment = Control.VAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
            };
            icon.SetPrototype(quality.Spawn);
            line.AddChild(icon);
        }

        control = line;
        return true;
    }

    /// <summary>
    ///     The markup for the step of using a tool of <paramref name="quality"/>.
    /// </summary>
    public static string Markup(ProtoId<ToolQualityPrototype> quality)
    {
        return $"[{TagName}=\"{quality}\"/]";
    }
}
