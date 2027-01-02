namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// What bounds the scripts of an engine. It keeps those it was made with.
/// </summary>
/// <param name="Statements">How many statements one run may do, however often it waits.</param>
/// <param name="Memory">How many bytes one step may allocate. Also how large a result a built-in function may be asked for.</param>
/// <param name="EngineMemory">How many bytes an engine may allocate before it has to be replaced. What a script keeps is part of it.</param>
/// <param name="RegexTime">How long one regular expression may take to match. That a step ends in time is up to <see cref="ScriptClock"/>.</param>
/// <param name="GivenSize">How many characters and elements there can be in one value that a script gives to the game.</param>
public sealed record ScriptLimits(int Statements, long Memory, long EngineMemory, TimeSpan RegexTime, int GivenSize);

public enum ScriptLimit : byte
{
    StepTime,
    GivenSize,
    BigInt,
    ArrayRests,
}

/// <summary>
/// Ends a script that went over a limit Jint has no error for. Scripts can't catch it.
/// </summary>
public sealed class ScriptLimitException(ScriptLimit limit) : Exception($"Script went over its limit: {limit}")
{
    public readonly ScriptLimit Limit = limit;
}
