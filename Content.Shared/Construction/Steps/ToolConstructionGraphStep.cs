using Content.Shared.Examine;
using Content.Shared.Tools;
using Robust.Shared.Prototypes;

namespace Content.Shared.Construction.Steps
{
    [DataDefinition]
    public sealed partial class ToolConstructionGraphStep : ConstructionGraphStep
    {
        [DataField(required:true)]
        public ProtoId<ToolQualityPrototype> Tool;

        [DataField]
        public float Fuel = 10;

        [DataField]
        public LocId? Examine;

        public override void DoExamine(ExaminedEvent examinedEvent)
        {
            if (Examine is { } examineOverride)
            {
                examinedEvent.PushMarkup(Loc.GetString(examineOverride));
                return;
            }

            if (string.IsNullOrEmpty(Tool) || !IoCManager.Resolve<IPrototypeManager>().TryIndex(Tool, out ToolQualityPrototype? quality))
                return;

            // KS14 start: the client writes the line, in its own language, beside a big icon of a tool that does it
            /*
            examinedEvent.PushMarkup(Loc.GetString("construction-use-tool-entity", ("toolName", Loc.GetString(quality.ToolName))));
            */
            examinedEvent.PushMarkup($"[kstoolstep=\"{quality.ID}\"/]"); // KsToolStepTag
            // KS14 end

        }

        public override ConstructionGuideEntry GenerateGuideEntry()
        {
            var quality = IoCManager.Resolve<IPrototypeManager>().Index<ToolQualityPrototype>(Tool);

            return new ConstructionGuideEntry()
            {
                Localization = "construction-presenter-tool-step",
                Arguments = new (string, object)[]{("tool", quality.ToolName)},
                Icon = quality.Icon,
            };
        }
    }
}
