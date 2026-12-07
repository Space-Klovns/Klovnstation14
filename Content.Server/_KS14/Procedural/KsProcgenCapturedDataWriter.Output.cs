using Robust.Shared.Serialization.Markdown;

namespace Content.Server._KS14.Procedural;

internal sealed partial class KsProcgenCapturedDataWriter
{
    /// <summary>
    /// Never complete or retain a tree owned by a native/custom writer. Public codecs can return
    /// shared nodes, ancestor cycles or opaque subclasses; only bounded native data is admitted.
    /// </summary>
    private DataNode CaptureWriterOutput(DataNode? node, int depth)
    {
        Checkpoint();
        bool SpendOutput() { Spend(depth); return true; }
        if (!KsProcgenValidationInput.TryCapture(node, SpendOutput, Math.Min(128, maximumDepth - depth),
                out var captured, out var issue))
            throw new KsProcgenCapturedPrototypeException(OutputIssue(issue), detail: issue);
        return captured!.Root;
    }

    private static string OutputIssue(string? issue) => issue switch
    {
        "ValidationInputCycle" => "CapturedWriterOutputCycle",
        "ValidationInputDepthBudget" => "CapturedWriterOutputDepthBudget",
        "ValidationInputWorkBudget" => "CapturedWriterOutputWorkBudget",
        "UnsupportedValidationInputNode" => "UnsupportedCapturedWriterOutputNode",
        "UnsupportedValidationInputKey" => "UnsupportedCapturedWriterOutputKey",
        "UnsupportedValidationInputMappingOrder" => "UnsupportedCapturedWriterOutputMappingOrder",
        _ => "InvalidCapturedWriterOutput",
    };
}
