using System.Globalization;
using System.Text;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>§4.119: document paths for <c>{path}</c>, and which formulas read a check's item.</summary>
internal static class RulePaths
{
    /// <summary>
    /// The document path of the list <paramref name="list"/> reads when it is a plain path from an input
    /// (<c>script.lines</c> → <c>lines</c>, <c>cv.experience[0].bullets</c> → <c>experience[0].bullets</c>, <c>script</c>
    /// → empty), or <c>null</c> when it is anything else (an item's path is then <c>[i]</c>).
    /// </summary>
    public static string? DocumentPath(FormulaExpression? list, IReadOnlyList<string> inputs)
    {
        var segments = new List<string>();
        var node = list?.Root;
        while (true)
        {
            switch (node)
            {
                case MemberNode m:
                    segments.Add("." + m.Field);
                    node = m.Target;
                    continue;
                case IndexNode { Index: LiteralNode { Value: FormulaNumber n } } i when n.Value >= 0 && n.Value == decimal.Truncate(n.Value):
                    segments.Add(string.Create(CultureInfo.InvariantCulture, $"[{n.Value:0}]"));
                    node = i.Target;
                    continue;
                case IndexNode { Index: LiteralNode { Value: FormulaString s } } i:
                    segments.Add("." + s.Value);
                    node = i.Target;
                    continue;
                case NameNode name when inputs.Contains(name.Name, StringComparer.Ordinal):
                    segments.Reverse();
                    return string.Concat(segments).TrimStart('.');
                default:
                    return null;
            }
        }
    }

    /// <summary>The path of item <paramref name="index"/> of a list at <paramref name="listPath"/> (<c>lines[1]</c>).</summary>
    public static string Item(string? listPath, int index) =>
        new StringBuilder(listPath ?? string.Empty).Append('[').Append(index.ToString(CultureInfo.InvariantCulture)).Append(']').ToString();

    /// <summary>Whether <paramref name="node"/> reads the name <paramref name="name"/> anywhere (conservatively, even where a
    /// macro variable of the same name hides it).</summary>
    public static bool Reads(FormulaNode node, string name) => node switch
    {
        NameNode n => string.Equals(n.Name, name, StringComparison.Ordinal),
        LiteralNode => false,
        MemberNode m => Reads(m.Target, name),
        IndexNode i => Reads(i.Target, name) || Reads(i.Index, name),
        UnaryNode u => Reads(u.Operand, name),
        BinaryNode b => Reads(b.Left, name) || Reads(b.Right, name),
        ConditionalNode c => Reads(c.Condition, name) || Reads(c.Then, name) || Reads(c.Otherwise, name),
        ListNode l => l.Items.Any(item => Reads(item, name)),
        MapNode m => m.Entries.Any(e => Reads(e.Value, name)),
        CallNode c => c.Arguments.Any(a => Reads(a, name)) || (c.Receiver is { } r && Reads(r, name)),
        MacroNode m => Reads(m.Target, name) || Reads(m.Body, name),
        _ => true,
    };
}
