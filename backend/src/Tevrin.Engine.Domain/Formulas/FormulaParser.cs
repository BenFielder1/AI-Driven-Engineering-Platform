namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-510, §4.117: a recursive-descent parser for the formula language. Precedence, loosest first:
/// <c>? :</c> (right-associative), <c>||</c>, <c>&amp;&amp;</c>, the relations <c>== != &lt; &lt;= &gt; &gt;= in</c>,
/// <c>+ -</c>, <c>* / %</c>, the unary <c>! -</c>, then member access, indexing and calls. There are no statements,
/// assignments, loops or user functions: any of them is <c>FORMULA_SYNTAX</c>. A source over
/// <see cref="FormulaLimits.MaxSourceLength"/> characters, nesting deeper than <see cref="FormulaLimits.MaxNestingDepth"/>
/// or a tree taller than <see cref="FormulaLimits.MaxTreeHeight"/> is <c>FORMULA_LIMIT</c>.
/// </summary>
internal sealed class FormulaParser
{
    /// <summary>The list macros (§4.117), written <c>list.macro(variable, body)</c>.</summary>
    public static readonly IReadOnlySet<string> Macros = new HashSet<string>(StringComparer.Ordinal) { "all", "exists", "map", "filter" };

    private static readonly string[] Relations = ["==", "!=", "<", "<=", ">", ">="];

    private readonly List<Token> _tokens;

    private int _index;

    private int _depth;

    private FormulaParser(List<Token> tokens) => _tokens = tokens;

    private Token Current => _tokens[_index];

    public static FormulaExpression Parse(string source)
    {
        if (source.Length > FormulaLimits.MaxSourceLength)
        {
            throw FormulaException.Limit($"the formula is longer than {FormulaLimits.MaxSourceLength} characters", FormulaLimits.MaxSourceLength);
        }

        if (string.IsNullOrWhiteSpace(source))
        {
            throw FormulaException.Syntax("the formula is empty", 0);
        }

        var parser = new FormulaParser(FormulaLexer.Tokenize(source));
        var root = parser.ParseExpression();
        if (parser.Current.Kind != TokenKind.End)
        {
            throw FormulaException.Syntax($"unexpected {parser.Current.Describe()}; a formula is one expression", parser.Current.Position);
        }

        if (Height(root) > FormulaLimits.MaxTreeHeight)
        {
            throw FormulaException.Limit($"the formula is more than {FormulaLimits.MaxTreeHeight} operations deep", root.Position);
        }

        return new FormulaExpression(source, root);
    }

    private static int Height(FormulaNode node) => node switch
    {
        MemberNode m => 1 + Height(m.Target),
        IndexNode i => 1 + Math.Max(Height(i.Target), Height(i.Index)),
        UnaryNode u => 1 + Height(u.Operand),
        BinaryNode b => 1 + Math.Max(Height(b.Left), Height(b.Right)),
        ConditionalNode c => 1 + Math.Max(Height(c.Condition), Math.Max(Height(c.Then), Height(c.Otherwise))),
        ListNode l => 1 + l.Items.Select(Height).DefaultIfEmpty(0).Max(),
        MapNode m => 1 + m.Entries.Select(e => Height(e.Value)).DefaultIfEmpty(0).Max(),
        CallNode c => 1 + Math.Max(c.Receiver is null ? 0 : Height(c.Receiver), c.Arguments.Select(Height).DefaultIfEmpty(0).Max()),
        MacroNode m => 1 + Math.Max(Height(m.Target), Height(m.Body)),
        _ => 1,
    };

    private FormulaNode ParseExpression()
    {
        Enter(Current.Position);
        try
        {
            var condition = ParseOr();
            if (!Current.Is("?"))
            {
                return condition;
            }

            var position = Advance().Position;
            var then = ParseExpression();
            Expect(":", "after the '?' branch of a conditional");
            var otherwise = ParseExpression();
            return new ConditionalNode(condition, then, otherwise, position);
        }
        finally
        {
            _depth--;
        }
    }

    private FormulaNode ParseOr()
    {
        var left = ParseAnd();
        while (Current.Is("||"))
        {
            var op = Advance();
            left = new BinaryNode(op.Text, left, ParseAnd(), op.Position);
        }

        return left;
    }

    private FormulaNode ParseAnd()
    {
        var left = ParseRelation();
        while (Current.Is("&&"))
        {
            var op = Advance();
            left = new BinaryNode(op.Text, left, ParseRelation(), op.Position);
        }

        return left;
    }

    private FormulaNode ParseRelation()
    {
        var left = ParseAdditive();
        while ((Current.Kind == TokenKind.Symbol && Relations.Contains(Current.Text, StringComparer.Ordinal)) || IsKeyword(Current, "in"))
        {
            var op = Advance();
            left = new BinaryNode(op.Text, left, ParseAdditive(), op.Position);
        }

        return left;
    }

    private FormulaNode ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (Current.Is("+") || Current.Is("-"))
        {
            var op = Advance();
            left = new BinaryNode(op.Text, left, ParseMultiplicative(), op.Position);
        }

        return left;
    }

    private FormulaNode ParseMultiplicative()
    {
        var left = ParseUnary();
        while (Current.Is("*") || Current.Is("/") || Current.Is("%"))
        {
            var op = Advance();
            left = new BinaryNode(op.Text, left, ParseUnary(), op.Position);
        }

        return left;
    }

    private FormulaNode ParseUnary()
    {
        if (!Current.Is("!") && !Current.Is("-"))
        {
            return ParsePostfix();
        }

        var op = Advance();
        Enter(op.Position);
        try
        {
            return new UnaryNode(op.Text, ParseUnary(), op.Position);
        }
        finally
        {
            _depth--;
        }
    }

    private FormulaNode ParsePostfix()
    {
        var node = ParsePrimary();
        while (true)
        {
            if (Current.Is("."))
            {
                Advance();
                var name = Current;
                if (name.Kind != TokenKind.Identifier)
                {
                    throw FormulaException.Syntax($"expected a field name after '.', found {name.Describe()}", name.Position);
                }

                Advance();
                node = Current.Is("(") ? ParseMethod(node, name) : new MemberNode(node, name.Text, name.Position);
            }
            else if (Current.Is("["))
            {
                var open = Advance();
                var index = ParseExpression();
                Expect("]", "to close the index");
                node = new IndexNode(node, index, open.Position);
            }
            else
            {
                return node;
            }
        }
    }

    private FormulaNode ParseMethod(FormulaNode target, Token name)
    {
        var arguments = ParseArguments();
        if (!Macros.Contains(name.Text))
        {
            return new CallNode(name.Text, arguments, target, name.Position);
        }

        if (arguments.Count != 2 || arguments[0] is not NameNode variable)
        {
            throw FormulaException.Syntax(
                $"'{name.Text}' takes a variable name and an expression, as in list.{name.Text}(x, x > 0)", name.Position);
        }

        return new MacroNode(target, name.Text, variable.Name, arguments[1], name.Position);
    }

    private List<FormulaNode> ParseArguments()
    {
        Expect("(", "to start the arguments");
        var arguments = new List<FormulaNode>();
        if (Current.Is(")"))
        {
            Advance();
            return arguments;
        }

        while (true)
        {
            arguments.Add(ParseExpression());
            if (Current.Is(","))
            {
                Advance();
                continue;
            }

            Expect(")", "to close the arguments");
            return arguments;
        }
    }

    private FormulaNode ParsePrimary()
    {
        var token = Current;
        switch (token.Kind)
        {
            case TokenKind.Number or TokenKind.String:
                Advance();
                return new LiteralNode(token.Value!, token.Position);
            case TokenKind.Identifier:
                Advance();
                return token.Text switch
                {
                    "true" => new LiteralNode(FormulaValue.True, token.Position),
                    "false" => new LiteralNode(FormulaValue.False, token.Position),
                    "null" => new LiteralNode(FormulaValue.Null, token.Position),
                    "in" => throw FormulaException.Syntax("'in' needs a value before it", token.Position),
                    _ when Current.Is("(") => new CallNode(token.Text, ParseArguments(), null, token.Position),
                    _ => new NameNode(token.Text, token.Position),
                };
            case TokenKind.Symbol when token.Is("("):
                {
                    Advance();
                    var inner = ParseExpression();
                    Expect(")", "to close the bracket");
                    return inner;
                }

            case TokenKind.Symbol when token.Is("["):
                return ParseList();
            case TokenKind.Symbol when token.Is("{"):
                return ParseMap();
            default:
                throw FormulaException.Syntax($"unexpected {token.Describe()}", token.Position);
        }
    }

    private ListNode ParseList()
    {
        var open = Advance();
        var items = new List<FormulaNode>();
        while (!Current.Is("]"))
        {
            items.Add(ParseExpression());
            if (!Current.Is(","))
            {
                break;
            }

            Advance();
        }

        Expect("]", "to close the list");
        return new ListNode(items, open.Position);
    }

    private MapNode ParseMap()
    {
        var open = Advance();
        var entries = new List<KeyValuePair<string, FormulaNode>>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        while (!Current.Is("}"))
        {
            var key = Current;
            if (key.Kind != TokenKind.String)
            {
                throw FormulaException.Syntax($"a map key must be a string in quotes, found {key.Describe()}", key.Position);
            }

            if (!keys.Add(key.Text))
            {
                throw FormulaException.Syntax($"the map key \"{key.Text}\" is repeated", key.Position);
            }

            Advance();
            Expect(":", "after a map key");
            entries.Add(new KeyValuePair<string, FormulaNode>(key.Text, ParseExpression()));
            if (!Current.Is(","))
            {
                break;
            }

            Advance();
        }

        Expect("}", "to close the map");
        return new MapNode(entries, open.Position);
    }

    private void Enter(int position)
    {
        if (++_depth > FormulaLimits.MaxNestingDepth)
        {
            throw FormulaException.Limit($"the formula is nested more than {FormulaLimits.MaxNestingDepth} levels deep", position);
        }
    }

    private Token Advance() => _tokens[_index++];

    private void Expect(string symbol, string context)
    {
        if (!Current.Is(symbol))
        {
            throw FormulaException.Syntax($"expected '{symbol}' {context}, found {Current.Describe()}", Current.Position);
        }

        Advance();
    }

    private static bool IsKeyword(Token token, string keyword) =>
        token.Kind == TokenKind.Identifier && string.Equals(token.Text, keyword, StringComparison.Ordinal);
}
