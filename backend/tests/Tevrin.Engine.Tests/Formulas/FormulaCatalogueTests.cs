using Tevrin.Engine.Domain.Formulas;
using static Tevrin.Engine.Tests.Formulas.FormulaTestHelpers;

namespace Tevrin.Engine.Tests.Formulas;

/// <summary>FR-511, §4.118 (1.0.0 M93): the function catalogue. The first tests are §4.118's examples table, verbatim.</summary>
public sealed class FormulaCatalogueTests
{
    // ---- §4.118 examples ----

    [Fact]
    public void FR511_round_is_half_away_from_zero()
    {
        Assert.Equal("3", Json("round(2.5, 0)"));
        Assert.Equal("-3", Json("round(-2.5, 0)"));
        Assert.Equal("0.13", Json("round(0.125, 2)"));
    }

    [Fact]
    public void FR511_fixed_keeps_trailing_zeros_in_json() => Assert.Equal("0.250", Json("fixed(0.25, 3)"));

    [Fact]
    public void FR511_mean() => Assert.Equal("0.55", Json("mean([0.40, 0.55, 0.70])"));

    [Fact]
    public void FR511_numbers_reads_percentages_and_counts() => Assert.Equal("[40,3]", Json("""numbers("Cut costs by 40% across 3 teams")"""));

    [Fact]
    public void FR511_numbers_drops_thousands_separators() => Assert.Equal("[1200]", Json("""numbers("1,200 users")"""));

    [Fact]
    public void FR511_numbers_skip_windows() =>
        Assert.Equal("[5]", Json("""numbers("a 30-day trial for 5 users", { "skip_windows": true })"""));

    [Fact]
    public void FR511_normalise() => Assert.Equal("\"hello world\"", Json("""normalise("Hello   World")"""));

    [Fact]
    public void FR511_slug() => Assert.Equal("\"why-rust-part-2\"", Json("""slug("Why Rust? (Part 2)")"""));

    [Fact]
    public void FR511_words() => Assert.Equal("3", Json("""words("one two  three")"""));

    [Fact]
    public void FR511_days_between() => Assert.Equal("21", Json("""days_between("2026-03-01", "2026-03-22")"""));

    [Fact]
    public void FR511_parse_json() => Assert.Equal("""["Yes","No"]""", Json("""parse_json("[\"Yes\",\"No\"]")"""));

    [Fact]
    public void FR511_eval_is_FORMULA_UNKNOWN_NAME_when_the_rule_is_saved()
    {
        var error = Assert.Single(Formula.Check("""eval("1 + 1")""", []));
        Assert.Equal(FormulaErrorCodes.UnknownName, error.Code);
        Assert.Equal(0, error.Position);
    }

    // ---- the metadata (FR-520's source) ----

    public static TheoryData<string> CatalogueEntries() =>
        [.. FormulaCatalogue.Functions.Concat(FormulaCatalogue.Macros).Select(f => f.Name)];

    [Theory]
    [MemberData(nameof(CatalogueEntries))]
    public void FR511_every_catalogue_example_gives_its_documented_result(string name)
    {
        var info = FormulaCatalogue.Functions.Concat(FormulaCatalogue.Macros).Single(f => f.Name == name);
        Assert.False(string.IsNullOrWhiteSpace(info.Description));
        Assert.StartsWith(name, info.Signature.Replace("list.", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains(name + "(", info.Example, StringComparison.Ordinal);
        Assert.Equal(info.ExampleResult, Json(info.Example));
    }

    [Fact]
    public void FR511_FR619_the_catalogue_holds_exactly_the_functions_of_section_4_118_and_4_130()
    {
        string[] expected =
        [
            "round", "fixed", "abs", "floor", "ceil", "min", "max", "sum", "mean", "stdev", "sqrt", "ln",
            "size", "range", "distinct", "sort", "sort_by", "reverse", "first", "last", "take", "flatten", "keys", "values", "has", "group_by",
            "lower", "upper", "trim", "length", "contains", "starts_with", "ends_with", "equals_ignore_case", "split", "join", "truncate", "words",
            "matches", "normalise", "slug", "numbers", "contains_phrase", "url_identity",
            "date", "days_between", "hours_between", "add_days", "week_start",
            "parse_json", "to_text",
        ];
        Assert.Equal(expected, FormulaCatalogue.Functions.Select(f => f.Name));
        Assert.Equal(["all", "exists", "map", "filter"], FormulaCatalogue.Macros.Select(f => f.Name));
        Assert.All(expected, name => Assert.True(FormulaCatalogue.IsFunction(name)));
        Assert.False(FormulaCatalogue.IsFunction("eval"));
    }

    // ---- numbers, lists and maps ----

    [Theory]
    [InlineData("min([])", "null")]
    [InlineData("mean([])", "null")]
    [InlineData("sum([])", "0")]
    [InlineData("stdev([1])", "null")]
    [InlineData("round(1.25)", "1")]
    [InlineData("fixed(0.16, 3)", "0.160")]
    [InlineData("fixed(2.345, 2)", "2.35")]
    [InlineData("ceil(-1.5)", "-1")]
    [InlineData("size(null)", "0")]
    [InlineData("size(\"abc\")", "3")]
    [InlineData("size({ \"a\": 1 })", "1")]
    [InlineData("range(0)", "[]")]
    [InlineData("sort([\"b\", \"a\", \"C\"])", "[\"C\",\"a\",\"b\"]")]
    [InlineData("sort_by([{ \"n\": 2, \"i\": 1 }, { \"i\": 2 }, { \"n\": 1, \"i\": 3 }, { \"n\": 2, \"i\": 4 }], \"n\").map(x, x.i)", "[3,1,4,2]")]
    [InlineData("first([])", "null")]
    [InlineData("last(null)", "null")]
    [InlineData("take([1, 2], 5)", "[1,2]")]
    [InlineData("keys(null)", "[]")]
    [InlineData("has(null, \"a\")", "false")]
    [InlineData("distinct([1, 1.0, \"1\"])", "[1,\"1\"]")]
    public void FR511_numbers_lists_and_maps_edge_cases(string formula, string expected) => Assert.Equal(expected, Json(formula));

    [Theory]
    [InlineData("round(1, -1)")]
    [InlineData("round(1, 0.5)")]
    [InlineData("min([1, \"a\"])")]
    [InlineData("sum(1)")]
    [InlineData("sqrt(-1)")]
    [InlineData("ln(0)")]
    [InlineData("sort([1, \"a\"])")]
    [InlineData("sort_by([1], \"n\")")]
    [InlineData("range(-1)")]
    [InlineData("split(\"a\", \"\")")]
    [InlineData("join([[1]], \",\")")]
    [InlineData("numbers(\"1\", { \"skip\": true })")]
    [InlineData("lower(1)")]
    [InlineData("matches(\"a\", \"(\")")]
    [InlineData("matches(\"aa\", \"(a)\\\\1\")")]
    public void FR511_wrong_arguments_are_FORMULA_EVAL(string formula) => Assert.Equal(FormulaErrorCodes.Eval, ErrorCode(formula));

    // ---- text ----

    [Theory]
    [InlineData("lower(null)", "\"\"")]
    [InlineData("length(\"héllo\")", "5")]
    [InlineData("contains(\"abc\", \"B\")", "false")]
    [InlineData("split(\"a, b\", \", \")", "[\"a\",\"b\"]")]
    [InlineData("join([\"a\", null, 2.50])", "\"a2.50\"")]
    [InlineData("truncate(\"ab\", 5)", "\"ab\"")]
    [InlineData("words(\"  \")", "0")]
    [InlineData("matches(\"Order-12\", \"^order\")", "false")]
    [InlineData("matches(\"x\", \"\")", "true")]
    [InlineData("contains_phrase(\"It is game changing\", \"game\")", "true")]
    [InlineData("contains_phrase(\"endgame\", \"game\")", "false")]
    [InlineData("contains_phrase(\"games\", \"game\")", "false")]
    [InlineData("contains_phrase(\"A DEEP DIVE.\", \" deep dive \")", "true")]
    [InlineData("contains_phrase(\"x\", \" \")", "false")]
    [InlineData("url_identity(\"  not a url \")", "\"not a url\"")]
    [InlineData("numbers(null)", "[]")]
    [InlineData("numbers(\"1 year\", { \"skip_windows\": true })", "[1]")]
    public void FR511_text_edge_cases(string formula, string expected) => Assert.Equal(expected, Json(formula));

    // ---- dates and JSON ----

    [Theory]
    [InlineData("date(\"2026-03-01T23:30:00-05:00\")", "\"2026-03-01\"")]
    [InlineData("date(\"2026-03-01T23:30:00Z\")", "\"2026-03-01\"")]
    [InlineData("date(\"2026-03-01T01:00:00\")", "\"2026-03-01\"")]
    [InlineData("date(\"1 March 2026\")", "null")]
    [InlineData("date(null)", "null")]
    [InlineData("days_between(\"2026-03-22\", \"2026-03-01\")", "-21")]
    [InlineData("days_between(\"2026-03-01T12:00:00Z\", \"2026-03-03T11:59:59Z\")", "1")]
    [InlineData("days_between(\"2026-03-01\", null)", "null")]
    [InlineData("hours_between(\"2026-03-01T00:00:00+01:00\", \"2026-03-01T00:00:00Z\")", "1")]
    [InlineData("add_days(\"2026-03-01\", -1)", "\"2026-02-28\"")]
    [InlineData("add_days(\"2026-03-01T09:30:00+01:00\", 2)", "\"2026-03-03T09:30:00+01:00\"")]
    [InlineData("parse_json(\"{\\\"a\\\": 1.50}\").a", "1.50")]
    [InlineData("parse_json(\"not json\")", "null")]
    [InlineData("parse_json(null)", "null")]
    [InlineData("to_text(\"a\")", "\"a\"")]
    [InlineData("to_text(null)", "\"null\"")]
    [InlineData("to_text(0.250)", "\"0.250\"")]
    public void FR511_dates_and_json(string formula, string expected) => Assert.Equal(expected, Json(formula));

    [Fact]
    public void FR511_dates_use_only_inputs_never_the_clock() =>
        Assert.Equal("45", Json("days_between(started, now)", ("started", "\"2026-01-01T00:00:00Z\""), ("now", "\"2026-02-15T08:00:00Z\"")));
}
