using Tevrin.Domain.Execution;
using Tevrin.Domain.Specs;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-628, §4.135: the specification by heading and requirement ID.</summary>
public class SpecificationIndexTests
{
    private const string Spec = """
        ## 1. Overview
        Invoices for small firms.

        ## 2. Functional Requirements

        ### Billing

        #### FR-1 [unchanged] List invoices
        Newest first.
        - Given invoices, when the list opens, then the newest is first.

        #### FR-2 [new] Create an invoice
        FR-1 shows it afterwards.

        ##### Acceptance criteria
        - Given a customer, when I save,
          then the invoice is stored.
        - Given no customer, when I save, then I see an error.

        ### Other
        - **FR-3** Export: Given invoices, when I export, then a CSV downloads.
          - UTF-8 with a header row.
        - **FR-4** Delete. Only drafts can go.

        ## 5. API Contracts
        ```bash
        # not a heading
        ```
        ### Invoices
        `GET /api/invoices`
        ### Errors
        Codes.
        """;

    private static readonly SpecificationIndex Index = SpecificationIndex.Parse(Spec);

    [Fact]
    public void FR628_Headings_have_levels_titles_and_keys_without_numbers_and_skip_code_fences()
    {
        Assert.Equal(
            ["overview", "functional-requirements", "billing", "fr-1-unchanged-list-invoices", "fr-2-new-create-an-invoice", "acceptance-criteria", "other", "api-contracts", "invoices", "errors"],
            Index.Headings.Select(h => h.Key));
        Assert.Equal((2, "5. API Contracts"), (Index.Headings[7].Level, Index.Headings[7].Title));
    }

    [Theory]
    [InlineData("API Contracts")]
    [InlineData("## 5. api contracts")]
    [InlineData("7) **API Contracts**:")]
    [InlineData("api-contracts")]
    public void FR628_A_heading_is_found_by_title_or_key_and_gives_its_whole_section(string name)
    {
        var text = Index.SectionText(Assert.Single(Index.FindHeadings(name)));

        Assert.StartsWith("## 5. API Contracts", text, StringComparison.Ordinal);
        Assert.Contains("# not a heading", text, StringComparison.Ordinal);
        Assert.EndsWith("Codes.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR628_A_section_ends_at_the_next_heading_of_its_level() =>
        Assert.Equal("### Invoices\n`GET /api/invoices`", Index.SectionText(Assert.Single(Index.FindHeadings("Invoices"))));

    [Fact]
    public void FR628_Requirements_have_ids_titles_and_tags()
    {
        Assert.Equal(["FR-1", "FR-2", "FR-3", "FR-4"], Index.Requirements.Select(r => r.Id));
        Assert.Equal(["List invoices", "Create an invoice", "Export", "Delete"], Index.Requirements.Select(r => r.Title));
        Assert.Equal([RequirementTag.New], Index.Requirements[1].Tags);
    }

    [Fact]
    public void FR628_A_requirement_has_its_full_text_even_when_a_line_starts_with_another_id()
    {
        var two = Index.FindRequirement("fr-02")!;

        Assert.StartsWith("#### FR-2 [new] Create an invoice\nFR-1 shows it afterwards.", two.Text, StringComparison.Ordinal);
        Assert.EndsWith("then I see an error.", two.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("FR-3", two.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("afterwards", Index.FindRequirement("FR-1")!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR628_Acceptance_criteria_are_listed_per_requirement()
    {
        Assert.Equal(
            ["Given a customer, when I save,\nthen the invoice is stored.", "Given no customer, when I save, then I see an error."],
            Index.FindRequirement("FR-2")!.AcceptanceCriteria);
        Assert.StartsWith("Given invoices, when I export", Assert.Single(Index.FindRequirement("FR-3")!.AcceptanceCriteria), StringComparison.Ordinal);
        Assert.Empty(Index.FindRequirement("FR-4")!.AcceptanceCriteria);
    }

    [Fact]
    public void FR628_A_list_requirement_keeps_its_nested_items_and_stops_at_the_next_one()
    {
        var three = Index.FindRequirement("FR-3")!.Text;

        Assert.EndsWith("UTF-8 with a header row.", three, StringComparison.Ordinal);
        Assert.DoesNotContain("FR-4", three, StringComparison.Ordinal);
    }

    [Fact]
    public void FR628_The_rendered_index_lists_every_heading_and_requirement_but_no_text()
    {
        Assert.Equal(
            """
            - 1. Overview
            - 2. Functional Requirements
              - Billing
                - FR-1 [unchanged]: List invoices
                - FR-2 [new]: Create an invoice
                  - Acceptance criteria
              - Other
                - FR-3: Export
                - FR-4: Delete
            - 5. API Contracts
              - Invoices
              - Errors
            """.ReplaceLineEndings("\n"),
            Index.Render());
    }

    [Fact]
    public void FR628_Repeated_headings_get_their_own_keys_and_repeated_ids_keep_every_text()
    {
        var index = SpecificationIndex.Parse("## Rules\nA\n## Rules\nB\n## Rules 2\nC\n## Functional Requirements\n- FR-1 One\n- FR-2 Two\n- FR-1 One again");

        Assert.Equal(["rules", "rules-2", "rules-2-2", "functional-requirements"], index.Headings.Select(h => h.Key));
        Assert.Equal(2, index.FindHeadings("Rules").Count);
        Assert.Contains("- Rules (key: rules-2)", index.Render(), StringComparison.Ordinal);
        Assert.Equal("- FR-1 One\n\n- FR-1 One again", index.FindRequirement("FR-1")!.Text);
    }

    [Theory]
    [InlineData("## FR-1 First\nText\n## FR-2 Second")]
    [InlineData("## Functional Requirements\n\n## FR-1 First\nText\n## FR-2 Second")]
    public void FR628_Requirements_outside_the_usual_section_are_still_found(string spec) =>
        Assert.Equal(["FR-1", "FR-2"], SpecificationIndex.Parse(spec).Requirements.Select(r => r.Id));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Just prose.\r\nNo headings.")]
    [InlineData("#\n##\n#NoSpace\n```\n## Never closed")]
    public void FR628_A_document_without_headings_gives_an_empty_index(string? spec)
    {
        var index = SpecificationIndex.Parse(spec);

        Assert.Empty(index.Headings);
        Assert.Empty(index.Requirements);
        Assert.Equal(string.Empty, index.Render());
        Assert.Empty(index.FindHeadings(" "));
        Assert.Null(index.FindRequirement("Overview"));
    }

    [Fact]
    public void FR628_A_long_requirement_line_is_shortened_in_the_index()
    {
        var index = SpecificationIndex.Parse("- **FR-1** " + string.Concat(Enumerable.Repeat("word ", 100)));

        Assert.InRange(index.Requirements[0].Title.Length, 80, SpecificationIndex.MaxTitleLength);
        Assert.EndsWith("word…", index.Requirements[0].Title, StringComparison.Ordinal);
    }
}
