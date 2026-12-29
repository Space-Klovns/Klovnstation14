using System.Runtime.CompilerServices;
using Acornima;
using Acornima.Ast;

namespace Content.Server._KS14.Packet.Scripting;

public sealed partial class OperandCheckPlanner
{
    /// <summary>
    /// Has the value checked before what is done with it.
    /// </summary>
    private void Require(Expression expression, OperandCheck check)
    {
        Visit(expression, Position.Value);
        Values[expression] = check;
        _unchecked = default;
    }

    private void VisitConditionally(Action visit)
    {
        var skipped = _unchecked;
        visit();
        _unchecked = Work.Max(_unchecked, skipped);
    }

    private void Visit(Node? node, Position position)
    {
        if (node == null)
            return;

        RuntimeHelpers.EnsureSufficientExecutionStack();
        VisitParts(node, position);
        if (node is not (Literal and not RegExpLiteral or IFunction))
            CountOperation();

        if (!_unchecked.IsOverdue || !CanReplace(node, position))
            return;

        Values[node] = OperandCheck.Limits;
        _unchecked = default;
    }

    private static bool CanReplace(Node node, Position position)
    {
        return node switch
        {
            _ when position == Position.Fixed => false,

            // Their parts are enough, and long rows of them stay flat.
            BinaryExpression or ConditionalExpression or SequenceExpression => false,
            IFunction or IClass => position != Position.Named,
            CallExpression or TaggedTemplateExpression => position != Position.Returned,
            Super or PrivateIdentifier => false,
            _ => true,
        };
    }

    private void VisitParts(Node node, Position position)
    {
        switch (node)
        {
            case BinaryExpression binary:
                VisitBinary(binary, position);
                break;
            case ConditionalExpression conditional:
                VisitConditional(conditional, position);
                break;
            case SequenceExpression sequence:
                for (var i = 0; i < sequence.Expressions.Count; i++)
                {
                    Visit(sequence.Expressions[i], i < sequence.Expressions.Count - 1 ? Position.Value : ForPart(position));
                }

                break;
            case UnaryExpression unary:
                Visit(unary.Argument, unary is UpdateExpression || unary.Operator is Operator.Delete or Operator.TypeOf ? Position.Fixed : Position.Value);
                break;
            case AssignmentExpression assignment:
                VisitAssignment(assignment);
                break;
            case MemberExpression member:
                VisitMember(member);
                break;
            case ChainExpression chain:
                VisitChain(chain);
                break;
            case CallExpression call:
                Visit(call.Callee, Position.Fixed);
                if (call.Optional)
                    _uncheckedAtChainEnd = Work.Max(_uncheckedAtChainEnd, _unchecked);

                VisitList(call.Arguments);
                break;
            case NewExpression creation:
                Visit(creation.Callee, Position.Fixed);
                VisitList(creation.Arguments);
                break;
            default:
                VisitOtherParts(node);
                break;
        }
    }

    private void VisitOtherParts(Node node)
    {
        switch (node)
        {
            case TemplateLiteral template:
                foreach (var expression in template.Expressions)
                {
                    Require(expression, OperandCheck.Text);
                }

                break;
            case TaggedTemplateExpression template:
                Visit(template.Tag, Position.Fixed);
                VisitList(template.Quasi.Expressions);
                break;
            case ArrayExpression array:
                VisitList(array.Elements);
                break;
            case ObjectExpression instance:
                VisitProperties(instance);
                break;
            case AwaitExpression wait:
                Visit(wait.Argument, Position.Value);
                break;
            case YieldExpression yield:
                Visit(yield.Argument, Position.Value);
                break;
            case ImportExpression import:
                Visit(import.Source, Position.Value);
                Visit(import.Options, Position.Value);
                break;
            case IFunction function:
                VisitFunction(function);
                break;
            case IClass type:
                VisitClass(type);
                break;
        }
    }

    /// <summary>
    /// For the last part of an expression, which its value comes from.
    /// </summary>
    private static Position ForPart(Position position)
    {
        return position == Position.Returned ? Position.Returned : Position.Value;
    }

    private void VisitBinary(BinaryExpression binary, Position position)
    {
        Visit(binary.Left, Position.Value);
        if (binary is LogicalExpression)
        {
            VisitConditionally(() => Visit(binary.Right, ForPart(position)));
            return;
        }

        // The check of the right side comes before the operator does its work, so that counts first.
        CountOperation();
        Visit(binary.Right, Position.Value);
    }

    private void VisitConditional(ConditionalExpression conditional, Position position)
    {
        Visit(conditional.Test, Position.Value);
        var before = _unchecked;
        Visit(conditional.Consequent, ForPart(position));
        var afterConsequent = _unchecked;
        _unchecked = before;
        Visit(conditional.Alternate, ForPart(position));
        _unchecked = Work.Max(_unchecked, afterConsequent);
    }

    private void VisitAssignment(AssignmentExpression assignment)
    {
        if (assignment.Left is DestructuringPattern pattern)
        {
            Visit(assignment.Right, Position.Named);
            VisitPattern(pattern);
            return;
        }

        Visit(assignment.Left, Position.Fixed);
        switch (assignment.Operator)
        {
            case Operator.Assignment:
                Visit(assignment.Right, Position.Named);
                break;
            case Operator.AdditionAssignment:
                Require(assignment.Right, OperandCheck.Appended);
                break;
            case Operator.LogicalAndAssignment or Operator.LogicalOrAssignment or Operator.NullishCoalescingAssignment:
                VisitConditionally(() => Visit(assignment.Right, Position.Named));
                break;
            default:
                Visit(assignment.Right, Position.Value);
                break;
        }
    }

    private void VisitMember(MemberExpression member)
    {
        var isObjectFixed = member.Object is Super || _skippable.Contains(member.Object);
        Visit(member.Object, isObjectFixed ? Position.Fixed : Position.Value);
        if (member.Optional)
            _uncheckedAtChainEnd = Work.Max(_uncheckedAtChainEnd, _unchecked);

        if (member.Computed)
        {
            Visit(member.Property, Position.Value);
        }
        else if (isObjectFixed && _unchecked.IsOverdue && member.Property is Identifier)
        {
            Names.Add(member);
            _unchecked = default;
        }
    }

    private void VisitChain(ChainExpression chain)
    {
        FindSkippable(chain.Expression);
        var outer = _uncheckedAtChainEnd;
        _uncheckedAtChainEnd = default;
        Visit(chain.Expression, Position.Fixed);
        _unchecked = Work.Max(_unchecked, _uncheckedAtChainEnd);
        _uncheckedAtChainEnd = outer;
    }

    /// <summary>
    /// Finds the links of a chain that aren't evaluated, or end the ones after them, when an optional one has no value.
    /// </summary>
    private void FindSkippable(Expression? link)
    {
        var links = new List<Node>();
        while (link is MemberExpression or CallExpression)
        {
            links.Add(link);
            if (link is MemberExpression { Optional: true } or CallExpression { Optional: true })
            {
                _skippable.UnionWith(links);
                links.Clear();
            }

            link = link is MemberExpression member ? member.Object : ((CallExpression)link).Callee;
        }
    }

    private void VisitList<T>(in NodeList<T> values) where T : Node?
    {
        foreach (var value in values)
        {
            if (value is SpreadElement spread)
                Require(spread.Argument, OperandCheck.Spread);
            else
                Visit(value, Position.Value);
        }
    }

    private void VisitProperties(ObjectExpression instance)
    {
        foreach (var part in instance.Properties)
        {
            if (part is SpreadElement spread)
            {
                Require(spread.Argument, OperandCheck.Copied);
                continue;
            }

            if (part is not Property property)
                continue;

            if (property.Computed)
                Visit(property.Key, Position.Value);

            // In '{ name }' the name and the value are the same node.
            Visit(property.Value, property.Shorthand ? Position.Fixed : Position.Named);
        }
    }
}
