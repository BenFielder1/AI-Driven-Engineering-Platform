using Tevrin.Engine.Domain.Rules;
using static Tevrin.Engine.Tests.Rules.RuleTestHelpers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>FR-512, §4.119 (1.0.0 M94): each check kind, its parameters and edge cases, on the inputs <c>doc</c> and
/// <c>notes</c>.</summary>
public sealed class CheckKindTests
{
    private static IReadOnlyList<string> Find(string checksYaml, string doc, string notes = "null") =>
        Findings(Rule(Checks(checksYaml)), ("doc", doc), ("notes", notes));

    [Fact]
    public void FR512_require_finds_when_that_is_false_or_null_and_not_when_true()
    {
        const string Check = "  - { id: R1, kind: require, that: doc.ok, message: \"not ok\" }\n";

        Assert.Equal(["R1: not ok"], Find(Check, """{ "ok": false }"""));
        Assert.Equal(["R1: not ok"], Find(Check, "{}"));
        Assert.Empty(Find(Check, """{ "ok": true }"""));
    }

    [Fact]
    public void FR512_a_check_without_an_id_finds_its_message_alone()
    {
        Assert.Equal(["no title"], Find("  - { kind: require, that: 'size(doc.title) > 0', message: \"no title\" }\n", "{}"));
    }

    [Fact]
    public void FR512_when_skips_the_check_unless_it_is_true()
    {
        const string Check = "  - { id: R1, kind: require, when: doc.strict, that: 'false', message: \"strict\" }\n";

        Assert.Empty(Find(Check, """{ "strict": false }"""));
        Assert.Empty(Find(Check, "{}"));
        Assert.Equal(["R1: strict"], Find(Check, """{ "strict": true }"""));
    }

    [Fact]
    public void FR512_each_checks_every_item_passing_where_with_its_path()
    {
        const string Check = "  - { id: E1, kind: each, over: doc.items, as: i, where: 'i.n > 0', that: 'i.n < 10', message: \"{path} is {i.n}\" }\n";

        Assert.Equal(["E1: items[1] is 12", "E1: items[3] is 50"], Find(Check, """{ "items": [{ "n": 1 }, { "n": 12 }, { "n": -40 }, { "n": 50 }] }"""));
        Assert.Empty(Find(Check, "{}"));
    }

    [Fact]
    public void FR512_each_over_a_computed_list_names_items_by_index()
    {
        const string Check = "  - { id: E1, kind: each, over: 'doc.items.filter(x, x > 1)', as: i, that: 'i < 3', message: \"{path}\" }\n";

        Assert.Equal(["E1: [1]"], Find(Check, """{ "items": [1, 2, 5] }"""));
    }

    [Fact]
    public void FR512_each_path_keeps_indexes_and_fields_of_the_list_path()
    {
        const string Check = "  - { id: E1, kind: each, over: 'doc.roles[0].bullets', as: b, that: 'size(b) > 3', message: \"{path}\" }\n";

        Assert.Equal(["E1: roles[0].bullets[1]"], Find(Check, """{ "roles": [{ "bullets": ["long one", "no"] }] }"""));
    }

    [Fact]
    public void FR512_references_without_over_reports_each_missing_id_once_in_order()
    {
        const string Check = "  - { id: F1, kind: references, ids: doc.cited, in: 'notes.map(n, n.id)', message: \"{id} isn't known\" }\n";

        Assert.Equal(["F1: x isn't known", "F1: y isn't known"], Find(Check, """{ "cited": ["a", "x", "y", "x"] }""", """[{ "id": "a" }]"""));
        Assert.Empty(Find(Check, "{}", """[{ "id": "a" }]"""));
    }

    [Fact]
    public void FR512_unique_reports_each_repeated_value_once_with_its_count()
    {
        const string Check = "  - { id: U1, kind: unique, values: 'doc.map(r, r.id)', message: \"{value} is used {count} times\" }\n";

        Assert.Equal(["U1: r2 is used 3 times", "U1: r1 is used 2 times"],
            Find(Check, """[{ "id": "r2" }, { "id": "r1" }, { "id": "r2" }, { "id": "r3" }, { "id": "r1" }, { "id": "r2" }]"""));
    }

    [Fact]
    public void FR512_quote_in_source_checks_the_normalised_quote_its_length_and_the_source()
    {
        const string Check = "  - { id: N2, kind: quote_in_source, over: doc.facts, as: f, quote: f.quote, source: notes, min: 10, max: 40, message: \"{path}'s quote {reason} ({length})\" }\n";
        const string Notes = "\"The council voted 7–2 to approve the plan on Tuesday.\"";

        var found = Find(Check, """
            { "facts": [
              { "quote": "voted   7-2 to APPROVE" },
              { "quote": "short" },
              { "quote": "the council voted 7-2 to approve the plan on tuesday" },
              { "quote": "voted 9-0 to approve" } ] }
            """, Notes);

        Assert.Equal(
            [
                "N2: facts[1]'s quote is shorter than 10 characters (5)",
                "N2: facts[2]'s quote is longer than 40 characters (52)",
                "N2: facts[3]'s quote isn't in the source (20)",
            ],
            found);
    }

    [Fact]
    public void FR512_numbers_grounded_reports_each_unsupported_value_once_as_written()
    {
        const string Check = "  - { id: G1, kind: numbers_grounded, over: doc.lines, as: l, text: l.text, sources: '[notes, 3]', message: \"{path} states {value}\" }\n";

        var found = Find(Check, """{ "lines": [{ "text": "1,200 users, 3 teams, 1200 again and 15% more, 15 times" }] }""", "\"We have 1,200 users\"");

        Assert.Equal(["G1: lines[0] states 15"], found);
    }

    [Fact]
    public void FR512_numbers_grounded_skips_windows_and_allows_absolute_values_when_asked()
    {
        const string Plain = "  - { id: G1, kind: numbers_grounded, over: doc.lines, as: l, text: l.text, sources: '[-2.8]', message: \"{value}\" }\n";
        const string Lenient = "  - { id: G1, kind: numbers_grounded, over: doc.lines, as: l, text: l.text, sources: '[-2.8]', skip_windows: true, allow_absolute: true, message: \"{value}\" }\n";
        const string Doc = """{ "lines": [{ "text": "It fell 2.8% over a 30-day window" }] }""";

        Assert.Equal(["G1: 2.8", "G1: 30"], Find(Plain, Doc));
        Assert.Empty(Find(Lenient, Doc));
    }

    [Fact]
    public void FR512_banned_phrases_finds_whole_words_ignoring_case_per_text_then_phrase()
    {
        const string Check = "  - { id: B1, kind: banned_phrases, texts: 'doc.lines', phrases: '[\"game-changer\", \"unlock\"]', message: \"{path} says {phrase}\" }\n";

        var found = Find(Check, """{ "lines": ["A Game-Changer!", "unlocked value", "Unlock the game-changer"] }""");

        Assert.Equal(["B1: lines[0] says game-changer", "B1: lines[2] says game-changer", "B1: lines[2] says unlock"], found);
    }

    [Fact]
    public void FR512_length_counts_characters_words_or_items_within_min_and_max()
    {
        Assert.Equal(["L1: 11 of 5"], Find("  - { id: L1, kind: length, value: doc.t, unit: characters, max: 5, message: \"{length} of {max}\" }\n", """{ "t": "hello world" }"""));
        Assert.Equal(["L2: 2 words, at least 3"], Find("  - { id: L2, kind: length, value: doc.t, unit: words, min: 3, message: \"{length} words, at least {min}\" }\n", """{ "t": "hello world" }"""));
        Assert.Empty(Find("  - { id: L3, kind: length, value: doc.l, unit: items, min: 1, max: 3, message: \"x\" }\n", """{ "l": [1, 2] }"""));
        Assert.Equal(["L3: 0"], Find("  - { id: L3, kind: length, value: doc.l, unit: items, min: 1, message: \"{length}\" }\n", "{}"));
    }

    [Fact]
    public void FR512_findings_come_in_check_order_then_document_order()
    {
        const string Checks = """
              - { id: A, kind: each, over: doc.items, as: i, that: 'i > 0', message: "{path}" }
              - { id: B, kind: require, that: 'size(doc.items) < 2', message: "too many" }
              - { id: C, kind: each, over: doc.items, as: i, that: 'i < 5', message: "{path}" }

            """;

        Assert.Equal(["A: items[0]", "A: items[2]", "B: too many", "C: items[1]"], Find(Checks, """{ "items": [-1, 9, -3] }"""));
    }

    [Fact]
    public void FR512_message_values_format_numbers_without_trailing_zeros_and_braces_escape()
    {
        Assert.Equal(["R1: {0.5} of 2.25"], Find("  - { id: R1, kind: require, that: 'false', message: \"{{{doc.a}}} of {doc.b}\" }\n", """{ "a": 0.50, "b": 2.250 }"""));
    }

    [Fact]
    public void FR512_every_kind_has_catalogue_metadata()
    {
        Assert.Equal(Enum.GetValues<CheckKind>(), CheckKinds.All.Select(k => k.Kind));
        Assert.Equal(
            ["require", "each", "references", "unique", "quote_in_source", "numbers_grounded", "banned_phrases", "length"],
            CheckKinds.All.Select(k => k.Name));
        Assert.All(CheckKinds.All, k => Assert.False(string.IsNullOrWhiteSpace(k.Example)));
    }
}
