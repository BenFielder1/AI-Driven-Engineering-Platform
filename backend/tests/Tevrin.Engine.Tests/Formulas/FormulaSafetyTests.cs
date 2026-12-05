using System.Diagnostics;
using Tevrin.Engine.Domain.Formulas;
using static Tevrin.Engine.Tests.Formulas.FormulaTestHelpers;

namespace Tevrin.Engine.Tests.Formulas;

/// <summary>FR-521, §4.117 limits (1.0.0 M93): a formula is bounded and cancellable, and its errors are results, never
/// unhandled exceptions.</summary>
public sealed class FormulaSafetyTests
{
    /// <summary>The work and step limits make these deterministic; the clock only catches a runaway (minutes), so it is loose enough for a busy CI runner.</summary>
    private static readonly TimeSpan RunawayBound = TimeSpan.FromSeconds(30);

    private static (string, string) Text(string name, string value) => (name, "\"" + value + "\"");

    [Fact]
    public void FR521_a_catastrophic_pattern_on_a_long_run_of_a_returns_within_the_timeout_or_reports_FORMULA_LIMIT()
    {
        var text = new string('a', 50_000) + "!";
        var watch = Stopwatch.StartNew();
        var result = Eval("""matches(text, "(a+)+$")""", Text("text", text));
        watch.Stop();

        Assert.True(watch.Elapsed < RunawayBound, $"matches took {watch.Elapsed}");
        if (result.IsSuccess)
        {
            Assert.Equal(FormulaValue.False, result.Value);
        }
        else
        {
            Assert.Equal(FormulaErrorCodes.Limit, result.Error!.Code);
        }
    }

    [Fact]
    public void FR521_matches_in_a_macro_compiles_the_pattern_once_and_stays_bounded()
    {
        var watch = Stopwatch.StartNew();
        Assert.Equal("false", Json("""range(1000).exists(i, matches(text, "(a+)+$"))""", Text("text", new string('a', 2_000) + "!")));
        Assert.True(watch.Elapsed < RunawayBound, $"took {watch.Elapsed}");
    }

    [Fact]
    public void FR521_a_pattern_over_500_characters_is_FORMULA_LIMIT()
    {
        Assert.Equal("true", Json("matches(\"a\", p)", Text("p", new string('x', 498) + "|a")));
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("matches(\"a\", p)", Text("p", new string('a', 501))));
    }

    [Fact]
    public void FR521_a_source_over_2000_characters_is_FORMULA_LIMIT()
    {
        var source = "1" + new string(' ', 1_999);
        Assert.True(Formula.Parse(source).IsValid);
        var error = Formula.Parse(source + " ").Error;
        Assert.Equal((FormulaErrorCodes.Limit, 2_000), (error?.Code, error?.Position));
    }

    [Fact]
    public void FR521_nesting_deeper_than_32_is_FORMULA_LIMIT()
    {
        // The formula itself is level 1, and each bracket one more.
        Assert.True(Formula.Parse(new string('(', 31) + "1" + new string(')', 31)).IsValid);
        var error = Formula.Parse(new string('(', 32) + "1" + new string(')', 32)).Error;
        Assert.Equal(FormulaErrorCodes.Limit, error?.Code);
        Assert.Equal(FormulaErrorCodes.Limit, Formula.Parse(new string('!', 40) + "true").Error?.Code);
        Assert.Equal(FormulaErrorCodes.Limit, Formula.Parse(string.Concat(Enumerable.Repeat("[", 40)) + string.Concat(Enumerable.Repeat("]", 40))).Error?.Code);
    }

    [Fact]
    public void FR521_a_very_long_operator_chain_is_FORMULA_LIMIT_not_a_stack_overflow()
    {
        Assert.True(Formula.Parse("1" + string.Concat(Enumerable.Repeat(" + 1", 200))).IsValid);
        Assert.Equal("201", Json("1" + string.Concat(Enumerable.Repeat(" + 1", 200))));
        Assert.Equal(FormulaErrorCodes.Limit, Formula.Parse("1" + string.Concat(Enumerable.Repeat("+1", 300))).Error?.Code);
    }

    [Fact]
    public void FR521_steps_are_counted_per_node_and_per_macro_iteration()
    {
        // map: 1 macro + 1 call + 1 literal + 10,000 iterations + 10,000 names.
        Assert.Equal(20_003, Eval("range(10000).map(i, i)").Steps);
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("range(10000).map(i, range(10).map(j, j))"));
    }

    [Fact]
    public void FR521_range_above_10000_is_FORMULA_LIMIT() => Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("range(10001)"));

    [Fact]
    public void FR521_a_string_over_100000_characters_is_FORMULA_LIMIT()
    {
        var s = new string('x', 60_000);
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("s + s", Text("s", s)));
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("join([s, s])", Text("s", s)));
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("upper(s + \"x\")", Text("s", new string('x', 100_000))));
    }

    [Fact]
    public void FR521_a_result_over_256_KB_is_FORMULA_LIMIT()
    {
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("range(10000).map(i, \"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\")"));
        Assert.True(Eval("range(5000).map(i, \"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\")").IsSuccess);
    }

    [Fact]
    public void FR521_copying_a_long_string_many_times_is_FORMULA_LIMIT()
    {
        var watch = Stopwatch.StartNew();
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("range(5000).map(i, s + \"x\")", Text("s", new string('x', 90_000))));
        Assert.True(watch.Elapsed < RunawayBound, $"took {watch.Elapsed}");
    }

    private static string Doubling(string start, int times) =>
        start + string.Concat(Enumerable.Repeat(".map(a, [a, a])", times));

    [Fact]
    public void FR521_a_value_doubled_by_sharing_is_FORMULA_LIMIT_as_soon_as_it_is_built()
    {
        var formula = Doubling("[range(10000)]", 25);
        Assert.True(formula.Length < 450);
        var watch = Stopwatch.StartNew();
        var memory = GC.GetAllocatedBytesForCurrentThread();
        var result = Eval(formula);
        Assert.Equal(FormulaErrorCodes.Limit, result.Error?.Code);
        Assert.True(watch.Elapsed < RunawayBound, $"took {watch.Elapsed}");
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - memory < 64L * 1024 * 1024, "allocated too much");
    }

    [Theory]
    [InlineData("to_text({0})")]
    [InlineData("{0} == {0}")]
    [InlineData("{0} in [{0}]")]
    [InlineData("distinct([{0}, {0}])")]
    [InlineData("size({0}) > 0")]
    public void FR521_equality_membership_distinct_and_to_text_on_a_shared_value_stay_bounded(string template)
    {
        // Just under the built value cap each, so the operation itself must be charged.
        var formula = string.Format(System.Globalization.CultureInfo.InvariantCulture, template, Doubling("[range(500)]", 5));
        var watch = Stopwatch.StartNew();
        var result = Eval(formula);
        Assert.True(result.IsSuccess || result.Error!.Code == FormulaErrorCodes.Limit, $"{formula}: {result.Error}");
        Assert.True(watch.Elapsed < RunawayBound, $"took {watch.Elapsed}");
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, Doubling("[range(10000)]", 25))));
    }

    [Fact]
    public void FR521_the_result_is_written_through_a_capped_writer()
    {
        var huge = FormulaValue.FromJson("[" + string.Join(",", Enumerable.Repeat("\"" + new string('x', 1000) + "\"", 2000)) + "]");
        Assert.Null(huge.ToJsonBytes(FormulaLimits.MaxResultBytes));
        Assert.NotNull(huge.ToJsonBytes(4 * 1024 * 1024));
        Assert.Equal(FormulaErrorCodes.Limit, ErrorCode("x", ("x", huge.ToJsonString())));
    }

    [Fact]
    public void FR521_evaluation_is_cancellable()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var expression = Formula.Parse("range(10000).map(i, range(9).map(j, j))").Expression!;
        Assert.Throws<OperationCanceledException>(() => Formula.Evaluate(expression, new Dictionary<string, FormulaValue>(), cancelled.Token));
    }

    [Theory]
    [InlineData("a.b.c.d")]
    [InlineData("a[a]")]
    [InlineData("a.map(x, x)")]
    [InlineData("sort_by(a, a)")]
    [InlineData("numbers(a, a)")]
    [InlineData("date(a)")]
    [InlineData("add_days(\"9999-12-31\", 1)")]
    [InlineData("add_days(\"2026-01-01\", 99999999)")]
    [InlineData("parse_json(a)")]
    [InlineData("take(a, 1)")]
    [InlineData("fixed(79228162514264337593543950335, 28)")]
    [InlineData("round(79228162514264337593543950335, 28)")]
    [InlineData("sqrt(79228162514264337593543950335)")]
    [InlineData("79228162514264337593543950335 * 2")]
    [InlineData("1 / 3 * 3")]
    public void FR521_odd_inputs_give_a_value_or_a_formula_error_never_an_exception(string formula)
    {
        foreach (var a in new[] { "null", "1", "\"x\"", "[1, [2]]", """{ "b": { "c": [] } }""", "true" })
        {
            var result = Eval(formula, ("a", a));
            Assert.True(result.IsSuccess || result.Error!.Code.StartsWith("FORMULA_", StringComparison.Ordinal), $"{formula} with {a}");
        }
    }
}
