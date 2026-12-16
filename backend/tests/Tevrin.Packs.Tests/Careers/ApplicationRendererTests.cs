using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-387, §4.82: <c>careers.render-application</c>: the fixed layout, deterministic bytes, and a golden sample.</summary>
public class ApplicationRendererTests
{
    private static readonly FactCheckWarning[] Warnings =
    [
        new("tailor", "experience[0].bullets[1]", "Helped migrate CI", "\"Helped\" is vaguer than the source allows"),
    ];

    private static FakeInputs Inputs(IReadOnlyList<FactCheckWarning>? warnings = null) => new(new()
    {
        [CareersArtifacts.TailoredCv] = CareersSamples.TailoredCv(),
        [CareersArtifacts.CoverLetter] = CareersSamples.CoverLetter(fillers: 2),
        [CareersArtifacts.CandidateContact] = CareersSamples.Contact,
        [CareersArtifacts.Job] = CareersSamples.Job,
        [CareersArtifacts.Fit] = CareersSamples.Fit,
        [CareersArtifacts.JobPosting] = CareersSamples.JobPosting,
    }, warnings ?? Warnings);

    private static async Task<string> RenderAsync(FakeInputs inputs)
    {
        var result = await new RenderApplicationHandler(inputs).ExecuteAsync(CareersSamples.Handler(Guid.CreateVersion7(), "render"), TestContext.Current.CancellationToken);
        Assert.Equal(StageHandlerOutcome.Completed, result.Outcome);
        return result.Output!;
    }

    [Fact]
    public async Task FR387_matches_the_golden_application_pack()
    {
        var golden = (await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Golden", "application_pack.md"), TestContext.Current.CancellationToken))
            .Replace("\r\n", "\n", StringComparison.Ordinal);

        Assert.Equal(golden, await RenderAsync(Inputs()));
    }

    [Fact]
    public async Task FR387_the_same_inputs_give_the_same_bytes()
    {
        var first = await RenderAsync(Inputs());
        var second = await RenderAsync(Inputs());

        Assert.Equal(first, second);
        Assert.Equal(ContentHash.Compute(first), ContentHash.Compute(second));
    }

    [Fact]
    public async Task FR387_newlines_only_no_trailing_whitespace_and_one_final_newline()
    {
        var pack = await RenderAsync(Inputs());

        Assert.DoesNotContain('\r', pack);
        Assert.EndsWith("\n", pack, StringComparison.Ordinal);
        Assert.False(pack.EndsWith("\n\n", StringComparison.Ordinal));
        Assert.All(pack.Split('\n'), line => Assert.Equal(line.TrimEnd(), line));
    }

    [Fact]
    public async Task FR387_review_summary_contact_details_and_the_letter_are_merged()
    {
        var pack = await RenderAsync(Inputs([]));

        Assert.StartsWith("# Application: Platform Engineer, Initech\n\n> Fit 94 (strong) · https://www.Initech.example/jobs/42/?utm_source=li#apply · Review before sending: Tevrin sends nothing.\n> Fact-checker warnings: none\n", pack, StringComparison.Ordinal);
        Assert.Contains("alex@example.com · +44 7700 900123 · Leeds, UK · https://github.com/alexm · https://alexm.dev", pack, StringComparison.Ordinal);
        Assert.EndsWith("Kind regards,\nAlex Morgan\n", pack, StringComparison.Ordinal);
    }

    [Fact]
    public void FR387_empty_sections_are_left_out_and_dates_render_as_months()
    {
        var cv = new TailoredCv("Engineer", [], [new CvRole("acme", "Acme Ltd", "Engineer", "2021-03", null, [])], [], [], []);
        var pack = ApplicationRenderer.Render(new ApplicationInputs(
            cv,
            new CoverLetter("Hello,", [new LetterParagraph("Text.", [])], "Thanks,"),
            new CandidateContact("Sam", null, "+44 1", null, []),
            new Job("Initech", "Engineer", [], null),
            new FitResult(61, "good", 1, 0, 0, [], []),
            null,
            []));

        Assert.Contains("> Fit 61 (good) · no URL · Review", pack, StringComparison.Ordinal);
        Assert.Contains("### Engineer, Acme Ltd\nMar 2021 – present", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("## Summary", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("## Education", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("## Certifications", pack, StringComparison.Ordinal);
        Assert.DoesNotContain("## Skills", pack, StringComparison.Ordinal);
        Assert.Equal("Mar 2021 – Jun 2024", ApplicationRenderer.Dates("2021-03", "2024-06"));
        Assert.Equal("Dec 2019", ApplicationRenderer.Date("2019-12"));
        Assert.Equal("2019", ApplicationRenderer.Date("2019"));
    }

    [Fact]
    public async Task FR387_render_fails_without_its_inputs()
    {
        var result = await new RenderApplicationHandler(new FakeInputs([]))
            .ExecuteAsync(CareersSamples.Handler(Guid.CreateVersion7(), "render"), TestContext.Current.CancellationToken);

        Assert.Equal(StageHandlerOutcome.Failed, result.Outcome);
    }

    /// <summary>Writes the golden file from the current render (run by hand after a deliberate layout change, then
    /// review the diff): set <c>CAREERS_WRITE_GOLDEN</c> to the test project's directory (Tevrin.Packs.Tests).</summary>
    [Fact]
    public async Task FR387_golden_writer()
    {
        if (Environment.GetEnvironmentVariable("CAREERS_WRITE_GOLDEN") is not { Length: > 0 } dir)
        {
            return;
        }

        await File.WriteAllTextAsync(Path.Combine(dir, "Careers", "Golden", "application_pack.md"), await RenderAsync(Inputs()), TestContext.Current.CancellationToken);
    }
}
