namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-510, FR-511, §4.117: the save-time check of a parsed formula. It reports, in source order:
/// <list type="bullet">
/// <item><c>FORMULA_UNKNOWN_NAME</c>: a call of a function that isn't in the catalogue (<c>eval(…)</c>, <c>foo(1)</c>), a
/// method other than the four macros (<c>x.lower()</c>), and, when the declared inputs are given, a name that is neither an
/// input nor a macro variable in scope.</item>
/// <item><c>FORMULA_SYNTAX</c>: a call with the wrong number of arguments.</item>
/// </list>
/// Types aren't checked here: inputs are JSON whose shape is only known at run time.
/// </summary>
internal static class FormulaChecker
{
    public static List<FormulaError> Check(FormulaExpression expression, IReadOnlyCollection<string>? inputs)
    {
        var errors = new List<FormulaError>();
        var declared = inputs is null ? null : new HashSet<string>(inputs, StringComparer.Ordinal);
        Walk(expression.Root, declared, [], errors);
        return [.. errors.OrderBy(e => e.Position)];
    }

    public static string ArityMessage(FormulaFunction function, int count)
    {
        var expected = function.MinArguments == function.MaxArguments
            ? $"{function.MinArguments} argument{(function.MinArguments == 1 ? string.Empty : "s")}"
            : $"{function.MinArguments} or {function.MaxArguments} arguments";
        return $"{function.Info.Name} takes {expected}, not {count}: {function.Info.Signature}";
    }

    private static void Walk(FormulaNode node, HashSet<string>? inputs, List<string> scope, List<FormulaError> errors)
    {
        switch (node)
        {
            case NameNode n when inputs is not null && !scope.Contains(n.Name, StringComparer.Ordinal) && !inputs.Contains(n.Name):
                errors.Add(new FormulaError(FormulaErrorCodes.UnknownName, $"unknown name '{n.Name}'; it isn't a declared input", n.Position));
                break;
            case MemberNode m:
                Walk(m.Target, inputs, scope, errors);
                break;
            case IndexNode i:
                Walk(i.Target, inputs, scope, errors);
                Walk(i.Index, inputs, scope, errors);
                break;
            case UnaryNode u:
                Walk(u.Operand, inputs, scope, errors);
                break;
            case BinaryNode b:
                Walk(b.Left, inputs, scope, errors);
                Walk(b.Right, inputs, scope, errors);
                break;
            case ConditionalNode c:
                Walk(c.Condition, inputs, scope, errors);
                Walk(c.Then, inputs, scope, errors);
                Walk(c.Otherwise, inputs, scope, errors);
                break;
            case ListNode l:
                l.Items.ToList().ForEach(item => Walk(item, inputs, scope, errors));
                break;
            case MapNode m:
                m.Entries.ToList().ForEach(e => Walk(e.Value, inputs, scope, errors));
                break;
            case CallNode c:
                CheckCall(c, errors);
                if (c.Receiver is not null)
                {
                    Walk(c.Receiver, inputs, scope, errors);
                }

                c.Arguments.ToList().ForEach(a => Walk(a, inputs, scope, errors));
                break;
            case MacroNode m:
                Walk(m.Target, inputs, scope, errors);
                scope.Add(m.Variable);
                Walk(m.Body, inputs, scope, errors);
                scope.RemoveAt(scope.Count - 1);
                break;
        }
    }

    private static void CheckCall(CallNode call, List<FormulaError> errors)
    {
        if (call.Receiver is not null)
        {
            errors.Add(new FormulaError(
                FormulaErrorCodes.UnknownName,
                $"unknown method '{call.Name}'; only all, exists, map and filter follow a '.' (write {call.Name}(x, …) for a function)",
                call.Position));
            return;
        }

        var function = FormulaCatalogue.Find(call.Name);
        if (function is null)
        {
            errors.Add(new FormulaError(FormulaErrorCodes.UnknownName, $"unknown function '{call.Name}'", call.Position));
        }
        else if (call.Arguments.Count < function.MinArguments || call.Arguments.Count > function.MaxArguments)
        {
            errors.Add(new FormulaError(FormulaErrorCodes.Syntax, ArityMessage(function, call.Arguments.Count), call.Position));
        }
    }
}
