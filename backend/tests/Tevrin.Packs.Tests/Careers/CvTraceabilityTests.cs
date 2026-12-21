using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-384, §4.80: the CV traceability rules T1–T7, number extraction, and the worked example. FR-621 (1.1.0): the
/// checks are the <c>cv-traceability</c> rule (the alias of <c>careers.cv-traceability</c>), run through
/// <see cref="CareersRuleHarness"/>; the number extraction is the rule language's (<see cref="FormulaText.Numbers"/>).</summary>
public class CvTraceabilityTests
{
    private static IReadOnlyList<string> Check(string tailoredCv) => CareersRuleHarness.CvTraceability(tailoredCv, CareersSamples.MasterCv);

    [Fact]
    public void FR384_worked_example_attempt_1_is_rejected_by_T3_and_T5()
    {
        Assert.Equal(
            [
                "T3: experience[0].title is \"Lead Engineer\" but role acme's is \"Senior Engineer\"",
                "T5: experience[0].bullets[1] states \"45%\", which isn't in its sources (acme-a2: \"Contributed to the CI migration, cutting build time by 40%\")",
            ],
            Check(CareersSamples.TailoredCv(title: "Lead Engineer", bullet: "Cut build time by 45%")));
    }

    [Fact]
    public void FR384_worked_example_attempt_2_passes_the_guard_leaving_led_to_the_fact_checker()
    {
        Assert.Empty(Check(CareersSamples.TailoredCv(bullet: "Led the CI migration, cutting build time by 40%")));
    }

    [Fact]
    public void FR384_worked_example_attempt_3_passes()
    {
        Assert.Empty(Check(CareersSamples.TailoredCv()));
    }

    [Fact]
    public void FR384_T1_and_T2_every_line_and_skill_has_existing_sources()
    {
        const string Cv = """
            { "headline": "h",
              "summary": [ { "text": "Engineer.", "sources": [] } ],
              "experience": [ { "roleId": "acme", "employer": "Acme Ltd", "title": "Senior Engineer", "start": "2021-03", "end": "2024-06",
                "bullets": [ { "text": "Did things", "sources": [] }, { "text": "Did more", "sources": ["ghost-a9"] } ] } ],
              "skills": [ { "name": "C#", "sources": [] } ] }
            """;

        Assert.Equal(
            [
                "T1: summary[0] has no sources",
                "T1: experience[0].bullets[0] has no sources",
                "T1: skills[0] has no sources",
                "T2: experience[0].bullets[1] cites \"ghost-a9\", which isn't in the master CV",
            ],
            Check(Cv));
    }

    [Fact]
    public void FR384_T3_the_role_must_exist_and_match_employer_title_and_dates()
    {
        const string Cv = """
            { "headline": "h",
              "experience": [
                { "roleId": "initrode", "employer": "Initrode", "title": "CTO", "start": "2020-01", "bullets": [] },
                { "roleId": "acme", "employer": "Acme Limited", "title": "Senior Engineer", "start": "2021-01", "bullets": [] } ],
              "skills": [] }
            """;

        Assert.Equal(
            [
                "T3: experience[0].roleId \"initrode\" isn't a master CV role",
                "T3: experience[1].employer is \"Acme Limited\" but role acme's is \"Acme Ltd\"",
                "T3: experience[1].start is \"2021-01\" but role acme's is \"2021-03\"",
                "T3: experience[1].end is missing but role acme's is \"2024-06\"",
            ],
            Check(Cv));
    }

    [Fact]
    public void FR384_T4_a_bullet_cites_only_its_own_roles_achievements_or_skills()
    {
        const string Cv = """
            { "headline": "h",
              "experience": [ { "roleId": "acme", "employer": "Acme Ltd", "title": "Senior Engineer", "start": "2021-03", "end": "2024-06",
                "bullets": [ { "text": "Moved services to Kubernetes", "sources": ["globex-a1", "skill-k8s", "acme"] } ] } ],
              "skills": [] }
            """;

        Assert.Equal(
            [
                "T4: experience[0].bullets[0] cites \"globex-a1\", which isn't an achievement of role acme or a skill",
                "T4: experience[0].bullets[0] cites \"acme\", which isn't an achievement of role acme or a skill",
            ],
            Check(Cv));
    }

    [Fact]
    public void FR384_T5_numbers_must_come_from_the_sources_texts_and_metrics()
    {
        string Bullet(string text, string source) => $$"""
            { "headline": "h", "skills": [],
              "experience": [ { "roleId": "acme", "employer": "Acme Ltd", "title": "Senior Engineer", "start": "2021-03", "end": "2024-06",
                "bullets": [ { "text": "{{text}}", "sources": ["{{source}}"] } ] } ] }
            """;

        Assert.Empty(Check(Bullet("Served 1200 requests a second at 99.95% uptime", "acme-a1")));
        Assert.Equal(
            ["T5: experience[0].bullets[0] states \"£1.2m\", which isn't in its sources (acme-a1: \"Built the payments API serving 1,200 requests a second\")"],
            Check(Bullet("Saved £1.2m, serving 1,200 requests a second", "acme-a1")));
        Assert.Equal(
            ["T5: experience[0].bullets[0] states \"2,000\", which isn't in its sources (skill-csharp: \"C#\")"],
            Check(Bullet("8 years of C#, 2,000 commits", "skill-csharp")));
    }

    [Fact]
    public void FR384_T6_skills_are_master_skills_or_tags_of_cited_achievements()
    {
        const string Cv = """
            { "headline": "h", "experience": [],
              "skills": [ { "name": " kubernetes ", "sources": ["skill-k8s"] }, { "name": "GitHub Actions", "sources": ["acme-a2"] },
                          { "name": "Kotlin", "sources": ["acme-a1"] } ] }
            """;

        Assert.Equal(["T6: skills[2] \"Kotlin\" isn't a master CV skill or a skill tag of a cited achievement"], Check(Cv));
    }

    [Fact]
    public void FR384_T7_education_and_certifications_equal_their_sources()
    {
        const string Cv = """
            { "headline": "h", "experience": [], "skills": [],
              "education": [
                { "institution": "University of Leeds", "qualification": "MSc Computer Science", "start": "2014-09", "end": "2017-06", "sources": ["edu-leeds"] },
                { "institution": "Oxford", "qualification": "PhD", "sources": [] },
                { "institution": "Leeds", "qualification": "BSc", "sources": ["acme-a1"] } ],
              "certifications": [ { "name": "AWS Certified Developer", "issuer": "Amazon Web Services", "date": "2023-05", "sources": ["cert-aws"] } ] }
            """;

        Assert.Equal(
            [
                "T7: education[0].qualification is \"MSc Computer Science\" but edu-leeds's is \"BSc Computer Science\"",
                "T7: education[1] has no sources",
                "T7: education[2] cites no master CV education entry",
                "T7: certifications[0].date is \"2023-05\" but cert-aws's is \"2022-05\"",
            ],
            Check(Cv));
    }

    [Fact]
    public void FR384_numbers_drop_thousands_separators_ignore_symbols_and_suffixes_and_count_years()
    {
        Assert.Equal([1200m, 1.2m, 40m, 2021m, 3m], FormulaText.Numbers("1,200 users, £1.2m saved, 40% faster, since 2021-03").Select(n => n.Value));
        Assert.Equal(["1,200", "£1.2m", "40%", "2021", "03"], FormulaText.Numbers("1,200 users, £1.2m saved, 40% faster, since 2021-03").Select(n => n.Written));
        Assert.Contains(1.2m, FormulaText.Numbers("1.20").Select(n => n.Value));
        Assert.Equal([12m], FormulaText.Numbers("a 12k budget").Select(n => n.Value));
        // "40% and 40" against "cut by 40%": both are 40, so nothing is unsupported.
        Assert.Empty(Check("""
            { "headline": "h", "skills": [],
              "experience": [ { "roleId": "acme", "employer": "Acme Ltd", "title": "Senior Engineer", "start": "2021-03", "end": "2024-06",
                "bullets": [ { "text": "40% and 40", "sources": ["acme-a2"] } ] } ] }
            """));
    }

    [Fact]
    public async Task FR384_guard_checks_the_stage_output_against_the_pinned_master_cv()
    {
        var ct = TestContext.Current.CancellationToken;
        var inputs = new FakeInputs(new() { [CareersArtifacts.MasterCv] = CareersSamples.MasterCv });
        var guard = CareersRuleHarness.Guard(CareersRules.CvTraceability, inputs);

        var attempt1 = await guard.EvaluateAsync(
            CareersSamples.Guard(Guid.CreateVersion7(), "tailor", CareersArtifacts.TailoredCv, CareersSamples.TailoredCv("Lead Engineer", "Cut build time by 45%")), ct);
        Assert.Equal(2, attempt1.Reasons.Count);
        Assert.True((await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "tailor", CareersArtifacts.TailoredCv, CareersSamples.TailoredCv()), ct)).Ok);
        Assert.False((await guard.EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "tailor"), ct)).Ok);
        Assert.False((await CareersRuleHarness.Guard(CareersRules.CvTraceability, new FakeInputs([]))
            .EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "tailor", CareersArtifacts.TailoredCv, CareersSamples.TailoredCv()), ct)).Ok);
    }
}
