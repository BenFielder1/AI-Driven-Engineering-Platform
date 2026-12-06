using System.Runtime.CompilerServices;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-510, §4.117: evaluates a parsed formula over named input values. Semantics:
/// <list type="bullet">
/// <item>Field or index access on <c>null</c>, a missing key, a non-map or non-list, or an index out of range gives
/// <c>null</c> (the packs' tolerant readers).</item>
/// <item><c>==</c> and <c>!=</c> compare by value; ordering comparisons are defined for two numbers or two strings
/// (ordinal) and are <c>false</c> otherwise.</item>
/// <item>Arithmetic is decimal; on anything but numbers (bar <c>+</c> joining two strings or two lists), division by zero,
/// overflow, and a macro on a non-list are <c>FORMULA_EVAL</c>. <c>!</c>, <c>&amp;&amp;</c>, <c>||</c>, <c>? :</c> and
/// the macros' conditions need booleans.</item>
/// <item><c>&amp;&amp;</c>, <c>||</c> and <c>? :</c> evaluate only the side they need.</item>
/// <item><c>x in list</c> is membership by value; <c>k in map</c> is a key test; <c>x in null</c> is <c>false</c>.</item>
/// </list>
/// Each node visited and each macro iteration is a step (<see cref="FormulaLimits.MaxSteps"/>).
/// </summary>
internal sealed class FormulaEvaluator
{
    private readonly IReadOnlyDictionary<string, FormulaValue> _inputs;

    private readonly EvaluationBudget _budget;

    private readonly List<(string Name, FormulaValue Value)> _scope = [];

    private FormulaEvaluator(IReadOnlyDictionary<string, FormulaValue> inputs, EvaluationBudget budget)
    {
        _inputs = inputs;
        _budget = budget;
    }

    public static (FormulaValue Value, int Steps) Evaluate(
        FormulaNode root, IReadOnlyDictionary<string, FormulaValue> inputs, CancellationToken cancellationToken)
    {
        var budget = new EvaluationBudget(cancellationToken);
        return (Evaluate(root, inputs, budget), budget.Steps);
    }

    /// <summary>Evaluates <paramref name="root"/> on a <paramref name="budget"/> shared with other formulas (FR-521: every
    /// formula of one rule evaluation shares one budget).</summary>
    public static FormulaValue Evaluate(FormulaNode root, IReadOnlyDictionary<string, FormulaValue> inputs, EvaluationBudget budget) =>
        new FormulaEvaluator(inputs, budget).Eval(root);

    private FormulaValue Eval(FormulaNode node)
    {
        _budget.Step(node.Position);
        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
        }
        catch (InsufficientExecutionStackException)
        {
            throw FormulaException.Limit("the formula is nested too deeply", node.Position);
        }

        return node switch
        {
            LiteralNode l => l.Value,
            NameNode n => Lookup(n),
            MemberNode m => Eval(m.Target) is FormulaMap map ? map.Get(m.Field) : FormulaValue.Null,
            IndexNode i => Index(Eval(i.Target), Eval(i.Index)),
            UnaryNode u => Unary(u),
            BinaryNode b => Binary(b),
            ConditionalNode c => Condition(c.Condition, "the condition of '? :'") ? Eval(c.Then) : Eval(c.Otherwise),
            ListNode l => _budget.Built(FormulaValue.FromList(l.Items.Select(Eval).ToList()), l.Position),
            MapNode m => _budget.Built(FormulaValue.FromMap(m.Entries.Select(e => new KeyValuePair<string, FormulaValue>(e.Key, Eval(e.Value))).ToList()), m.Position),
            CallNode c => Call(c),
            MacroNode m => Macro(m),
            _ => throw FormulaException.Eval("unknown expression", node.Position),
        };
    }

    private FormulaValue Lookup(NameNode node)
    {
        for (var i = _scope.Count - 1; i >= 0; i--)
        {
            if (string.Equals(_scope[i].Name, node.Name, StringComparison.Ordinal))
            {
                return _scope[i].Value;
            }
        }

        return _inputs.TryGetValue(node.Name, out var value)
            ? value
            : throw new FormulaException(new FormulaError(FormulaErrorCodes.UnknownName, $"unknown name '{node.Name}'", node.Position));
    }

    private static FormulaValue Index(FormulaValue target, FormulaValue index) => (target, index) switch
    {
        (FormulaMap map, FormulaString key) => map.Get(key.Value),
        (FormulaList list, FormulaNumber n) when n.Value == decimal.Truncate(n.Value) && n.Value >= 0 && n.Value < list.Items.Count
            => list.Items[(int)n.Value],
        _ => FormulaValue.Null,
    };

    private FormulaValue Unary(UnaryNode node)
    {
        var operand = Eval(node.Operand);
        if (node.Operator == "!")
        {
            return operand is FormulaBoolean b
                ? FormulaValue.FromBoolean(!b.Value)
                : throw FormulaException.Eval($"'!' needs a boolean, not {operand.KindName}", node.Position);
        }

        return operand is FormulaNumber n
            ? FormulaValue.FromNumber(-n.Value)
            : throw FormulaException.Eval($"'-' needs a number, not {operand.KindName}", node.Position);
    }

    private FormulaValue Binary(BinaryNode node)
    {
        switch (node.Operator)
        {
            case "&&":
                return FormulaValue.FromBoolean(Condition(node.Left, "'&&'") && Condition(node.Right, "'&&'"));
            case "||":
                return FormulaValue.FromBoolean(Condition(node.Left, "'||'") || Condition(node.Right, "'||'"));
        }

        var left = Eval(node.Left);
        var right = Eval(node.Right);
        return node.Operator switch
        {
            "==" => FormulaValue.FromBoolean(Same(left, right, node.Position)),
            "!=" => FormulaValue.FromBoolean(!Same(left, right, node.Position)),
            "<" => FormulaValue.FromBoolean(CatalogueLists.Compare(left, right) is < 0),
            "<=" => FormulaValue.FromBoolean(CatalogueLists.Compare(left, right) is <= 0),
            ">" => FormulaValue.FromBoolean(CatalogueLists.Compare(left, right) is > 0),
            ">=" => FormulaValue.FromBoolean(CatalogueLists.Compare(left, right) is >= 0),
            "in" => In(left, right, node.Position),
            "+" => Add(left, right, node.Position),
            _ => Arithmetic(node.Operator, left, right, node.Position),
        };
    }

    private FormulaValue Add(FormulaValue left, FormulaValue right, int position) => (left, right) switch
    {
        (FormulaNumber a, FormulaNumber b) => Checked(() => a.Value + b.Value, position),
        (FormulaString a, FormulaString b) => _budget.Built(FormulaValue.FromText(Concat(a.Value, b.Value, position)), position),
        (FormulaList a, FormulaList b) => _budget.Built(FormulaValue.FromList(a.Items.Concat(b.Items)), position),
        _ => throw FormulaException.Eval($"'+' needs two numbers, two strings or two lists, not {left.KindName} and {right.KindName}", position),
    };

    private static string Concat(string a, string b, int position) =>
        (long)a.Length + b.Length > FormulaLimits.MaxStringLength
            ? throw FormulaException.Limit($"a string is longer than {FormulaLimits.MaxStringLength} characters", position)
            : a + b;

    private static FormulaValue Arithmetic(string op, FormulaValue left, FormulaValue right, int position)
    {
        if (left is not FormulaNumber a || right is not FormulaNumber b)
        {
            throw FormulaException.Eval($"'{op}' needs two numbers, not {left.KindName} and {right.KindName}", position);
        }

        if (op is "/" or "%" && b.Value == 0)
        {
            throw FormulaException.Eval("division by zero", position);
        }

        return op switch
        {
            "-" => Checked(() => a.Value - b.Value, position),
            "*" => Checked(() => a.Value * b.Value, position),
            "/" => Checked(() => a.Value / b.Value, position),
            _ => Checked(() => a.Value % b.Value, position),
        };
    }

    private static FormulaValue Checked(Func<decimal> operation, int position)
    {
        try
        {
            return FormulaValue.FromNumber(operation());
        }
        catch (OverflowException)
        {
            throw FormulaException.Eval("the number is out of range", position);
        }
    }

    /// <summary>FR-521: value equality, charged by the size of both sides (it may walk them).</summary>
    private bool Same(FormulaValue left, FormulaValue right, int position)
    {
        _budget.Charge(FormulaValue.Add(left.Nodes, right.Nodes), position);
        return left.Equals(right);
    }

    private FormulaValue In(FormulaValue item, FormulaValue container, int position)
    {
        _budget.Charge(FormulaValue.Add(item.Nodes, container.Nodes), position);
        return InUncharged(item, container, position);
    }

    private static FormulaValue InUncharged(FormulaValue item, FormulaValue container, int position) => container switch
    {
        FormulaList list => FormulaValue.FromBoolean(list.Items.Contains(item)),
        FormulaMap map => FormulaValue.FromBoolean(item is FormulaString key && map.Has(key.Value)),
        FormulaNull => FormulaValue.False,
        _ => throw FormulaException.Eval($"'in' needs a list or a map, not {container.KindName}", position),
    };

    private bool Condition(FormulaNode node, string what) =>
        Eval(node) is FormulaBoolean b
            ? b.Value
            : throw FormulaException.Eval($"{what} needs a boolean", node.Position);

    private FormulaValue Call(CallNode node)
    {
        var function = node.Receiver is null ? FormulaCatalogue.Find(node.Name) : null;
        if (function is null)
        {
            throw new FormulaException(new FormulaError(FormulaErrorCodes.UnknownName, $"unknown function '{node.Name}'", node.Position));
        }

        if (node.Arguments.Count < function.MinArguments || node.Arguments.Count > function.MaxArguments)
        {
            throw FormulaException.Eval(FormulaChecker.ArityMessage(function, node.Arguments.Count), node.Position);
        }

        var arguments = node.Arguments.Select(Eval).ToList();
        try
        {
            return _budget.Built(function.Body(new FunctionCall(node.Name, arguments, node.Position, _budget)), node.Position);
        }
        catch (OverflowException)
        {
            throw FormulaException.Eval($"{node.Name}: the number is out of range", node.Position);
        }
    }

    private FormulaValue Macro(MacroNode node)
    {
        var target = Eval(node.Target);
        if (target is not FormulaList list)
        {
            throw FormulaException.Eval($"'{node.Macro}' needs a list, not {target.KindName}", node.Position);
        }

        var results = new List<FormulaValue>();
        foreach (var item in list.Items)
        {
            _budget.Step(node.Position);
            _scope.Add((node.Variable, item));
            try
            {
                switch (node.Macro)
                {
                    case "map":
                        results.Add(Eval(node.Body));
                        break;
                    case "filter":
                        if (Condition(node.Body, "the condition of 'filter'"))
                        {
                            results.Add(item);
                        }

                        break;
                    case "all":
                        if (!Condition(node.Body, "the condition of 'all'"))
                        {
                            return FormulaValue.False;
                        }

                        break;
                    default:
                        if (Condition(node.Body, "the condition of 'exists'"))
                        {
                            return FormulaValue.True;
                        }

                        break;
                }
            }
            finally
            {
                _scope.RemoveAt(_scope.Count - 1);
            }
        }

        return node.Macro switch
        {
            "all" => FormulaValue.True,
            "exists" => FormulaValue.False,
            _ => _budget.Built(FormulaValue.FromList(results), node.Position),
        };
    }
}
