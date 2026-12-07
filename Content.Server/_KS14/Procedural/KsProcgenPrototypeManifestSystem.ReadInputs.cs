using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    private T ReadCapturedInput<T>(DataNode node, ISerializationContext context, CaptureWork work, bool skipHook = false)
    {
        var input = work.CaptureReadInput(node);
        _readOperations.ReadCheckpoint();
        var value = _serializationManager.Read<T>(input.Root, context: context, skipHook: skipHook, notNullableOverride: true);
        _readOperations.ReadCheckpoint();
        work.CheckReadInput(input);
        return value;
    }

    private object ReadCapturedInput(Type type, DataNode node, ISerializationContext context, CaptureWork work, bool skipHook = false)
    {
        var input = work.CaptureReadInput(node);
        _readOperations.ReadCheckpoint();
        var value = _serializationManager.Read(type, input.Root, context: context, skipHook: skipHook, notNullableOverride: true);
        _readOperations.ReadCheckpoint();
        work.CheckReadInput(input);
        return value ?? throw new KsProcgenCapturedPrototypeException("CapturedReadInputUnexpectedNull");
    }

    private static KsProcgenCapturedPrototypeException CapturedReadInputFailure(string? failure, string? workIssue) =>
        new(failure switch
        {
            "ValidationInputChanged" => "CapturedReadInputChanged",
            "ValidationInputCycle" => "CapturedReadInputCycle",
            "ValidationInputWorkBudget" => workIssue ?? "CapturedReadInputWorkBudget",
            "ValidationInputDepthBudget" => "CapturedReadInputDepthBudget",
            "UnsupportedValidationInputNode" => "CapturedReadInputNodeUnsupported",
            "UnsupportedValidationInputKey" => "CapturedReadInputKeyUnsupported",
            "UnsupportedValidationInputMappingOrder" => "CapturedReadInputOrderUnsupported",
            _ => "CapturedReadInputInvalid",
        }, detail: failure);

    private sealed partial class CaptureWork
    {
        private readonly List<KsProcgenValidationInput> _readInputs = new();
        public Func<bool>? ReadInputAllowance { get; init; }

        private bool SpendReadInput()
        {
            if (!SpendValidation()) return false;
            if (ReadInputAllowance?.Invoke() != false) return true;
            IssueCode = "PrototypeReadInputSharedWorkBudget";
            return false;
        }

        public KsProcgenValidationInput CaptureReadInput(DataNode node)
        {
            if (!KsProcgenValidationInput.TryCapture(node, SpendReadInput, MaximumDepth, out var input, out var failure))
                throw CapturedReadInputFailure(failure, IssueCode);
            _readInputs.Add(input!);
            return input!;
        }

        public void CheckReadInput(KsProcgenValidationInput input)
        {
            if (input.CheckUnchanged(SpendReadInput) is { } failure)
                throw CapturedReadInputFailure(failure, IssueCode);
        }

        public void CheckReadInputs()
        {
            // Keep earlier inputs alive through subsequent metadata/read/write callbacks.
            // All witnesses share this work/replay allowance; no fresh per-read budget.
            foreach (var input in _readInputs) CheckReadInput(input);
        }
    }
}
