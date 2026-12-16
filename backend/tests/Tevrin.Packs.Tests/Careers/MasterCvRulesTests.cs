namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-381, §4.80 M1: <c>careers.master-cv-valid</c>, now the <c>master-cv-valid</c> rule (FR-518, invoked through
/// <see cref="CareersRuleHarness"/>).</summary>
public class MasterCvRulesTests
{
    private const string DuplicateIds = """
        { "person": { "name": "Alex" }, "skills": [ { "id": "csharp", "name": "C#" } ],
          "roles": [ { "id": "acme", "employer": "Acme Ltd", "title": "Engineer", "start": "2021-03",
            "achievements": [ { "id": "acme-a1", "text": "one" }, { "id": "acme-a1", "text": "two" } ] } ] }
        """;

    private static CandidateContact Contact(string? name = "Alex", string? email = "a@example.com", string? phone = null) => new(name, email, phone, null, []);

    [Fact]
    public void FR381_a_valid_master_cv_and_contact_pass()
    {
        Assert.Empty(CareersRuleHarness.MasterCvValid(CareersSamples.MasterCv, CandidateContact.Read(CareersSamples.Contact)));
    }

    [Fact]
    public void FR381_acceptance_duplicate_id_acme_a1_is_M1()
    {
        Assert.Equal(["M1: id \"acme-a1\" is used 2 times"], CareersRuleHarness.MasterCvValid(DuplicateIds, Contact()));
    }

    [Fact]
    public void FR381_M1_ids_are_unique_across_item_kinds_and_must_match_the_pattern()
    {
        const string Cv = """
            { "person": { "name": "Alex" },
              "summary": [ { "id": "x", "text": "s" } ],
              "roles": [ { "id": "Acme", "employer": "A", "title": "T", "start": "2020-01", "achievements": [ { "text": "no id" } ] } ],
              "skills": [ { "id": "x", "name": "C#" }, { "id": "x", "name": "Go" } ] }
            """;

        Assert.Equal(
            [
                "M1: id \"x\" is used 3 times",
                "M1: roles[0] id \"Acme\" doesn't match ^[a-z][a-z0-9-]{0,39}$",
                "M1: roles[0].achievements[0] has no id",
            ],
            CareersRuleHarness.MasterCvValid(Cv, Contact()));
    }

    [Fact]
    public void FR381_contact_needs_a_name_and_an_email_or_phone()
    {
        var cv = CareersSamples.MasterCv;

        Assert.Empty(CareersRuleHarness.MasterCvValid(cv, Contact(email: null, phone: "+44 1")));
        Assert.Equal(["M2: the contact details have no name"], CareersRuleHarness.MasterCvValid(cv, Contact(name: null)));
        Assert.Equal(["M3: the contact details have no email or phone"], CareersRuleHarness.MasterCvValid(cv, Contact(email: null)));
        Assert.Equal(["M2: the contact details have no name", "M3: the contact details have no email or phone"],
            CareersRuleHarness.MasterCvValid(cv, CandidateContact.Read("""{ "name": "  ", "email": "" }""")));
    }

    [Fact]
    public async Task FR381_guard_reads_the_pinned_master_cv_and_contact()
    {
        var ct = TestContext.Current.CancellationToken;
        var bad = new FakeInputs(new() { [CareersArtifacts.MasterCv] = DuplicateIds, [CareersArtifacts.CandidateContact] = CareersSamples.Contact });
        var good = new FakeInputs(new() { [CareersArtifacts.MasterCv] = CareersSamples.MasterCv, [CareersArtifacts.CandidateContact] = CareersSamples.Contact });

        Assert.Equal(["M1: id \"acme-a1\" is used 2 times"], (await CareersRuleHarness.Guard(CareersRules.MasterCvValid, bad).EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "scout"), ct)).Reasons);
        Assert.True((await CareersRuleHarness.Guard(CareersRules.MasterCvValid, good).EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "scout"), ct)).Ok);
        Assert.Equal(
            ["careers.master-cv-valid: the run has no candidate_contact."],
            (await CareersRuleHarness.Guard(CareersRules.MasterCvValid, new FakeInputs(new() { [CareersArtifacts.MasterCv] = CareersSamples.MasterCv }))
                .EvaluateAsync(CareersSamples.Guard(Guid.CreateVersion7(), "scout"), ct)).Reasons);
    }
}
