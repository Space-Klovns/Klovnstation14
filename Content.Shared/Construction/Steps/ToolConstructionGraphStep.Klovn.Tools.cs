using Content.Shared.Tools;
using Robust.Shared.Prototypes;

namespace Content.Shared.Construction.Steps;

public sealed partial class ToolConstructionGraphStep
{
    /// <summary>
    ///     Other tool qualities that also do this step, as a saw or wirecutters both take a hand off.
    /// </summary>
    [DataField("ksTools")]
    public List<ProtoId<ToolQualityPrototype>> KsTools = new();

    /// <summary>
    ///     Whether anything sharp, as a glass shard, also does this step, though it is no tool.
    /// </summary>
    [DataField("ksSharp")]
    public bool KsSharp;

    /// <summary>
    ///     Shown to everyone around as the step starts, with the arguments <c>user</c>, <c>target</c> and
    ///         <c>tool</c>: what is being done.
    /// </summary>
    [DataField("ksPopup")]
    public LocId? KsPopup;

    /// <summary>
    ///     The markup tag of the examine line asking for a tool (<c>KsToolStepTag</c> on the client).
    /// </summary>
    public const string KsToolStepTagName = "kstoolstep";

    /// <summary>
    ///     The examine line asking for a tool with <paramref name="quality"/>, which the client draws beside a picture of
    ///         one (<c>KsToolStepTag</c>).
    /// </summary>
    public static string KsToolStepMarkup(ProtoId<ToolQualityPrototype> quality)
    {
        return $"[{KsToolStepTagName}=\"{quality.Id}\"/]";
    }

    /// <summary>
    ///     <see cref="Tool"/>, then <see cref="KsTools"/>: every quality that does this step.
    /// </summary>
    public IEnumerable<ProtoId<ToolQualityPrototype>> KsAllTools()
    {
        yield return Tool;

        foreach (var tool in KsTools)
            yield return tool;
    }
}
