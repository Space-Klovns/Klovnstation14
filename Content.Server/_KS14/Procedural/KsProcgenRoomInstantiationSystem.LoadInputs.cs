using Robust.Shared.Serialization.Markdown;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    private static KsProcgenValidationInput CaptureLoadInput(DataNode data, KsProcgenReferenceReadbackWork work)
    {
        if (!KsProcgenValidationInput.TryCapture(data, () => work.Spend(), 128, out var input, out var issue))
            throw LoadInputFailure(issue);
        return input!;
    }

    private static void CheckLoadInput(KsProcgenValidationInput input, KsProcgenReferenceReadbackWork work)
    {
        if (input.CheckUnchanged(() => work.Spend()) is { } issue)
            throw LoadInputFailure(issue);
    }

    private static KsProcgenCapturedPrototypeException LoadInputFailure(string? issue) => new(issue switch
    {
        "ValidationInputChanged" => "RoomInstantiationLoadInputChanged",
        "ValidationInputCycle" => "RoomInstantiationLoadInputCycle",
        "ValidationInputWorkBudget" => "RoomInstantiationLoadInputWorkBudget",
        "ValidationInputDepthBudget" => "RoomInstantiationLoadInputDepthBudget",
        "UnsupportedValidationInputNode" => "RoomInstantiationLoadInputNodeUnsupported",
        "UnsupportedValidationInputKey" => "RoomInstantiationLoadInputKeyUnsupported",
        "UnsupportedValidationInputMappingOrder" => "RoomInstantiationLoadInputOrderUnsupported",
        _ => "RoomInstantiationLoadInputInvalid",
    }, detail: issue);
}
