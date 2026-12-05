using Tevrin.Engine.Domain.Formulas;
using static Tevrin.Engine.Tests.Formulas.FormulaTestHelpers;

namespace Tevrin.Engine.Tests.Formulas;

/// <summary>FR-510, §4.117 (1.0.0 M93): the formula language. The first tests are the rows of §4.117's table, verbatim.</summary>
public sealed class FormulaLanguageTests
{
    private const string Job = """{ "title": "x" }""";

    private const string Ps = "[0.40, 0.55, 0.70]";

    private const string Rs = """[{ "w": 3, "m": 1 }, { "w": 3, "m": 0.5 }, { "w": 1, "m": 0 }]""";

    private const string Musts = """
        [{ "id": "r1", "kind": "must", "m": 1 }, { "id": "r2", "kind": "must", "m": 0 }, { "id": "r3", "kind": "nice", "m": 0 }]
        """;

    // ---- §4.117 table ----

    [Fact]
    public void FR510_row_1_precedence() => Assert.Equal("7", Json("1 + 2 * 3"));

    [Fact]
    public void FR510_row_2_decimal_arithmetic() => Assert.Equal("true", Json("0.1 + 0.2 == 0.3"));

    [Fact]
    public void FR510_row_3_null_safe_field_access() => Assert.Equal("null", Json("job.salary.max", ("job", Job)));

    [Fact]
    public void FR510_row_4_ordering_with_null_is_false() => Assert.Equal("false", Json("job.salary.max > 50000", ("job", Job)));

    [Fact]
    public void FR510_row_5_size_of_an_empty_list() => Assert.Equal("false", Json("size(m.evidence) > 0", ("m", """{ "evidence": [] }""")));

    [Fact]
    public void FR510_row_6_spread()
    {
        var result = Eval("max(ps) - min(ps)", ("ps", Ps));
        Assert.Equal(0.30m, Assert.IsType<FormulaNumber>(result.Value).Value);
        Assert.Equal("0.30", result.Value.ToJsonString());
    }

    [Fact]
    public void FR510_row_7_spread_threshold() => Assert.Equal("true", Json("max(ps) - min(ps) >= 0.25", ("ps", Ps)));

    [Fact]
    public void FR510_row_8_weighted_score_450_over_7_rounds_to_64() =>
        Assert.Equal("64", Json("round(100 * sum(rs.map(r, r.w * r.m)) / sum(rs.map(r, r.w)), 0)", ("rs", Rs)));

    [Fact]
    public void FR510_row_9_filter_then_map() =>
        Assert.Equal("""["r2"]""", Json("""rs.filter(r, r.kind == "must" && r.m == 0).map(r, r.id)""", ("rs", Musts)));

    [Fact]
    public void FR510_row_10_conditional() => Assert.Equal("\"low\"", Json("""x > 3 ? "high" : "low" """, ("x", "2")));

    [Fact]
    public void FR510_row_11_division_by_zero_is_FORMULA_EVAL() => Assert.Equal(FormulaErrorCodes.Eval, ErrorCode("1 / 0"));

    [Fact]
    public void FR510_row_12_arithmetic_on_a_string_is_FORMULA_EVAL() => Assert.Equal(FormulaErrorCodes.Eval, ErrorCode("\"a\" * 2"));

    [Fact]
    public void FR510_row_13_a_million_steps_is_FORMULA_LIMIT()
    {
        var result = Eval("range(1000).map(i, range(1000).map(j, i * j))");
        Assert.Equal(FormulaErrorCodes.Limit, result.Error?.Code);
        Assert.Contains("steps", result.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR510_row_14_a_loop_is_FORMULA_SYNTAX()
    {
        Assert.Equal(FormulaErrorCodes.Syntax, ErrorCode("while (true) {}"));
        var error = Assert.Single(Formula.Check("while (true) {}"));
        Assert.Equal(FormulaErrorCodes.Syntax, error.Code);
        Assert.Equal(13, error.Position);
    }

    [Fact]
    public void FR510_row_15_an_unknown_function_is_FORMULA_UNKNOWN_NAME()
    {
        Assert.Equal(FormulaErrorCodes.UnknownName, ErrorCode("foo(1)"));
        var error = Assert.Single(Formula.Check("foo(1)"));
        Assert.Equal((FormulaErrorCodes.UnknownName, 0), (error.Code, error.Position));
    }

    // ---- syntax ----

    [Theory]
    [InlineData("a.b", """{ "b": 1 }""", "1")]
    [InlineData("""a["k"]""", """{ "k": "v" }""", "\"v\"")]
    [InlineData("a[1]", "[10, 20]", "20")]
    [InlineData("a[5]", "[10, 20]", "null")]
    [InlineData("a[-1]", "[10, 20]", "null")]
    [InlineData("a[0.5]", "[10, 20]", "null")]
    [InlineData("a.b[0].c", "{}", "null")]
    [InlineData("a.b", "3", "null")]
    [InlineData("a[\"b\"]", "null", "null")]
    public void FR510_field_and_index_access_is_null_safe(string formula, string a, string expected) =>
        Assert.Equal(expected, Json(formula, ("a", a)));

    [Theory]
    [InlineData("7 % 3", "1")]
    [InlineData("-2 * -3", "6")]
    [InlineData("10 / 4", "2.5")]
    [InlineData("(1 + 2) * 3", "9")]
    [InlineData("\"ab\" + 'cd'", "\"abcd\"")]
    [InlineData("[1] + [2, 3]", "[1,2,3]")]
    [InlineData("""{ "k": 1, "l": [true, null] }""", """{"k":1,"l":[true,null]}""")]
    [InlineData("\"a\\\"b\\n\"", "\"a\\\"b\\n\"")]
    [InlineData("2 in [1, 2]", "true")]
    [InlineData("\"k\" in { \"k\": 1 }", "true")]
    [InlineData("1 in null", "false")]
    [InlineData("1 == 1.0", "true")]
    [InlineData("[1, { \"a\": 2 }] == [1.00, { \"a\": 2 }]", "true")]
    [InlineData("{ \"a\": 1, \"b\": 2 } == { \"b\": 2, \"a\": 1 }", "true")]
    [InlineData("\"b\" > \"a\"", "true")]
    [InlineData("1 < \"2\"", "false")]
    [InlineData("null == null", "true")]
    [InlineData("!(1 > 2) && true", "true")]
    [InlineData("true ? 1 : false ? 2 : 3", "1")]
    [InlineData("false ? 1 : false ? 2 : 3", "3")]
    [InlineData("[1, 2, 3].all(x, x > 0)", "true")]
    [InlineData("[].all(x, x > 0)", "true")]
    [InlineData("[1, 2, 3].exists(x, x > 2)", "true")]
    [InlineData("[1, 2].map(x, [3, 4].map(y, x * y))", "[[3,4],[6,8]]")]
    [InlineData("[1, 2].map(x, [x].map(x, x + 10))", "[[11],[12]]")]
    public void FR510_operators_literals_and_macros(string formula, string expected) => Assert.Equal(expected, Json(formula));

    [Theory]
    [InlineData("false && 1 / 0 == 1", "false")]
    [InlineData("true || 1 / 0 == 1", "true")]
    [InlineData("true ? 1 : 1 / 0", "1")]
    [InlineData("[1, 2].exists(x, x == 1 || 1 / 0 == 0)", "true")]
    public void FR510_and_or_and_conditional_evaluate_only_the_side_they_need(string formula, string expected) =>
        Assert.Equal(expected, Json(formula));

    [Theory]
    [InlineData("1 + \"a\"")]
    [InlineData("-\"a\"")]
    [InlineData("!1")]
    [InlineData("1 && true")]
    [InlineData("1 ? 2 : 3")]
    [InlineData("5 % 0")]
    [InlineData("null.map(x, x)")]
    [InlineData("\"abc\".filter(x, true)")]
    [InlineData("[1].filter(x, 1)")]
    [InlineData("1 in 2")]
    [InlineData("79228162514264337593543950335 + 1")]
    public void FR510_type_errors_division_by_zero_overflow_and_macros_on_non_lists_are_FORMULA_EVAL(string formula) =>
        Assert.Equal(FormulaErrorCodes.Eval, ErrorCode(formula));

    [Theory]
    [InlineData("", 0)]
    [InlineData("1 +", 3)]
    [InlineData("x = 1", 2)]
    [InlineData("a; b", 1)]
    [InlineData("(1 + 2", 6)]
    [InlineData("\"open", 0)]
    [InlineData("{ k: 1 }", 2)]
    [InlineData("{ \"k\": 1, \"k\": 2 }", 10)]
    [InlineData("[1, 2].map(1, 2)", 7)]
    [InlineData("1e5", 1)]
    [InlineData("a.", 2)]
    public void FR510_malformed_formulas_are_FORMULA_SYNTAX_with_a_position(string formula, int position)
    {
        var parsed = Formula.Parse(formula);
        Assert.False(parsed.IsValid);
        Assert.Equal(FormulaErrorCodes.Syntax, parsed.Error!.Code);
        Assert.Equal(position, parsed.Error.Position);
    }

    [Fact]
    public void FR510_save_time_check_reports_unknown_functions_methods_names_and_arity_in_order()
    {
        var errors = Formula.Check("""eval("x") + y.lower() + round(1, 2, 3) + z.all(i, i > w)""", ["z"]);
        Assert.Equal(
            [
                (FormulaErrorCodes.UnknownName, 0),
                (FormulaErrorCodes.UnknownName, 12),
                (FormulaErrorCodes.UnknownName, 14),
                (FormulaErrorCodes.Syntax, 24),
                (FormulaErrorCodes.UnknownName, 54),
            ],
            errors.Select(e => (e.Code, e.Position ?? -1)));
        Assert.Contains("eval", errors[0].Message, StringComparison.Ordinal);
        Assert.Contains("round(x, places)", errors[3].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR510_check_without_declared_inputs_skips_name_checks_and_a_valid_formula_has_no_errors()
    {
        Assert.Empty(Formula.Check("anything.at.all > 1"));
        Assert.Empty(Formula.Check("rs.map(r, r.w)", ["rs"]));
        Assert.Equal(FormulaErrorCodes.UnknownName, ErrorCode("missing + 1"));
    }

    [Fact]
    public void FR510_a_parsed_formula_evaluates_again_with_other_inputs_and_counts_steps()
    {
        var expression = Formula.Parse("x * 2").Expression!;
        var token = TestContext.Current.CancellationToken;
        Assert.Equal("6", Formula.Evaluate(expression, Inputs(("x", "3")), token).Value!.ToJsonString());
        var result = Formula.Evaluate(expression, Inputs(("x", "4.5")), token);
        Assert.Equal(("9.0", 3), (result.Value!.ToJsonString(), result.Steps));
    }

    [Fact]
    public void FR510_json_numbers_are_decimals_and_keep_their_written_scale()
    {
        Assert.Equal("1.20", Json("x", ("x", "1.20")));
        Assert.Equal("true", Json("x == 1.2", ("x", "1.20")));
        Assert.Throws<FormatException>(() => FormulaValue.FromJson("1e400"));
        Assert.Throws<FormatException>(() => FormulaValue.FromJson("{"));
    }

    private static Dictionary<string, FormulaValue> Inputs(params (string Name, string Json)[] inputs) =>
        inputs.ToDictionary(i => i.Name, i => FormulaValue.FromJson(i.Json), StringComparer.Ordinal);
}
