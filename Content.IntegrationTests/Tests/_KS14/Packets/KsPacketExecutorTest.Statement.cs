using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Content.Server._KS14.Packet;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     That the limits hold within one statement, and that programs do the same as without the checks for that.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    /// <summary>
    ///     Values made within one statement count towards the memory, whichever way they are made.
    /// </summary>
    [TestCase("text = `${{{0}}}`;", "text", "", TestName = "OneStatementKeepsToTheMemory(template)")]
    [TestCase("{0};", "sum += text", ", ", TestName = "OneStatementKeepsToTheMemory(sum)")]
    [TestCase("lists = [{0}];", "{ ...record }", ", ", TestName = "OneStatementKeepsToTheMemory(record)")]
    [TestCase("lists = [{0}];", "{ ...text }", ", ", TestName = "OneStatementKeepsToTheMemory(text)")]
    [TestCase("lists = [{0}];", "({ ...sum } = text)", ", ", TestName = "OneStatementKeepsToTheMemory(pattern)")]
    [TestCase("lists = [{0}];", "([{ ...sum }] = [text])", ", ", TestName = "OneStatementKeepsToTheMemory(nested pattern)")]
    [TestCase("lists = [{0}];", "(({ ...rest }) => rest)(new Uint8Array(100000))", ", ", TestName = "OneStatementKeepsToTheMemory(parameter)")]
    public async Task OneStatementKeepsToTheMemory(string statement, string part, string separator)
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "var sum = '', lists, text = 'a'.repeat(50000), list = Array(10000).fill(1), record = Object.fromEntries(list.slice(0, 500).entries());");
            Execute(executor, "log('warm');");
            Assert.That(TakeLog(executor), Does.Contain("warm"), "precondition");
            Assert.That(Server.System<PacketSystem>().TryGetEngine(executor, out var engine), Is.True);

            // A template has its parts between '${' and '}'.
            var parts = string.Join(statement[^2] == '`' ? "}${" : separator, Enumerable.Repeat(part, 500));
            var allocated = engine.Allocated;
            Execute(executor, statement.Replace("{{", "{").Replace("}}", "}").Replace("{0}", parts) + " log('done');");
            Assert.That(TakeLog(executor), Is.Not.Empty.And.Not.Contain("done"));
            Assert.That(engine.Allocated - allocated, Is.LessThan(executor.Comp.MemoryAllocation * 5L), "The limit has to hold within the statement.");
        });
    }

    /// <summary>
    ///     The limits hold in every iteration, whatever the loop's body is.
    /// </summary>
    [Test]
    public async Task EmptyLoopKeepsToTheMemory()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            executor.Comp.MaximumExecutionStatements = int.MaxValue;
            Execute(executor, "var text = 'a'.repeat(50000);");
            Assert.That(Server.System<PacketSystem>().TryGetEngine(executor, out var engine), Is.True);
            var allocated = engine.Allocated;
            Execute(executor, "do {} while ({ ...text });");
            Assert.That(TakeLog(executor), Is.Not.Empty);
            Assert.That(engine.Allocated - allocated, Is.LessThan(executor.Comp.MemoryAllocation * 5L));
        });
    }

    [TestCase("[1, 2, 3, 4, 5, 6, 7, 8, 9].map(n => { log(n); return `${n}${log('-')}`; }).length + `${{ toString: () => 'text', valueOf: () => 'value' }}`", "9text")]
    [TestCase("(() => { let sum = 'a'; sum += { toString: () => 'text', valueOf: () => 'value' }; let n = 1; n += 2; n += '3'; return sum + n; })()", "avalue33")]
    [TestCase("((parts, ...values) => parts.raw.join('|') + values.length)`a${1}\\n${[2]}`", "a|\\n|2")]
    [TestCase("(() => { const { a, ...rest } = { get a() { return 1; }, b: 2, get c() { return this.b; } }; return JSON.stringify([a, rest]); })()", "[1,{\"b\":2,\"c\":2}]")]
    [TestCase("(() => { const { x = () => 1, y: [first, ...others] = [1, 2, 3] } = {}; return x.name + first + others; })()", "x12,3")]
    [TestCase("(({ length, ...rest }) => length + JSON.stringify(rest))('ab')", "2{\"0\":\"a\",\"1\":\"b\"}")]
    [TestCase("(() => { const o = { f() { return this === o; } }; return [o.f(), (0, o.f)(), o?.f?.(), o.none?.a.b.c.d.e.f.g.h.i, typeof missing, delete o.f, 'f' in o].join(); })()", "true,false,true,,undefined,true,false")]
    [TestCase("(() => { try { const list = 5; return [...list]; } catch (error) { return error.message; } })()", "list is not iterable")]
    [TestCase("(() => { 'use strict'; const count = n => n > 0 ? count(n - 1) : 'counted'; return count(100); })()", "counted")]
    [TestCase("[...(function* () { const got = yield `${yield 1}`; yield [...'ab', got].length; })()].join()", "1,undefined,3")]
    public async Task CheckedExpressionsKeepTheirMeaning(string expression, string expected)
    {
        await BoundedFunctionsAndObjectsWork(expression, expected);
    }

    /// <summary>
    ///     Jint finds the place to go on after an await by where it is in the source.
    /// </summary>
    [TestCase("try { log(await get(`a${1}`)); } catch (e) { log(`failed: ${e.message}`); } finally { log(`end${1}`); }", "a1|end1")]
    [TestCase("for (const k of ['a', 'b']) { if (await get(`${k}`) == 'a') log(`is ${k}`); else log(`not ${k}`); }", "is a|not b")]
    [TestCase("const o = { n: 0 }; let i = 0; while (i++ < 2) { o.n += await get(i); } log(o.n);", "3")]
    [TestCase("for (let i = 0; i < (await get(`${3}`)); i++) { log(`turn ${i}`); }", "turn 0|turn 1|turn 2")]
    public async Task CheckedAsyncFunctionsGoOnWhereTheyWere(string body, string expected)
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, $"async function get(value) {{ return value; }} async function main() {{ {body} }} main();");
            Assert.That(TakeLog(executor).Replace("[@]: ", string.Empty).TrimEnd().Replace('\n', '|'), Is.EqualTo(expected));
        });
    }

    /// <summary>
    ///     What inherits from nothing can't be checked in a pattern. A copy of it can.
    /// </summary>
    [TestCase("const { ...rest } = Object.assign(Object.create(null), { a: 1 }); return rest.a;", "TypeError")]
    [TestCase("const { ...rest } = Object.setPrototypeOf(new Uint8Array(9), null); return 'done';", "TypeError")]
    [TestCase("const { ...rest } = { ...Object.assign(Object.create(null), { a: 1 }) }; return rest.a;", "1")]
    [TestCase("const { a, ...rest } = { a: 1, b: 2 }; return [rest.b, Object.getOwnPropertySymbols(Object.prototype).length];", "2,0")]
    public async Task PatternRestsTakeWhatIsChecked(string body, string expected)
    {
        await BoundedFunctionsAndObjectsWork($"(() => {{ try {{ {body} }} catch (error) {{ return error.name; }} }})()", expected);
    }

    /// <summary>
    ///     A script gets an error it can catch, however it goes on to use the function or object.
    /// </summary>
    [TestCase("let f = (...all) => all.length; for (let i = 0; i < 500; i++) f = f.bind(null, i); return f();", "RangeError")]
    [TestCase("return ((...all) => all.length).bind(null, ...Array(5000)).length;", "RangeError")]
    [TestCase("return ((a, b, c) => a + b + c).bind(null, 1).bind(null, 2)(3);", "6")]
    [TestCase("let o = {}; for (let i = 0; i < 300; i++) o = { __proto__: o }; return Object.keys(o).length;", "RangeError")]
    [TestCase("let o = {}; for (let i = 0; i < 300; i++) o = { __proto__: o }; return Object.defineProperties({}, { o }).o;", "RangeError")]
    [TestCase("let o = { a: 1 }; for (let i = 0; i < 9; i++) o = { __proto__: o }; return JSON.stringify([o]) + Object.create({}, { b: { value: o.a } }).b;", "[{}]1")]
    public async Task BindsAndPrototypesAreBounded(string body, string expected)
    {
        await BoundedFunctionsAndObjectsWork($"(() => {{ try {{ {body} }} catch (error) {{ return error.name; }} }})()", expected);
    }

    [Test]
    public async Task PrototypesOfNestedObjectsAreBounded()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "let o = {}; for (let i = 0; i < 300; i++) o = { __proto__: o }; JSON.stringify([o]); log('done');");
            Assert.That(TakeLog(executor), Is.Not.Empty.And.Not.Contain("done"));
        });
    }

    /// <summary>
    ///     Reading a program takes memory as well, but none of the script's.
    /// </summary>
    [Test]
    public async Task LongProgramRuns([Values] bool inFunction)
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var program = new StringBuilder(inFunction ? "function main() {\n" : string.Empty);
            const string end = "\nlog('done'); } main();";
            for (var i = 0; program.Length < executor.Comp.MaxCommandLength - 400; i++)
            {
                program.Append($@"
                    // What is known of machine {i}.
                    const machine{i} = {{ name: 'Machine {i}', amount: {i}, isBusy: false }};
                    function update{i}(state) {{
                        if (state.amount > 10 && !state.isBusy)
                            state.amount -= 5;
                        else
                            state.name = `${{state.name}} (${{state.amount}})`;
                    }}
                    update{i}(machine{i});".Replace("                    ", string.Empty).Replace("\r", string.Empty));
            }

            program.Append(inFunction ? end : "\nlog('done');");
            Execute(executor, program.ToString());
            Assert.That(TakeLog(executor), Does.Contain("done").And.Not.Contain("allocated"));
        });
    }

    /// <summary>
    ///     Compiling them would take more than the memory.
    /// </summary>
    [Test]
    public async Task RegularExpressionsAreNotCompiled()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "[" + string.Join(", ", Enumerable.Range(0, 150).Select(i => $"/(a|b)*[^c]{{{i}}}d+/.test('aab')")) + "]; log('done');");
            Assert.That(TakeLog(executor), Does.Contain("done"));
        });
    }

    [Test]
    public async Task NestedArrayRestsAreBounded()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "var " + string.Join(", ", Enumerable.Range(0, 50).Select(i => $"[...rest{i}] = 'ab'")) + "; log(rest49.join());");
            Assert.That(TakeLog(executor), Does.Contain("a,b"));
            Execute(executor, "var [" + string.Join(", ", Enumerable.Range(0, 50).Select(i => $"[...nested{i}]")) + "] = []; log('done');");
            Assert.That(TakeLog(executor), Does.Contain(Loc.GetString("executor-log-too-many-rests")).And.Not.Contain("done"));
        });
    }
}
