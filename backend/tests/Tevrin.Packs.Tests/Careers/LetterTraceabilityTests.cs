namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-386, §4.81: the cover letter rules L1–L4.</summary>
public class LetterTraceabilityTests
{
    private static readonly MasterCv Master = MasterCv.Read(CareersSamples.MasterCv);

    private static readonly Job InitechJob = Job.Read(CareersSamples.Job);

    private static IReadOnlyList<string> Check(string letter) => LetterTraceabilityRules.Check(CoverLetter.Read(letter), InitechJob, Master);

    [Fact]
    public void FR386_a_traceable_letter_passes()
    {
        Assert.Empty(Check(CareersSamples.CoverLetter()));
    }

    [Fact]
    public void FR386_L1_numbers_come_from_cited_master_cv_sources()
    {
        Assert.Equal(
            ["L1: paragraphs[1] states \"60%\", which isn't in its sources (acme-a2: \"Contributed to the CI migration, cutting build time by 40%\")"],
            Check(CareersSamples.CoverLetter(evidence: "In my role with Acme Ltd I contributed to the CI migration, cutting build time by 60%.")));
    }

    [Fact]
    public void FR386_L2_every_source_is_a_master_cv_id_or_a_job_requirement()
    {
        const string Letter = """
            { "greeting": "Dear Initech,", "signOff": "Thanks,",
              "paragraphs": [ { "text": "PARA", "sources": ["job:r9", "ghost", "job:r2", "acme-a1"] } ] }
            """;

        var findings = Check(Letter.Replace("PARA", string.Join(' ', Enumerable.Repeat(CareersSamples.Filler, 13)), StringComparison.Ordinal));

        Assert.Equal(
            ["L2: paragraphs[0] cites \"job:r9\", which isn't a requirement of the job", "L2: paragraphs[0] cites \"ghost\", which isn't in the master CV"],
            findings);
    }

    [Fact]
    public void FR386_L3_the_letter_names_the_company_and_no_other_employer_as_the_one_applied_to()
    {
        Assert.Equal(
            ["L3: the letter never names Initech", "L3: paragraphs[0] names Globex as the company being applied to (\"I would love to join Globex.\")"],
            LetterTraceabilityRules.Check(
                CoverLetter.Read(CareersSamples.CoverLetter(opening: "I would love to join Globex.").Replace("Dear Initech hiring team,", "Dear hiring team,", StringComparison.Ordinal)),
                InitechJob,
                Master));

        // D-0.9.0-14: a past employer named as where the candidate worked passes ("At Acme Ltd I…", "a role with Globex"),
        // and a partial word ("Globexample") never matches.
        Assert.Empty(Check(CareersSamples.CoverLetter(evidence: "At Acme Ltd I contributed to the CI migration, cutting build time by 40%.")));
        Assert.Empty(Check(CareersSamples.CoverLetter(opening: "I am applying to Initech. Globex taught me a lot, as did my time at Globexample.")));
        Assert.Empty(Check(CareersSamples.CoverLetter(opening: "I am applying to Initech after a role with Globex.")));
    }

    [Fact]
    public void FR386_L3_D_0_9_0_14_a_past_employer_directly_after_an_applying_phrase_fails()
    {
        foreach (var phrase in LetterTraceabilityRules.ApplyingPhrases)
        {
            var sentence = $"I would value the chance to {phrase} Acme Ltd.";
            Assert.Equal(
                [$"L3: paragraphs[0] names Acme Ltd as the company being applied to (\"{sentence}\")"],
                Check(CareersSamples.CoverLetter(opening: sentence)));
        }

        // §4.81's example fails whatever the case, and any whitespace may sit between a phrase's words.
        Assert.Equal(
            ["L3: paragraphs[0] names Acme Ltd as the company being applied to (\"I'm excited to JOIN acme ltd.\")"],
            Check(CareersSamples.CoverLetter(opening: "I'm excited to JOIN acme ltd.")));
        Assert.Single(Check(CareersSamples.CoverLetter(opening: "This opportunity  at Globex suits me.")));
    }

    [Fact]
    public void FR386_L4_the_letter_has_150_to_450_words()
    {
        Assert.Equal(["L4: the letter has 74 words (150–450)"], Check(CareersSamples.CoverLetter(fillers: 3)));
        Assert.Equal(["L4: the letter has 581 words (150–450)"], Check(CareersSamples.CoverLetter(fillers: 42)));
    }

    [Fact]
    public async Task FR386_guard_checks_the_stage_output()
    {
        var ct = TestContext.Current.CancellationToken;
        var inputs = new FakeInputs(new() { [CareersArtifacts.MasterCv] = CareersSamples.MasterCv, [CareersArtifacts.Job] = CareersSamples.Job });
        var guard = new LetterTraceabilityGuard(inputs);

        Assert.True((await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "letter", CareersArtifacts.CoverLetter, CareersSamples.CoverLetter()), ct)).Ok);
        Assert.Single((await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "letter", CareersArtifacts.CoverLetter, CareersSamples.CoverLetter(fillers: 1)), ct)).Reasons);
        Assert.False((await new LetterTraceabilityGuard(new FakeInputs([])).EvaluateAsync(
            CareersSamples.Guard(Guid.CreateVersion7(), "letter", CareersArtifacts.CoverLetter, CareersSamples.CoverLetter()), ct)).Ok);
    }
}
