using Tevrin.Engine.Domain.Formulas;
using static Tevrin.Engine.Tests.Formulas.FormulaTestHelpers;

namespace Tevrin.Engine.Tests.Formulas;

/// <summary>
/// FR-511, FR-518 (1.0.0 M93): the packs' text tests, taken over by the catalogue with their assertions unchanged. Each
/// test names the 0.9.0 test it ports: careers <c>CvTraceabilityTests</c> (§4.80 numbers) and <c>DuplicatePostingTests</c>
/// (§4.78 URL identity); studio <c>GroundingTests</c> (§4.89 slug and normalisation) and <c>ScriptTraceabilityTests</c>
/// (§4.90 window lengths). The packs keep their own copies until M96/M97 convert them.
/// </summary>
public sealed class FormulaPackTextTests
{
    private const string ExampleUrl = "https://www.Example.com/jobs/123/?utm_source=li&b=2&a=1#apply";

    private const string SameUrl = "https://example.com/jobs/123?a=1&b=2";

    // ---- careers CvTraceabilityTests.FR384_numbers_drop_thousands_separators_ignore_symbols_and_suffixes_and_count_years ----

    [Fact]
    public void FR511_FR384_numbers_drop_thousands_separators_ignore_symbols_and_suffixes_and_count_years()
    {
        const string Text = "1,200 users, £1.2m saved, 40% faster, since 2021-03";
        Assert.Equal([1200m, 1.2m, 40m, 2021m, 3m], FormulaText.Numbers(Text).Select(n => n.Value));
        Assert.Equal(["1,200", "£1.2m", "40%", "2021", "03"], FormulaText.Numbers(Text).Select(n => n.Written));
        Assert.Contains(1.2m, FormulaText.Numbers("1.20").Select(n => n.Value));
        Assert.Equal([12m], FormulaText.Numbers("a 12k budget").Select(n => n.Value));
        var allowed = FormulaText.Numbers("cut by 40%").Select(n => n.Value).ToHashSet();
        Assert.DoesNotContain(FormulaText.Numbers("40% and 40"), n => !allowed.Contains(n.Value));

        // The same through the catalogue.
        Assert.Equal("[1200,1.2,40,2021,3]", Json("numbers(t)", ("t", "\"" + Text + "\"")));
        Assert.Equal("true", Json("numbers(\"1.20\")[0] == 1.2"));
        Assert.Equal("[]", Json("""numbers("40% and 40").filter(n, !(n in numbers("cut by 40%")))"""));
    }

    // ---- careers DuplicatePostingTests (FR-382, §4.78) ----

    [Fact]
    public void FR511_FR382_worked_example_urls_have_the_same_identity()
    {
        Assert.Equal(FormulaText.UrlIdentity(SameUrl), FormulaText.UrlIdentity(ExampleUrl));
        Assert.Equal("https://example.com/jobs/123?a=1&b=2", FormulaText.UrlIdentity(ExampleUrl));
        Assert.Equal("true", Json($"url_identity(\"{SameUrl}\") == url_identity(\"{ExampleUrl}\")"));
    }

    [Fact]
    public void FR511_FR382_normalisation_drops_tracking_parameters_ref_source_trk_and_keeps_the_rest_sorted()
    {
        Assert.Equal(
            "https://jobs.example.com/view?id=7&team=core",
            FormulaText.UrlIdentity("HTTPS://Jobs.Example.com/view/?team=core&ref=feed&source=x&trk=y&UTM_medium=z&id=7"));
        Assert.Equal("http://example.com:8080/a", FormulaText.UrlIdentity("http://www.example.com:8080/a/"));
        Assert.Equal("not a url", FormulaText.UrlIdentity("  not a url "));
    }

    // ---- studio GroundingTests (FR-401, §4.89) ----

    [Fact]
    public void FR511_FR401_topic_slug()
    {
        Assert.Equal("is-a-lifetime-isa-worth-it-in-2027", FormulaText.Slug("Is a Lifetime ISA worth it in 2027?"));
        Assert.Equal("is-a-lifetime-isa-worth-it-in-2027", FormulaText.Slug("is a lifetime ISA worth it in 2027"));
        Assert.Equal("a-b", FormulaText.Slug("--A  &  b!!"));
        Assert.Equal("\"a-b\"", Json("""slug("--A  &  b!!")"""));
    }

    [Fact]
    public void FR511_FR401_R2_quotes_compare_after_normalising_whitespace_curly_quotes_dashes_and_case()
    {
        Assert.Equal("it's \"here\" - now", FormulaText.Normalise("  It’s  “Here”\n— now "));
        Assert.Equal("true", Json("""contains(normalise(source), normalise(quote))""", ("source", "\"UK  CPI\\ninflation FELL to 2.3%\""), ("quote", "\"Inflation fell to 2.3%\"")));
    }

    // ---- studio ScriptTraceabilityTests.FR402_S3_S4_window_lengths_are_ignored (§4.90) ----

    [Fact]
    public void FR511_FR402_S3_S4_window_lengths_are_ignored()
    {
        Assert.Equal(["12", "30", "5"], FormulaText.Numbers("12 months, a 30-day window, 5 years").Select(n => n.Digits));
        Assert.Empty(FormulaText.Numbers("12 months, a 30-day window, 5 years, 2 weeks and a 3-week, 6-month or 10-year plan", skipWindows: true));
        Assert.Equal(["2"], FormulaText.Numbers("2 years? No: 2 cuts", skipWindows: true).Select(n => n.Digits));
        Assert.Equal(["1"], FormulaText.Numbers("1 year", skipWindows: true).Select(n => n.Digits));

        Assert.Equal("[12,30,5]", Json("""numbers("12 months, a 30-day window, 5 years")"""));
        Assert.Equal("[2]", Json("""numbers("2 years? No: 2 cuts", { "skip_windows": true })"""));
        Assert.Equal("[2.3,2024]", Json("""numbers("UK inflation fell to 2.3% in April 2024, the lowest in 3 years.", { "skip_windows": true })"""));
    }

    // ---- studio word counts (StudioText.Words) ----

    [Fact]
    public void FR511_words_count_whitespace_separated_words()
    {
        Assert.Equal(0, FormulaText.Words(null));
        Assert.Equal(3, FormulaText.Words(" one\ttwo\nthree "));
    }
}
