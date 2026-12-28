using System.Reflection;
using System.Runtime.CompilerServices;
using Acornima;
using Acornima.Ast;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Native.Symbol;
using Jint.Native.TypedArray;
using Jint.Runtime;
using Jint.Runtime.Interop;

namespace Content.Server._KS14.Packet.Scripting;

public enum OperandCheck : byte
{
    /// <summary>
    /// Only the limits, whatever the value is.
    /// </summary>
    Limits,

    /// <summary>
    /// A value that becomes a part of a template's text.
    /// </summary>
    Text,

    /// <summary>
    /// A value that '+=' adds.
    /// </summary>
    Appended,

    /// <summary>
    /// A value whose elements go into a list, or are the arguments of a call.
    /// </summary>
    Spread,

    /// <summary>
    /// A value whose properties are copied into an object.
    /// </summary>
    Copied,
}

/// <summary>
/// Has the limits checked between the operations of a statement, by putting some of the values in it into calls of a function
/// that returns what it is given. A script sees no difference: it can't get hold of the function, and everything keeps its
/// place in the source.
/// </summary>
public sealed class OperandChecks
{
    /// <summary>
    /// Roughly, for an object that has a property for each element of a list or character of a text.
    /// </summary>
    private const int BytesPerProperty = 64;

    private static readonly ConstructorInfo PreparedConstructor =
        typeof(Prepared<Script>).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic)[0];

    /// <summary>
    /// Jint takes an expression that it finds in a node's UserData for the node's own. With a constant one, a function can be
    /// called without having a name.
    /// </summary>
    private static readonly ConstructorInfo ConstantConstructor =
        typeof(Engine).Assembly.GetType("Jint.Runtime.Interpreter.Expressions.JintConstantExpression", throwOnError: true)!
            .GetConstructor([typeof(Expression), typeof(JsValue)])!;

    private readonly ScriptEngine _engine;
    private readonly Dictionary<OperandCheck, ClrFunction> _functions = new();
    private readonly ObjectPatternChecks _patternChecks;

    public OperandChecks(ScriptEngine engine)
    {
        _engine = engine;
        AddFunction(OperandCheck.Limits, _ => { });
        AddFunction(OperandCheck.Appended, value => engine.Reserve(GetLength(value) * sizeof(char)));
        AddFunction(OperandCheck.Copied, CheckCopied);
        _functions.Add(OperandCheck.Spread, new ClrFunction(engine.Jint, string.Empty, (_, arguments) => CheckSpread(arguments)));
        _functions.Add(OperandCheck.Text, new ClrFunction(engine.Jint, string.Empty, (_, arguments) => CheckText(arguments[0])));
        _patternChecks = new ObjectPatternChecks(engine, CheckCopied);
    }

    private void AddFunction(OperandCheck check, Action<JsValue> checkValue)
    {
        _functions.Add(check, new ClrFunction(_engine.Jint, string.Empty, (_, arguments) =>
        {
            _engine.CheckLimits();
            checkValue(arguments[0]);
            return arguments[0];
        }));
    }

    public Prepared<Script> AddTo(Prepared<Script> script)
    {
        var planner = new OperandCheckPlanner();
        planner.Visit(script.Program!);
        var program = new Rewriter(this, planner).VisitAndConvert(script.Program!);
        return (Prepared<Script>)PreparedConstructor.Invoke([program, script.ParserOptions, null]);
    }

    private JsValue CheckText(JsValue value)
    {
        _engine.CheckLimits();

        // The template would do the same next.
        if (value is ObjectInstance)
            value = JsString.Create(TypeConverter.ToString(value));

        if (value is JsString text)
            _engine.Charge((long)text.Length * sizeof(char));

        return value;
    }

    private void CheckCopied(JsValue value)
    {
        _engine.Reserve(GetLength(value) * BytesPerProperty);
    }

    /// <param name="arguments">The value, and the variable it is from if it is from one. Jint would say that in an error.</param>
    private JsValue CheckSpread(JsValue[] arguments)
    {
        _engine.CheckLimits();
        if (arguments.Length > 1 && !IsIterable(arguments[0]))
            throw new JavaScriptException(_engine.Jint.Intrinsics.TypeError, $"{arguments[1]} is not iterable");

        _engine.Reserve(GetLength(arguments[0]) * nint.Size);
        return arguments[0];
    }

    /// <summary>
    /// Null and undefined have an error of their own.
    /// </summary>
    private bool IsIterable(JsValue value)
    {
        return value.IsNull()
               || value.IsUndefined()
               || _engine.Jint.Intrinsics.Object.Construct([value]).HasProperty(GlobalSymbolRegistry.Iterator);
    }

    /// <summary>
    /// How many characters or elements there are, if it can be known without asking the script.
    /// </summary>
    private static long GetLength(JsValue value)
    {
        return value switch
        {
            JsString text => text.Length,
            IJsPrimitive { PrimitiveValue: JsString text } => text.Length,
            JsArray array => array.Length,
            JsTypedArray array => array.Length,
            _ => 0,
        };
    }

    /// <summary>
    /// Puts the planned checks into a program.
    /// </summary>
    private sealed class Rewriter(OperandChecks checks, OperandCheckPlanner plan) : AstRewriter
    {
        public override object? Visit(Node node)
        {
            var result = (Node)base.Visit(node)!;
            if (!ReferenceEquals(result, node))
                CopyPlace(node, result);

            if (!plan.Values.TryGetValue(node, out var check))
                return result;

            var value = (Expression)result;
            return check == OperandCheck.Spread && node is Identifier variable
                ? Call(node, checks._functions[check], value, CreateText(node, variable.Name))
                : Call(node, checks._functions[check], value);
        }

        protected override object? VisitMemberExpression(MemberExpression node)
        {
            if (!plan.Names.Contains(node))
                return base.VisitMemberExpression(node);

            var name = CreateText(node.Property, ((Identifier)node.Property).Name);
            var property = Call(node.Property, checks._functions[OperandCheck.Limits], name);
            return new MemberExpression(VisitAndConvert(node.Object), property, computed: true, node.Optional);
        }

        protected override object? VisitObjectPattern(ObjectPattern node)
        {
            var pattern = (ObjectPattern)base.VisitObjectPattern(node)!;
            var parts = new List<Node>();
            for (var i = 0; i < node.Properties.Count; i++)
            {
                if (plan.PatternParts.Contains(node.Properties[i]))
                    parts.Add(CreatePatternCheck(node.Properties[i]));

                parts.Add(pattern.Properties[i]);
            }

            return parts.Count == node.Properties.Count
                ? pattern
                : new ObjectPattern(NodeList.From(parts));
        }

        /// <summary>
        /// Jint goes on after an await or yield by where in the source it is.
        /// </summary>
        private static void CopyPlace(Node from, Node to)
        {
            GetRange(to) = from.Range;
            GetLocation(to) = from.Location;
            to.UserData = from.UserData; // The source text, for a function.
        }

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_range")]
        private static extern ref Acornima.Range GetRange(Node node);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_location")]
        private static extern ref SourceLocation GetLocation(Node node);

        /// <summary>
        /// Makes '[key()]: {} = {}', or '[key()]: {} = value()' before '...rest'. See <see cref="ObjectPatternChecks"/>.
        /// </summary>
        private AssignmentProperty CreatePatternCheck(Node place)
        {
            var isRest = place is RestElement;
            var key = Call(place, isRest ? checks._patternChecks.GetRestKey : checks._patternChecks.GetKey);
            var target = new ObjectPattern(new NodeList<Node>()) { Range = place.Range, Location = place.Location };
            Expression source = isRest
                ? Call(place, checks._patternChecks.GetRestValue)
                : new ObjectExpression(new NodeList<Node>()) { Range = place.Range, Location = place.Location };
            var value = new AssignmentPattern(target, source) { Range = place.Range, Location = place.Location };
            return new AssignmentProperty(key, value, computed: true, shorthand: false)
            {
                Range = place.Range,
                Location = place.Location,
            };
        }

        private static StringLiteral CreateText(Node place, string text)
        {
            return new StringLiteral(text, text) { Range = place.Range, Location = place.Location };
        }

        private static CallExpression Call(Node place, ClrFunction function, params Expression[] arguments)
        {
            var callee = new Identifier((place as Identifier)?.Name ?? string.Empty) { Range = place.Range, Location = place.Location };
            callee.UserData = ConstantConstructor.Invoke([callee, function]);
            return new CallExpression(callee, NodeList.From(arguments), optional: false) { Range = place.Range, Location = place.Location };
        }
    }
}
