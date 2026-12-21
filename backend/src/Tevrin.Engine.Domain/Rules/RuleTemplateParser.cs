using System.Globalization;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-618 (1.1.0, §4.129): reads a template as it is saved. Tags are <c>{{ formula }}</c>, <c>{{ md(formula) }}</c>,
/// <c>{{#if formula}}</c>, <c>{{#each formula as name}}</c>, <c>{{else}}</c>, <c>{{/if}}</c> and <c>{{/each}}</c>; anything
/// else is text. A block tag alone on its line (only spaces or tabs around it) takes its whole line with it, so it leaves
/// no blank line. Problems, each with its offset in the template: an unclosed or mismatched block, an <c>else</c> outside a
/// block, an unknown block tag or a formula that doesn't parse are <c>FORMULA_SYNTAX</c>; a name that isn't in scope (the
/// inputs, the <c>let</c> names, the place names and the enclosing <c>each</c> names with their <c>_index</c>) is
/// <c>FORMULA_UNKNOWN_NAME</c>; a template over 60,000 characters or blocks nested more than 8 deep are
/// <c>FORMULA_LIMIT</c>. Names are checked only when the structure is sound.
/// </summary>
internal static class RuleTemplateParser
{
    private const string Path = "template";
    private const string MarkdownCall = "md";

    /// <summary>The template of <paramref name="source"/> over the names in <paramref name="scope"/>, or its problems
    /// (added to <paramref name="errors"/>); <paramref name="saw"/> sees every formula (place-name tracking).</summary>
    public static RenderTemplate? Parse(string source, IReadOnlyList<string> scope, List<RuleDiagnostic> errors, Action<FormulaExpression>? saw = null)
    {
        if (source.Length > RenderTemplate.MaxLength)
        {
            errors.Add(new RuleDiagnostic(FormulaErrorCodes.Limit, Path, $"A template is at most {RenderTemplate.MaxLength:N0} characters, not {source.Length:N0}."));
            return null;
        }

        var problems = new List<RuleDiagnostic>();
        var tokens = Tokenise(source, problems);
        if (problems.Count == 0)
        {
            Standalone(source, tokens);
        }

        var built = problems.Count == 0 ? Build(tokens, problems) : null;
        if (problems.Count > 0 || built is null)
        {
            errors.AddRange(problems);
            return null;
        }

        var nodes = Fill(source, built);
        var names = new List<RuleDiagnostic>();
        CheckNames(nodes, [.. scope], names, saw);
        errors.AddRange(names.OrderBy(n => n.Position));
        return names.Count == 0 ? new RenderTemplate(source, nodes) : null;
    }

    private enum TagKind
    {
        Text,
        Insert,
        If,
        Each,
        Else,
        EndIf,
        EndEach,
    }

    /// <summary>A text run or a tag: its kind, where it starts and ends in the template, and (a tag) its parsed parts.</summary>
    private sealed class Token(TagKind kind, int start, int end)
    {
        public TagKind Kind { get; } = kind;

        public int Start { get; } = start;

        public int End { get; } = end;

        /// <summary>A text token's kept range, narrowed by the standalone lines of the tags around it.</summary>
        public int KeepStart { get; set; } = start;

        public int KeepEnd { get; set; } = end;

        public FormulaExpression? Formula { get; init; }

        public bool Markdown { get; init; }

        public string? Name { get; init; }

        public bool IsBlock => Kind is TagKind.If or TagKind.Each or TagKind.Else or TagKind.EndIf or TagKind.EndEach;
    }

    private static List<Token> Tokenise(string source, List<RuleDiagnostic> problems)
    {
        var tokens = new List<Token>();
        var at = 0;
        while (at < source.Length)
        {
            var open = source.IndexOf("{{", at, StringComparison.Ordinal);
            if (open < 0)
            {
                tokens.Add(new Token(TagKind.Text, at, source.Length));
                break;
            }

            if (open > at)
            {
                tokens.Add(new Token(TagKind.Text, at, open));
            }

            var close = source.IndexOf("}}", open + 2, StringComparison.Ordinal);
            if (close < 0)
            {
                problems.Add(Syntax("A '{{' has no '}}'.", open));
                return tokens;
            }

            if (Tag(source, open, close, problems) is { } tag)
            {
                tokens.Add(tag);
            }

            at = close + 2;
        }

        return tokens;
    }

    /// <summary>The tag between <paramref name="open"/> (<c>{{</c>) and <paramref name="close"/> (<c>}}</c>).</summary>
    private static Token? Tag(string source, int open, int close, List<RuleDiagnostic> problems)
    {
        var contentStart = open + 2;
        var content = source[contentStart..close];
        var lead = content.Length - content.TrimStart().Length;
        var text = content.Trim();
        var textStart = contentStart + lead;
        var end = close + 2;
        if (text.Length == 0)
        {
            problems.Add(Syntax("An empty '{{ }}': write a formula, or a block tag.", open));
            return null;
        }

        switch (text)
        {
            case "else":
                return new Token(TagKind.Else, open, end);
            case "/if":
                return new Token(TagKind.EndIf, open, end);
            case "/each":
                return new Token(TagKind.EndEach, open, end);
        }

        if (text.StartsWith("#if", StringComparison.Ordinal) && (text.Length == 3 || char.IsWhiteSpace(text[3])))
        {
            var condition = text[3..];
            return Formula(condition, textStart + 3, open, problems, "'{{#if}}' needs a condition: {{#if formula}}.") is { } formula
                ? new Token(TagKind.If, open, end) { Formula = formula }
                : null;
        }

        if (text.StartsWith("#each", StringComparison.Ordinal) && (text.Length == 5 || char.IsWhiteSpace(text[5])))
        {
            var body = text[5..];
            var asAt = body.LastIndexOf(" as ", StringComparison.Ordinal);
            var name = asAt < 0 ? null : body[(asAt + 4)..].Trim();
            if (asAt < 0 || string.IsNullOrEmpty(name))
            {
                problems.Add(Syntax("'{{#each}}' is written {{#each formula as name}}.", open));
                return null;
            }

            if (!CheckKinds.IsItemName(name))
            {
                problems.Add(Syntax($"'{name}' can't name the items: use lower-case letters, digits or '_', starting with a letter.", textStart + 5 + asAt + 4));
                return null;
            }

            return Formula(body[..asAt], textStart + 5, open, problems, "'{{#each}}' needs a list: {{#each formula as name}}.") is { } list
                ? new Token(TagKind.Each, open, end) { Formula = list, Name = name }
                : null;
        }

        if (text[0] is '#' or '/')
        {
            problems.Add(Syntax($"'{{{{{text}}}}}' isn't a block tag: use #if, #each, else, /if or /each.", open));
            return null;
        }

        var parsed = Formula(text, textStart, open, problems, string.Empty);
        if (parsed is null)
        {
            return null;
        }

        // {{ md(formula) }} inserts Markdown; md isn't a function, so it can only be the whole tag.
        if (parsed.Root is CallNode { Name: MarkdownCall, Receiver: null } call)
        {
            if (call.Arguments.Count != 1)
            {
                problems.Add(Syntax($"md takes 1 argument, not {call.Arguments.Count}: {{{{ md(formula) }}}}.", textStart + call.Position));
                return null;
            }

            return new Token(TagKind.Insert, open, end) { Formula = parsed with { Root = call.Arguments[0] }, Markdown = true };
        }

        return new Token(TagKind.Insert, open, end) { Formula = parsed };
    }

    /// <summary>A formula written at <paramref name="offset"/>; its error positions are in the template.</summary>
    private static FormulaExpression? Formula(string text, int offset, int tag, List<RuleDiagnostic> problems, string missing)
    {
        var trimmed = text.TrimStart();
        var start = offset + (text.Length - trimmed.Length);
        trimmed = trimmed.TrimEnd();
        if (trimmed.Length == 0)
        {
            problems.Add(Syntax(missing, tag));
            return null;
        }

        var parsed = Formulas.Formula.Parse(trimmed);
        if (parsed.Expression is null)
        {
            var error = parsed.Error!;
            problems.Add(new RuleDiagnostic(error.Code, Path, error.Message, start + (error.Position ?? 0)));
            return null;
        }

        return Shift(parsed.Expression, start);
    }

    /// <summary>The expression with every node's position moved to its offset in the template.</summary>
    private static FormulaExpression Shift(FormulaExpression expression, int by) => expression with { Root = Shift(expression.Root, by) };

    private static FormulaNode Shift(FormulaNode node, int by) => node switch
    {
        LiteralNode n => n with { Position = n.Position + by },
        NameNode n => n with { Position = n.Position + by },
        MemberNode n => n with { Target = Shift(n.Target, by), Position = n.Position + by },
        IndexNode n => n with { Target = Shift(n.Target, by), Index = Shift(n.Index, by), Position = n.Position + by },
        UnaryNode n => n with { Operand = Shift(n.Operand, by), Position = n.Position + by },
        BinaryNode n => n with { Left = Shift(n.Left, by), Right = Shift(n.Right, by), Position = n.Position + by },
        ConditionalNode n => n with { Condition = Shift(n.Condition, by), Then = Shift(n.Then, by), Otherwise = Shift(n.Otherwise, by), Position = n.Position + by },
        ListNode n => n with { Items = [.. n.Items.Select(i => Shift(i, by))], Position = n.Position + by },
        MapNode n => n with { Entries = [.. n.Entries.Select(e => new KeyValuePair<string, FormulaNode>(e.Key, Shift(e.Value, by)))], Position = n.Position + by },
        CallNode n => n with { Arguments = [.. n.Arguments.Select(a => Shift(a, by))], Receiver = n.Receiver is null ? null : Shift(n.Receiver, by), Position = n.Position + by },
        MacroNode n => n with { Target = Shift(n.Target, by), Body = Shift(n.Body, by), Position = n.Position + by },
        _ => node,
    };

    /// <summary>
    /// §4.129: a block tag alone on its line (only spaces or tabs before it since the line began, and after it until the line
    /// ends) takes its line with it: the spaces before it and the spaces and line break after it. Decided on the template as
    /// written, so two block tags on consecutive lines both go.
    /// </summary>
    private static void Standalone(string source, List<Token> tokens)
    {
        var standalone = new bool[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            standalone[i] = tokens[i].IsBlock && AloneBefore(source, tokens, i) && AloneAfter(source, tokens, i);
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            if (!standalone[i])
            {
                continue;
            }

            if (i > 0 && tokens[i - 1] is { Kind: TagKind.Text } before)
            {
                var lineStart = source.LastIndexOf('\n', before.End - 1, before.End - before.Start);
                before.KeepEnd = Math.Min(before.KeepEnd, lineStart < 0 ? before.Start : lineStart + 1);
            }

            if (i + 1 < tokens.Count && tokens[i + 1] is { Kind: TagKind.Text } after)
            {
                var newline = source.IndexOf('\n', after.Start, after.End - after.Start);
                after.KeepStart = Math.Max(after.KeepStart, newline < 0 ? after.End : newline + 1);
            }
        }
    }

    private static bool AloneBefore(string source, List<Token> tokens, int i)
    {
        if (i == 0)
        {
            return true;
        }

        var before = tokens[i - 1];
        if (before.Kind != TagKind.Text)
        {
            return false;
        }

        var lineStart = source.LastIndexOf('\n', before.End - 1, before.End - before.Start);
        if (lineStart < 0 && i - 1 > 0)
        {
            return false; // another tag earlier on the same line
        }

        return IsBlank(source, lineStart < 0 ? before.Start : lineStart + 1, before.End);
    }

    private static bool AloneAfter(string source, List<Token> tokens, int i)
    {
        if (i + 1 == tokens.Count)
        {
            return true;
        }

        var after = tokens[i + 1];
        if (after.Kind != TagKind.Text)
        {
            return false;
        }

        var newline = source.IndexOf('\n', after.Start, after.End - after.Start);
        if (newline < 0 && i + 2 < tokens.Count)
        {
            return false; // another tag later on the same line
        }

        return IsBlank(source, after.Start, newline < 0 ? after.End : newline);
    }

    private static bool IsBlank(string source, int from, int to)
    {
        for (var i = from; i < to; i++)
        {
            if (source[i] is not (' ' or '\t' or '\r'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>An open block while the tree is built.</summary>
    private sealed class Frame(Token tag)
    {
        public Token Tag { get; } = tag;

        public List<TemplateNode> Then { get; } = [];

        public List<TemplateNode>? Else { get; set; }

        public List<TemplateNode> Current => Else ?? Then;
    }

    private static List<TemplateNode>? Build(List<Token> tokens, List<RuleDiagnostic> problems)
    {
        var root = new List<TemplateNode>();
        var stack = new Stack<Frame>();
        List<TemplateNode> Into() => stack.Count == 0 ? root : stack.Peek().Current;
        foreach (var token in tokens)
        {
            switch (token.Kind)
            {
                case TagKind.Text:
                    if (token.KeepEnd > token.KeepStart)
                    {
                        Into().Add(new PendingText(token.KeepStart, token.KeepEnd));
                    }

                    break;
                case TagKind.Insert:
                    Into().Add(new TemplateInsert(new RuleFormula(PathAt(token.Start), token.Formula!), token.Markdown, token.Start));
                    break;
                case TagKind.If or TagKind.Each:
                    if (stack.Count >= RenderTemplate.MaxDepth)
                    {
                        problems.Add(new RuleDiagnostic(FormulaErrorCodes.Limit, Path, $"Blocks nest at most {RenderTemplate.MaxDepth} deep.", token.Start));
                        return null;
                    }

                    stack.Push(new Frame(token));
                    break;
                case TagKind.Else:
                    if (stack.Count == 0)
                    {
                        problems.Add(Syntax("'{{else}}' is outside a block.", token.Start));
                        return null;
                    }

                    if (stack.Peek().Else is not null)
                    {
                        problems.Add(Syntax($"'{{{{#{Open(stack.Peek().Tag)}}}}}' at {stack.Peek().Tag.Start} has a second '{{{{else}}}}'.", token.Start));
                        return null;
                    }

                    stack.Peek().Else = [];
                    break;
                default:
                    var closes = token.Kind == TagKind.EndIf ? TagKind.If : TagKind.Each;
                    if (stack.Count == 0 || stack.Peek().Tag.Kind != closes)
                    {
                        problems.Add(Syntax(stack.Count == 0
                            ? $"'{{{{/{Close(closes)}}}}}' closes no block."
                            : $"'{{{{/{Close(closes)}}}}}' can't close '{{{{#{Open(stack.Peek().Tag)}}}}}' at {stack.Peek().Tag.Start}.", token.Start));
                        return null;
                    }

                    var frame = stack.Pop();
                    var tag = frame.Tag;
                    var formula = new RuleFormula(PathAt(tag.Start), tag.Formula!);
                    Into().Add(tag.Kind == TagKind.If
                        ? new TemplateIf(formula, frame.Then, frame.Else ?? [], tag.Start)
                        : new TemplateEach(formula, tag.Name!, frame.Then, frame.Else ?? [], tag.Start));
                    break;
            }
        }

        if (stack.Count > 0)
        {
            var open = stack.Peek().Tag;
            problems.Add(Syntax($"'{{{{#{Open(open)}}}}}' isn't closed: end it with '{{{{/{Close(open.Kind)}}}}}'.", open.Start));
            return null;
        }

        return root;
    }

    private static string Open(Token tag) => tag.Kind == TagKind.If ? "if" : "each";

    private static string Close(TagKind kind) => kind == TagKind.If ? "if" : "each";

    /// <summary>A text node before its source is filled in (<see cref="Fill"/>).</summary>
    private sealed record PendingText(int Start, int End) : TemplateNode;

    /// <summary>The nodes with each pending text range filled in from <paramref name="source"/>.</summary>
    private static IReadOnlyList<TemplateNode> Fill(string source, IReadOnlyList<TemplateNode> nodes) =>
    [
        .. nodes.Select(node => node switch
        {
            PendingText t => new TemplateText(source[t.Start..t.End]),
            TemplateIf i => i with { Then = Fill(source, i.Then), Else = Fill(source, i.Else) },
            TemplateEach e => e with { Body = Fill(source, e.Body), Else = Fill(source, e.Else) },
            _ => node,
        }),
    ];

    private static void CheckNames(IReadOnlyList<TemplateNode> nodes, List<string> scope, List<RuleDiagnostic> problems, Action<FormulaExpression>? saw)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case TemplateInsert insert:
                    Check(insert.Formula, scope, problems, saw);
                    break;
                case TemplateIf branch:
                    Check(branch.Condition, scope, problems, saw);
                    CheckNames(branch.Then, scope, problems, saw);
                    CheckNames(branch.Else, scope, problems, saw);
                    break;
                case TemplateEach each:
                    Check(each.List, scope, problems, saw);
                    if (scope.Contains(each.Name, StringComparer.Ordinal) || scope.Contains(each.IndexName, StringComparer.Ordinal))
                    {
                        problems.Add(Syntax($"'{each.Name}' (or '{each.IndexName}') is already an input, a 'let' name or an enclosing item.", each.Position));
                        break;
                    }

                    CheckNames(each.Body, [.. scope, each.Name, each.IndexName], problems, saw);
                    CheckNames(each.Else, scope, problems, saw);
                    break;
            }
        }
    }

    private static void Check(RuleFormula formula, List<string> scope, List<RuleDiagnostic> problems, Action<FormulaExpression>? saw)
    {
        saw?.Invoke(formula.Expression);
        foreach (var problem in Formulas.Formula.Check(formula.Expression, scope))
        {
            problems.Add(new RuleDiagnostic(problem.Code, Path, problem.Message, problem.Position));
        }
    }

    private static string PathAt(int position) => string.Create(CultureInfo.InvariantCulture, $"{Path} (at {position})");

    private static RuleDiagnostic Syntax(string message, int position) => new(FormulaErrorCodes.Syntax, Path, message, position);
}
