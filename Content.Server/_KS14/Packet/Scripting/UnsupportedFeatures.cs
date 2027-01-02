using Acornima.Ast;
using Jint;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// What scripts can't use of JavaScript, as its cost can't be bounded.
/// </summary>
public static class UnsupportedFeatures
{
    /// <summary>
    /// Also everything that makes a BigInt of something else.
    /// </summary>
    private const string RemoveScript = @"
        for (const name of ['ShadowRealm', 'Proxy', 'BigInt', 'BigInt64Array', 'BigUint64Array'])
            delete globalThis[name];
        for (const name of ['getBigInt64', 'getBigUint64', 'setBigInt64', 'setBigUint64'])
            delete DataView.prototype[name];
        for (const type of [Temporal.Instant, Temporal.ZonedDateTime])
            delete type.prototype.epochNanoseconds;
        delete Temporal.Instant.fromEpochNanoseconds;

        // Not supported in promises.
        delete Array.fromAsync;
        const asyncIterator = AsyncIterator.prototype;
        for (const name of Object.getOwnPropertyNames(asyncIterator))
            delete asyncIterator[name];
        delete globalThis.AsyncIterator;";

    /// <summary>
    /// Compiling a regular expression takes far longer than what most scripts do with it.
    /// </summary>
    private static readonly ScriptPreparationOptions ParsingOptions = new()
    {
        StaticAnalysis = false,
        ParsingOptions = new ScriptParsingOptions { CompileRegex = false },
    };

    /// <summary>
    /// Scripts can't make code from text either, as <see cref="Parse"/> wouldn't see it.
    /// </summary>
    public static void SetOptions(Options options)
    {
        options.Host.StringCompilationAllowed = false;
    }

    public static void RemoveFrom(Engine engine)
    {
        engine.Execute($"{{{RemoveScript}}}");
    }

    /// <exception cref="ScriptPreparationException">It isn't JavaScript.</exception>
    /// <exception cref="ScriptLimitException">It uses something unsupported.</exception>
    public static Prepared<Script> Parse(string code)
    {
        var script = Engine.PrepareScript(code, options: ParsingOptions);
        var unvisited = new Stack<Node>([script.Program!]);
        while (unvisited.TryPop(out var node))
        {
            if (node is BigIntLiteral)
                throw new ScriptLimitException(ScriptLimit.BigInt);

            foreach (var child in node.ChildNodes)
            {
                unvisited.Push(child);
            }
        }

        return script;
    }
}
