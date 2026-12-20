using System.Globalization;
using static Tevrin.Engine.Domain.Formulas.Def;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-511, §4.118 "Dates" and "JSON". There is no date type: dates are ISO 8601 strings, either a date
/// (<c>2026-03-01</c>, midnight UTC) or a date-time with an offset (<c>2026-03-01T09:30:00+01:00</c>; one without an offset is
/// UTC). A <c>null</c> or unreadable date gives <c>null</c>. Nothing reads the clock: <c>now</c> is an input the engine
/// supplies, so evaluation stays deterministic.
/// </summary>
internal static class CatalogueDates
{
    private const string G = FormulaCatalogue.DatesGroup;

    private const string DateFormat = "yyyy-MM-dd";

    private const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz";

    public static IEnumerable<FormulaFunction> Functions() =>
    [
        F(G, "date", "date(text)", [Date("text")], "string or null",
            "The calendar date (yyyy-MM-dd) of a date or date-time, in its own offset.", ("date(\"2026-03-01T23:30:00-05:00\")", "\"2026-03-01\""),
            c => Read(c, 0) is { } d ? Str(d.Value.ToString(DateFormat, CultureInfo.InvariantCulture)) : FormulaValue.Null),
        F(G, "days_between", "days_between(a, b)", [Date("a"), Date("b")], "number or null",
            "Whole days from a to b (negative when b is earlier), counting down to a whole day.", ("days_between(\"2026-03-01\", \"2026-03-22\")", "21"),
            c => Between(c, TimeSpan.TicksPerDay)),
        F(G, "hours_between", "hours_between(a, b)", [Date("a"), Date("b")], "number or null",
            "Whole hours from a to b (negative when b is earlier), counting down to a whole hour.",
            ("hours_between(\"2026-03-01T08:00:00Z\", \"2026-03-01T20:30:00Z\")", "12"), c => Between(c, TimeSpan.TicksPerHour)),
        F(G, "add_days", "add_days(date, n)", [Date("date"), P("n", "number", "Whole days to add (negative to subtract).")], "string or null",
            "The date n days later, written as it came: a date as yyyy-MM-dd, a date-time with its offset.",
            ("add_days(\"2026-02-27\", 2)", "\"2026-03-01\""), AddDays),
        F(G, "week_start", "week_start(date)", [Date("date")], "string or null",
            "The Monday of the date's week (yyyy-MM-dd); a date-time counts by its calendar date in its own offset (1.1.0 §4.130).",
            ("week_start(\"2026-12-16\")", "\"2026-12-14\""), WeekStart),
        F(FormulaCatalogue.JsonGroup, "parse_json", "parse_json(text)", [P("text", "string", "JSON text.")], "any",
            "The value of a JSON text (numbers as decimals); null when it doesn't parse.", ("parse_json(\"[\\\"Yes\\\",\\\"No\\\"]\")", "[\"Yes\",\"No\"]"),
            ParseJson),
        F(FormulaCatalogue.JsonGroup, "to_text", "to_text(value)", [P("value", "any", "Any value.")], "string",
            "A string as it is; anything else as compact JSON.", ("to_text({ \"a\": [1, 2.50] })", "\"{\\\"a\\\":[1,2.50]}\""),
            ToText),
    ];

    /// <summary>FR-521: written through a capped writer, so a huge value stops at the string limit.</summary>
    private static FormulaValue ToText(FunctionCall c)
    {
        if (c[0] is FormulaString text)
        {
            return text;
        }

        var bytes = c[0].ToJsonBytes(FormulaLimits.MaxStringLength * 3)
            ?? throw FormulaException.Limit($"to_text: the text is longer than {FormulaLimits.MaxStringLength} characters", c.Position);
        return Str(System.Text.Encoding.UTF8.GetString(bytes));
    }

    private static FormulaParameterInfo Date(string name) => P(name, "string", "An ISO 8601 date or date-time.");

    private static FormulaValue Str(string value) => FormulaValue.FromText(value);

    private static FormulaValue Between(FunctionCall c, long unit) =>
        Read(c, 0) is { } a && Read(c, 1) is { } b
            ? FormulaValue.FromNumber((b.Value - a.Value).Ticks / unit)
            : FormulaValue.Null;

    private static FormulaValue AddDays(FunctionCall c)
    {
        var days = c.Integer(1, -1_000_000, 1_000_000);
        if (Read(c, 0) is not { } date)
        {
            return FormulaValue.Null;
        }

        try
        {
            var moved = date.Value.AddDays(days);
            return Str(moved.ToString(date.DateOnly ? DateFormat : DateTimeFormat, CultureInfo.InvariantCulture));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw c.Fail("the date is out of range");
        }
    }

    /// <summary>FR-619: the Monday on or before the date's calendar date (weeks start on Monday, ISO 8601).</summary>
    private static FormulaValue WeekStart(FunctionCall c)
    {
        if (Read(c, 0) is not { } date)
        {
            return FormulaValue.Null;
        }

        var day = DateOnly.FromDateTime(date.Value.DateTime);
        var back = ((int)day.DayOfWeek + 6) % 7; // Monday 0 … Sunday 6
        try
        {
            return Str(day.AddDays(-back).ToString(DateFormat, CultureInfo.InvariantCulture));
        }
        catch (ArgumentOutOfRangeException)
        {
            throw c.Fail("the date is out of range");
        }
    }

    private static FormulaValue ParseJson(FunctionCall c)
    {
        var text = c.Text(0);
        if (text.Length == 0)
        {
            return FormulaValue.Null;
        }

        try
        {
            return FormulaValue.FromJson(text);
        }
        catch (FormatException)
        {
            return FormulaValue.Null;
        }
    }

    /// <summary>The argument as a date: <c>null</c> when it's null or isn't an ISO 8601 date or date-time.</summary>
    private static (DateTimeOffset Value, bool DateOnly)? Read(FunctionCall c, int index)
    {
        var text = c.Text(index).Trim();
        if (DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return (new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), true);
        }

        if (text.Length > 10
            && text[10] is 'T' or 't' or ' '
            && DateOnly.TryParseExact(text[..10], DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
        {
            return (instant, false);
        }

        return null;
    }
}
