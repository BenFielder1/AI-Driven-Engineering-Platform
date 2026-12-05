namespace Tevrin.Engine.Domain.Formulas;

/// <summary>A node of a parsed formula (§4.117), with the zero-based offset of the source it came from.</summary>
public abstract record FormulaNode(int Position);

/// <summary>A literal: a number, string, boolean or <c>null</c>.</summary>
public sealed record LiteralNode(FormulaValue Value, int Position) : FormulaNode(Position);

/// <summary>A name: an input, or a macro's variable.</summary>
public sealed record NameNode(string Name, int Position) : FormulaNode(Position);

/// <summary><c>target.field</c>.</summary>
public sealed record MemberNode(FormulaNode Target, string Field, int Position) : FormulaNode(Position);

/// <summary><c>target[index]</c>.</summary>
public sealed record IndexNode(FormulaNode Target, FormulaNode Index, int Position) : FormulaNode(Position);

/// <summary><c>!x</c> or <c>-x</c>.</summary>
public sealed record UnaryNode(string Operator, FormulaNode Operand, int Position) : FormulaNode(Position);

/// <summary><c>a op b</c>: <c>+ - * / % == != &lt; &lt;= &gt; &gt;= &amp;&amp; || in</c>.</summary>
public sealed record BinaryNode(string Operator, FormulaNode Left, FormulaNode Right, int Position) : FormulaNode(Position);

/// <summary><c>condition ? then : otherwise</c>.</summary>
public sealed record ConditionalNode(FormulaNode Condition, FormulaNode Then, FormulaNode Otherwise, int Position) : FormulaNode(Position);

/// <summary>A list literal <c>[a, b]</c>.</summary>
public sealed record ListNode(IReadOnlyList<FormulaNode> Items, int Position) : FormulaNode(Position);

/// <summary>A map literal <c>{ "k": v }</c>.</summary>
public sealed record MapNode(IReadOnlyList<KeyValuePair<string, FormulaNode>> Entries, int Position) : FormulaNode(Position);

/// <summary>A function call <c>f(x, y)</c>; <see cref="Receiver"/> is set for the method form <c>x.f(y)</c>, which only the
/// macros have, so the checker reports any other as an unknown name.</summary>
public sealed record CallNode(string Name, IReadOnlyList<FormulaNode> Arguments, FormulaNode? Receiver, int Position) : FormulaNode(Position);

/// <summary>A list macro: <c>list.all(x, cond)</c>, <c>list.exists(x, cond)</c>, <c>list.map(x, expr)</c> or
/// <c>list.filter(x, cond)</c>.</summary>
public sealed record MacroNode(FormulaNode Target, string Macro, string Variable, FormulaNode Body, int Position) : FormulaNode(Position);

/// <summary>A parsed formula: its source and syntax tree. Parse with <see cref="Formula.Parse"/>.</summary>
public sealed record FormulaExpression(string Source, FormulaNode Root);

internal enum TokenKind
{
    Number,
    String,
    Identifier,
    Symbol,
    End,
}

internal readonly record struct Token(TokenKind Kind, string Text, int Position, FormulaValue? Value = null)
{
    public bool Is(string symbol) => Kind == TokenKind.Symbol && string.Equals(Text, symbol, StringComparison.Ordinal);

    public string Describe() => Kind switch
    {
        TokenKind.End => "the end of the formula",
        TokenKind.String => "a string",
        TokenKind.Number => "the number " + Text,
        _ => "'" + Text + "'",
    };
}
