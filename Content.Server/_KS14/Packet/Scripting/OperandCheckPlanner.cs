using System.Runtime.CompilerServices;
using Acornima.Ast;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Finds the places in a program where <see cref="OperandChecks"/> are needed. Jint checks the limits before each statement, so
/// only what happens within one is looked at: before an operation that copies a value of any size, and after every few others.
/// </summary>
public sealed partial class OperandCheckPlanner
{
    /// <summary>
    /// How many operations there can be without a check. Each can take as long as looking through one value.
    /// </summary>
    private const int MaxUnchecked = 8;

    /// <summary>
    /// How many '[...rest]' there can be without one, as within one pattern.
    /// </summary>
    private const int MaxArrayRests = 16;

    /// <summary>
    /// The expressions whose value is checked, once they are evaluated.
    /// </summary>
    public readonly Dictionary<Node, OperandCheck> Values = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The property names that are checked, for where neither the object nor the result can be.
    /// </summary>
    public readonly HashSet<MemberExpression> Names = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The parts of object patterns that a check goes before.
    /// </summary>
    public readonly HashSet<Node> PatternParts = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The most there can have been since the last check.
    /// </summary>
    private Work _unchecked;

    /// <summary>
    /// <see cref="_unchecked"/> where the current optional chain can end early.
    /// </summary>
    private Work _uncheckedAtChainEnd;

    /// <summary>
    /// The links of optional chains that have to stay links, as the chain can end in them.
    /// </summary>
    private readonly HashSet<Node> _skippable = new(ReferenceEqualityComparer.Instance);

    private readonly record struct Work(int Operations, int ArrayRests)
    {
        public static readonly Work Overdue = new(MaxUnchecked, 0);

        public bool IsOverdue => Operations >= MaxUnchecked;

        public static Work Max(Work first, Work second)
        {
            return new Work(Math.Max(first.Operations, second.Operations), Math.Max(first.ArrayRests, second.ArrayRests));
        }
    }

    private enum Position : byte
    {
        /// <summary>
        /// Only the value counts, so it can be replaced by a call that returns the same value.
        /// </summary>
        Value,

        /// <summary>
        /// As <see cref="Value"/>, but a function without a name gets one from here.
        /// </summary>
        Named,

        /// <summary>
        /// What a function returns. A call here must stay the last thing the function does.
        /// </summary>
        Returned,

        /// <summary>
        /// More than the value counts, such as the object that a method is called on.
        /// </summary>
        Fixed,
    }

    /// <exception cref="ScriptLimitException">There is a statement that can't be checked often enough.</exception>
    public void Visit(Script script)
    {
        VisitStatements(script.Body);
    }

    private void CountOperation()
    {
        _unchecked = _unchecked with { Operations = _unchecked.Operations + 1 };
    }

    private void CountArrayRest()
    {
        if (_unchecked.ArrayRests == MaxArrayRests)
            throw new ScriptLimitException(ScriptLimit.ArrayRests);

        _unchecked = Work.Overdue with { ArrayRests = _unchecked.ArrayRests + 1 };
    }

    #region Statements

    private void VisitStatements(in NodeList<Statement> statements)
    {
        foreach (var statement in statements)
        {
            VisitStatement(statement);
        }
    }

    private void VisitStatement(Statement? statement)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        _unchecked = default;
        switch (statement)
        {
            case null or Directive:
                break;
            case ExpressionStatement expression:
                Visit(expression.Expression, Position.Value);
                break;
            case VariableDeclaration declaration:
                VisitDeclaration(declaration);
                break;
            case FunctionDeclaration function:
                VisitFunction(function);
                break;
            case ClassDeclaration type:
                VisitClass(type);
                break;
            case ReturnStatement result:
                Visit(result.Argument, Position.Returned);
                break;
            case ThrowStatement error:
                Visit(error.Argument, Position.Value);
                break;
            case BlockStatement block:
                VisitStatements(block.Body);
                break;
            case LabeledStatement labeled:
                VisitStatement(labeled.Body);
                break;
            case TryStatement attempt:
                VisitTry(attempt);
                break;
            default:
                VisitBranch(statement);
                break;
        }
    }

    private void VisitTry(TryStatement attempt)
    {
        VisitStatement(attempt.Block);
        if (attempt.Handler is { } handler)
        {
            VisitPattern(handler.Param);
            VisitStatement(handler.Body);
        }

        VisitStatement(attempt.Finalizer);
    }

    private void VisitBranch(Statement statement)
    {
        switch (statement)
        {
            case IfStatement choice:
                Visit(choice.Test, Position.Value);
                VisitStatement(choice.Consequent);
                VisitStatement(choice.Alternate);
                break;
            case SwitchStatement choice:
                VisitSwitch(choice);
                break;
            case WithStatement scope:
                Visit(scope.Object, Position.Value);
                VisitStatement(scope.Body);
                break;
            case WhileStatement loop:
                VisitRepeated(loop.Test);
                VisitStatement(loop.Body);
                break;
            case DoWhileStatement loop:
                VisitStatement(loop.Body);
                VisitRepeated(loop.Test);
                break;
            case ForStatement loop:
                VisitFor(loop);
                break;
            case ForInStatement loop:
                VisitForEach(loop.Left, loop.Right, loop.Body);
                break;
            case ForOfStatement loop:
                VisitForEach(loop.Left, loop.Right, loop.Body);
                break;
        }
    }

    private void VisitSwitch(SwitchStatement choice)
    {
        Visit(choice.Discriminant, Position.Value);
        foreach (var option in choice.Cases)
        {
            Visit(option.Test, Position.Value);
        }

        foreach (var option in choice.Cases)
        {
            VisitStatements(option.Consequent);
        }
    }

    private void VisitFor(ForStatement loop)
    {
        if (loop.Init is VariableDeclaration declaration)
            VisitDeclaration(declaration);
        else
            Visit(loop.Init, Position.Value);

        VisitRepeated(loop.Test);
        VisitRepeated(loop.Update);
        VisitStatement(loop.Body);
    }

    private void VisitForEach(Node target, Expression source, Statement body)
    {
        Visit(source, Position.Value);
        _unchecked = Work.Overdue;
        if (target is VariableDeclaration declaration)
            VisitDeclaration(declaration);
        else
            VisitPattern(target);

        VisitStatement(body);
    }

    /// <summary>
    /// A part of a loop. It is checked in each iteration, however little there is in the loop.
    /// </summary>
    private void VisitRepeated(Expression? expression)
    {
        _unchecked = Work.Overdue;
        Visit(expression, Position.Value);
    }

    private void VisitDeclaration(VariableDeclaration declaration)
    {
        foreach (var declarator in declaration.Declarations)
        {
            Visit(declarator.Init, Position.Named);
            VisitPattern(declarator.Id);
        }
    }

    #endregion

    #region Functions

    private void VisitFunction(IFunction function)
    {
        VisitSeparately(() =>
        {
            foreach (var parameter in function.Params)
            {
                VisitPattern(parameter);
            }

            if (function.Body is FunctionBody body)
            {
                VisitStatements(body.Body);
                return;
            }

            _unchecked = default;
            Visit(function.Body, Position.Returned);
        });
    }

    private void VisitClass(IClass type)
    {
        Visit(type.SuperClass, Position.Value);
        foreach (var member in type.Body.Body)
        {
            if (member is StaticBlock block)
            {
                VisitSeparately(() => VisitStatements(block.Body));
                continue;
            }

            if (member is not ClassProperty property)
                continue;

            if (property.Computed)
                Visit(property.Key, Position.Value);

            if (property.Value is IFunction method and not ArrowFunctionExpression)
                VisitFunction(method);
            else
                VisitSeparately(() => Visit(property.Value, Position.Named));
        }
    }

    /// <summary>
    /// What isn't done here, but every time something is called. The first check in it stands for the call, too.
    /// </summary>
    private void VisitSeparately(Action visit)
    {
        var outer = (_unchecked, _uncheckedAtChainEnd);
        _unchecked = Work.Overdue;
        visit();
        (_unchecked, _uncheckedAtChainEnd) = outer;
    }

    #endregion

    #region Patterns

    private void VisitPattern(Node? target)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();
        switch (target)
        {
            case AssignmentPattern pattern:
                VisitConditionally(() => Visit(pattern.Right, Position.Named));
                VisitPattern(pattern.Left);
                break;
            case ArrayPattern pattern:
                foreach (var element in pattern.Elements)
                {
                    if (element is RestElement)
                        CountArrayRest();

                    VisitPattern(element);
                }

                break;
            case ObjectPattern pattern:
                foreach (var property in pattern.Properties)
                {
                    VisitPatternPart(property);
                }

                break;
            case RestElement rest:
                VisitPattern(rest.Argument);
                break;
            case Expression expression:
                Visit(expression, Position.Fixed);
                break;
        }
    }

    private void VisitPatternPart(Node part)
    {
        if (part is RestElement || _unchecked.IsOverdue)
        {
            PatternParts.Add(part);
            _unchecked = default;
        }

        if (part is not AssignmentProperty property)
        {
            VisitPattern(part);
            return;
        }

        if (property.Computed)
            Visit(property.Key, Position.Value);

        VisitPattern(property.Value);
    }

    #endregion
}
