using System.Globalization;
using System.Text;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// §4.119: a check's message. <c>{name}</c> inserts a formula's value: any formula over the rule's inputs, the check's item
/// variable and the kind's own values (<c>{path}</c>, the item's document path; <c>{id}</c>, <c>{value}</c>,
/// <c>{count}</c>, …, <see cref="CheckKinds"/>). <c>{{</c> and <c>}}</c> write a literal brace. A value is written as
/// text: a string as itself, a number without trailing zeros, <c>null</c> as nothing, a list or map as JSON.
/// </summary>
public sealed record MessageTemplate(string Source, IReadOnlyList<MessagePart> Parts)
{
    /// <summary>The longest message template, in characters.</summary>
    public const int MaxLength = 500;

    /// <summary>A template of plain text only.</summary>
    public static MessageTemplate Text(string text) => new(text, [new MessagePart(text, null)]);

    /// <summary>The template of <paramref name="source"/>, or the first problem with it (a formula error's position is in
    /// the template).</summary>
    public static (MessageTemplate? Template, FormulaError? Error) Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > MaxLength)
        {
            return (null, new FormulaError(FormulaErrorCodes.Limit, $"the message is longer than {MaxLength} characters"));
        }

        var parts = new List<MessagePart>();
        var text = new StringBuilder();
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if ((c == '{' || c == '}') && i + 1 < source.Length && source[i + 1] == c)
            {
                text.Append(c);
                i++;
                continue;
            }

            if (c == '}')
            {
                return (null, new FormulaError(FormulaErrorCodes.Syntax, "a '}' has no '{'; write '}}' for a brace", i));
            }

            if (c != '{')
            {
                text.Append(c);
                continue;
            }

            var end = source.IndexOf('}', i + 1);
            if (end < 0)
            {
                return (null, new FormulaError(FormulaErrorCodes.Syntax, "a '{' has no '}'; write '{{' for a brace", i));
            }

            var parsed = Formula.Parse(source[(i + 1)..end]);
            if (parsed.Expression is null)
            {
                var error = parsed.Error!;
                return (null, error with { Position = i + 1 + (error.Position ?? 0) });
            }

            if (text.Length > 0)
            {
                parts.Add(new MessagePart(text.ToString(), null));
                text.Clear();
            }

            parts.Add(new MessagePart(null, new MessageFormula(parsed.Expression, i + 1)));
            i = end;
        }

        if (text.Length > 0)
        {
            parts.Add(new MessagePart(text.ToString(), null));
        }

        return (new MessageTemplate(source, parts), null);
    }

    /// <summary>The formulas the template inserts, in order.</summary>
    public IEnumerable<MessageFormula> Formulas => Parts.Select(p => p.Formula).OfType<MessageFormula>();

    /// <summary>A value as message text.</summary>
    public static string Write(FormulaValue? value) => value switch
    {
        null or FormulaNull => string.Empty,
        FormulaString s => s.Value,
        FormulaNumber n => Number(n.Value),
        FormulaBoolean b => b.Value ? "true" : "false",
        _ => value.ToJsonString(),
    };

    /// <summary>A number without trailing zeros (<c>12.50</c> → <c>12.5</c>).</summary>
    public static string Number(decimal value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        return text.Contains('.', StringComparison.Ordinal) ? text.TrimEnd('0').TrimEnd('.') : text;
    }
}

/// <summary>A run of plain <see cref="Text"/>, or a <see cref="Formula"/> to insert.</summary>
public sealed record MessagePart(string? Text, MessageFormula? Formula);

/// <summary>A <c>{…}</c> formula of a message, with the offset of its source in the template.</summary>
public sealed record MessageFormula(FormulaExpression Expression, int Offset);
