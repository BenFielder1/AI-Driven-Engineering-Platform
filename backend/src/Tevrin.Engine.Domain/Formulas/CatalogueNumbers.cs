using static Tevrin.Engine.Domain.Formulas.Def;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>
/// FR-511, §4.118 "Numbers". Arithmetic is decimal; rounding is half away from zero, as every pack rounds today. <c>sqrt</c>,
/// <c>ln</c> and <c>stdev</c> compute in double precision, as the markets pack does, and return a decimal.
/// </summary>
internal static class CatalogueNumbers
{
    private const string G = FormulaCatalogue.NumbersGroup;

    public static IEnumerable<FormulaFunction> Functions() =>
    [
        F(G, "round", "round(x, places)", [P("x", "number", "The number."), P("places", "number", "Decimal places, 0 to 28 (0 when left out).", optional: true)],
            "number", "Rounds half away from zero (2.5 → 3, −2.5 → −3).", ("round(0.125, 2)", "0.13"),
            c => Num(decimal.Round(c.Number(0), Places(c), MidpointRounding.AwayFromZero))),
        F(G, "fixed", "fixed(x, places)", [P("x", "number", "The number."), P("places", "number", "Decimal places, 0 to 28.")],
            "number", "Rounds as round does and keeps exactly that many places, so the JSON keeps trailing zeros.", ("fixed(0.25, 3)", "0.250"),
            Fixed),
        F(G, "abs", "abs(x)", [P("x", "number", "The number.")], "number", "The absolute value.", ("abs(-2.5)", "2.5"),
            c => Num(Math.Abs(c.Number(0)))),
        F(G, "floor", "floor(x)", [P("x", "number", "The number.")], "number", "The largest whole number not above x.", ("floor(-1.5)", "-2"),
            c => Num(decimal.Floor(c.Number(0)))),
        F(G, "ceil", "ceil(x)", [P("x", "number", "The number.")], "number", "The smallest whole number not below x.", ("ceil(1.2)", "2"),
            c => Num(decimal.Ceiling(c.Number(0)))),
        F(G, "min", "min(list)", [P("list", "list", "A list of numbers.")], "number or null", "The smallest number; null for an empty list.",
            ("min([0.40, 0.55, 0.70])", "0.40"), c => c.Numbers(0) is { Count: > 0 } xs ? Num(xs.Min()) : FormulaValue.Null),
        F(G, "max", "max(list)", [P("list", "list", "A list of numbers.")], "number or null", "The largest number; null for an empty list.",
            ("max([0.40, 0.55, 0.70])", "0.70"), c => c.Numbers(0) is { Count: > 0 } xs ? Num(xs.Max()) : FormulaValue.Null),
        F(G, "sum", "sum(list)", [P("list", "list", "A list of numbers.")], "number", "The total; 0 for an empty list.",
            ("sum([1, 2.5, 3])", "6.5"), c => Num(c.Numbers(0).Sum())),
        F(G, "mean", "mean(list)", [P("list", "list", "A list of numbers.")], "number or null", "The arithmetic mean; null for an empty list.",
            ("mean([0.40, 0.55, 0.70])", "0.55"), c => c.Numbers(0) is { Count: > 0 } xs ? Num(xs.Sum() / xs.Count) : FormulaValue.Null),
        F(G, "stdev", "stdev(list)", [P("list", "list", "A list of numbers.")], "number or null",
            "The sample standard deviation (n − 1), in double precision; null with fewer than 2 numbers.", ("stdev([1, 2, 3])", "1"),
            Stdev),
        F(G, "sqrt", "sqrt(x)", [P("x", "number", "A number, 0 or more.")], "number", "The square root, in double precision.", ("sqrt(16)", "4"),
            c => c.Number(0) is var x && x >= 0 ? FromDouble(c, Math.Sqrt((double)x)) : throw c.Fail("the number must be 0 or more")),
        F(G, "ln", "ln(x)", [P("x", "number", "A number above 0.")], "number", "The natural logarithm, in double precision.", ("ln(1)", "0"),
            c => c.Number(0) is var x && x > 0 ? FromDouble(c, Math.Log((double)x)) : throw c.Fail("the number must be above 0")),
    ];

    private static FormulaValue Num(decimal value) => FormulaValue.FromNumber(value);

    private static int Places(FunctionCall c) => c.Has(1) ? c.Integer(1, 0, 28) : 0;

    /// <summary>The forecasting desk's rounding: rounded half away from zero, then given exactly <c>places</c> decimals
    /// (0.16 to 3 places is 0.160).</summary>
    private static FormulaValue Fixed(FunctionCall c)
    {
        var places = Places(c);
        var rounded = decimal.Round(c.Number(0), places, MidpointRounding.AwayFromZero);
        return Num(rounded + new decimal(0, 0, 0, false, (byte)places));
    }

    private static FormulaValue Stdev(FunctionCall c)
    {
        var values = c.Numbers(0).Select(v => (double)v).ToList();
        if (values.Count < 2)
        {
            return FormulaValue.Null;
        }

        var mean = values.Average();
        var variance = values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1);
        return FromDouble(c, Math.Sqrt(variance));
    }

    private static FormulaValue FromDouble(FunctionCall c, double value) =>
        double.IsFinite(value) && Math.Abs(value) < (double)decimal.MaxValue
            ? Num((decimal)value)
            : throw c.Fail("the result is out of range");
}
