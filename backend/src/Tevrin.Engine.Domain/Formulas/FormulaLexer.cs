using System.Globalization;
using System.Text;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-510, §4.117: splits a formula into tokens: numbers (<c>12</c>, <c>0.5</c>, read as decimals), strings in double or
/// single quotes (escapes <c>\" \' \\ \/ \n \r \t \uXXXX</c>), names, and the symbols
/// <c>+ - * / % == != &lt; &lt;= &gt; &gt;= &amp;&amp; || ! ? : . , ( ) [ ] { }</c>. Anything else is <c>FORMULA_SYNTAX</c>.
/// </summary>
internal static class FormulaLexer
{
    private static readonly string[] TwoCharSymbols = ["==", "!=", "<=", ">=", "&&", "||"];

    private const string OneCharSymbols = "+-*/%<>!?:.,()[]{}";

    public static List<Token> Tokenize(string source)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < source.Length)
        {
            var c = source[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (char.IsAsciiDigit(c))
            {
                tokens.Add(ReadNumber(source, ref i));
            }
            else if (c is '"' or '\'')
            {
                tokens.Add(ReadString(source, ref i));
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                while (i < source.Length && (char.IsAsciiLetterOrDigit(source[i]) || source[i] == '_'))
                {
                    i++;
                }

                tokens.Add(new Token(TokenKind.Identifier, source[start..i], start));
            }
            else
            {
                tokens.Add(ReadSymbol(source, ref i));
            }
        }

        tokens.Add(new Token(TokenKind.End, string.Empty, source.Length));
        return tokens;
    }

    private static Token ReadSymbol(string source, ref int i)
    {
        if (i + 1 < source.Length)
        {
            var pair = source.Substring(i, 2);
            if (TwoCharSymbols.Contains(pair, StringComparer.Ordinal))
            {
                i += 2;
                return new Token(TokenKind.Symbol, pair, i - 2);
            }
        }

        var c = source[i];
        if (!OneCharSymbols.Contains(c, StringComparison.Ordinal))
        {
            var hint = c switch
            {
                '=' => " (use == to compare; there is no assignment)",
                '&' => " (use &&)",
                '|' => " (use ||)",
                ';' => " (a formula is one expression)",
                _ => string.Empty,
            };
            throw FormulaException.Syntax($"unexpected character '{c}'{hint}", i);
        }

        i++;
        return new Token(TokenKind.Symbol, c.ToString(), i - 1);
    }

    private static Token ReadNumber(string source, ref int i)
    {
        var start = i;
        while (i < source.Length && char.IsAsciiDigit(source[i]))
        {
            i++;
        }

        if (i + 1 < source.Length && source[i] == '.' && char.IsAsciiDigit(source[i + 1]))
        {
            i++;
            while (i < source.Length && char.IsAsciiDigit(source[i]))
            {
                i++;
            }
        }

        if (i < source.Length && (char.IsAsciiLetter(source[i]) || source[i] == '_'))
        {
            throw FormulaException.Syntax($"unexpected '{source[i]}' after a number", i);
        }

        var text = source[start..i];
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            throw FormulaException.Syntax($"the number {text} is too large", start);
        }

        return new Token(TokenKind.Number, text, start, FormulaValue.FromNumber(value));
    }

    private static Token ReadString(string source, ref int i)
    {
        var start = i;
        var quote = source[i++];
        var builder = new StringBuilder();
        while (true)
        {
            if (i >= source.Length)
            {
                throw FormulaException.Syntax("a string isn't closed", start);
            }

            var c = source[i++];
            if (c == quote)
            {
                break;
            }

            if (c != '\\')
            {
                builder.Append(c);
                continue;
            }

            if (i >= source.Length)
            {
                throw FormulaException.Syntax("a string isn't closed", start);
            }

            var escape = source[i++];
            switch (escape)
            {
                case '"' or '\'' or '\\' or '/':
                    builder.Append(escape);
                    break;
                case 'n':
                    builder.Append('\n');
                    break;
                case 'r':
                    builder.Append('\r');
                    break;
                case 't':
                    builder.Append('\t');
                    break;
                case 'u' when i + 4 <= source.Length
                    && int.TryParse(source.AsSpan(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code):
                    builder.Append((char)code);
                    i += 4;
                    break;
                default:
                    throw FormulaException.Syntax($"unknown escape '\\{escape}' in a string", i - 2);
            }
        }

        var text = builder.ToString();
        return new Token(TokenKind.String, text, start, FormulaValue.FromText(text));
    }
}
