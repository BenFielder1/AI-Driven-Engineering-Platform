using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-618 (1.1.0 M129, §4.129): template rules. Every row of §4.129's table verbatim; <c>name_index</c>; nesting, size, item
/// and output limits; Markdown escaping, <c>md()</c> without raw HTML and the link schemes kept; standalone block lines;
/// <c>FORMULA_SYNTAX</c> (with its position) when saved and <c>RENDER_FAILED</c> at run time.
/// </summary>
public sealed class RenderRuleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A template rule with inputs <paramref name="inputs"/> (each read from an artefact of the same name).</summary>
    private static string Definition(string template, string format = "text", string[]? inputs = null, string? let = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["inputs"] = (inputs ?? []).ToDictionary(i => i, i => (object)new Dictionary<string, string> { ["artifact"] = i }),
            ["let"] = let is null ? null : JsonDocument.Parse(let).RootElement,
            ["format"] = format,
            ["template"] = template,
        }.Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value));

    private static RuleParseResult Parse(string template, string format = "text", string[]? inputs = null, string? let = null) =>
        RuleParser.Parse("doc", UserPackRuleType.Render, Definition(template, format, inputs, let));

    private static RenderRule Rule(string template, string format = "text", string[]? inputs = null, string? let = null)
    {
        var parsed = Parse(template, format, inputs, let);
        Assert.True(parsed.IsValid, string.Join(" | ", parsed.Diagnostics));
        return Assert.IsType<RenderRule>(parsed.Rule);
    }

    private static RenderRuleResult Render(RenderRule rule, string inputsJson = "{}")
    {
        using var document = JsonDocument.Parse(inputsJson);
        return RenderRuleEvaluator.Evaluate(rule, document.RootElement.Clone(), null, Ct);
    }

    private static string Output(string template, string inputsJson, string format = "text", params string[] inputs)
    {
        var result = Render(Rule(template, format, inputs), inputsJson);
        Assert.True(result.Completed, result.Message);
        return result.Output!;
    }

    [Fact]
    public void FR618_4_129_row_1_inserts_a_value() =>
        Assert.Equal("Hi Sam", Output("Hi {{ name }}", """{ "name": "Sam" }""", "text", "name"));

    [Fact]
    public void FR618_4_129_row_2_each_writes_every_item() =>
        Assert.Equal("- a\n- b\n", Output("{{#each xs as x}}- {{ x }}\n{{/each}}", """{ "xs": ["a", "b"] }""", "text", "xs"));

    [Fact]
    public void FR618_4_129_row_3_if_else() =>
        Assert.Equal("few", Output("{{#if n > 3}}many{{else}}few{{/if}}", """{ "n": 2 }""", "text", "n"));

    [Fact]
    public void FR618_4_129_row_4_markdown_escapes_control_characters_and_HTML() =>
        Assert.Equal("\\*x\\* &lt;b&gt;", Output("{{ t }}", """{ "t": "*x* <b>" }""", "markdown", "t"));

    [Fact]
    public void FR618_4_129_row_5_a_map_is_RENDER_FAILED()
    {
        var result = Render(Rule("{{ m }}", inputs: ["m"]), """{ "m": { "a": 1 } }""");

        Assert.False(result.Completed);
        Assert.Equal(EngineErrorCodes.RenderFailed, result.ErrorCode);
        Assert.StartsWith("doc: RENDER_FAILED: ", result.Message, StringComparison.Ordinal);
        Assert.Null(result.Output);
    }

    [Fact]
    public void FR618_4_129_row_6_an_unclosed_block_is_FORMULA_SYNTAX_with_its_position()
    {
        var parsed = Parse("{{#if x}}", inputs: ["x"]);

        var problem = Assert.Single(parsed.Diagnostics);
        Assert.Equal((FormulaErrorCodes.Syntax, "template", 0), (problem.Code, problem.Path, problem.Position));
    }

    [Fact]
    public void FR618_a_list_is_RENDER_FAILED_and_null_inserts_nothing()
    {
        Assert.Equal("[]", Output("[{{ v }}]", """{ "v": null }""", "text", "v"));
        Assert.Equal(EngineErrorCodes.RenderFailed, Render(Rule("{{ v }}", inputs: ["v"]), """{ "v": [1] }""").ErrorCode);
    }

    [Fact]
    public void FR618_numbers_and_booleans_are_written_plainly() =>
        Assert.Equal("1.5 true 3", Output("{{ a }} {{ b }} {{ c }}", """{ "a": 1.50, "b": true, "c": 3 }""", "text", "a", "b", "c"));

    [Fact]
    public void FR618_name_index_counts_from_0_and_each_else_runs_for_an_empty_list()
    {
        Assert.Equal("0:a 1:b ", Output("{{#each xs as x}}{{ x_index }}:{{ x }} {{/each}}", """{ "xs": ["a", "b"] }""", "text", "xs"));
        Assert.Equal("none", Output("{{#each xs as x}}{{ x }}{{else}}none{{/each}}", """{ "xs": [] }""", "text", "xs"));
        Assert.Equal("none", Output("{{#each xs as x}}{{ x }}{{else}}none{{/each}}", """{ "xs": null }""", "text", "xs"));
    }

    [Fact]
    public void FR618_let_names_are_read_by_the_template()
    {
        var rule = Rule("{{ total }}", inputs: ["xs"], let: """[{ "name": "total", "formula": "sum(xs)" }]""");

        Assert.Equal("6", Render(rule, """{ "xs": [1, 2, 3] }""").Output);
    }

    [Fact]
    public void FR618_an_if_condition_that_isnt_a_boolean_is_RENDER_FAILED_and_null_takes_else()
    {
        Assert.Equal("no", Output("{{#if x}}yes{{else}}no{{/if}}", """{ "x": null }""", "text", "x"));
        Assert.Equal(EngineErrorCodes.RenderFailed, Render(Rule("{{#if x}}yes{{/if}}", inputs: ["x"]), """{ "x": "yes" }""").ErrorCode);
    }

    [Fact]
    public void FR618_a_block_tag_alone_on_its_line_leaves_no_blank_line()
    {
        const string Template = "# Items\n{{#each xs as x}}\n- {{ x }}\n{{/each}}\nEnd\n";

        Assert.Equal("# Items\n- a\n- b\nEnd\n", Output(Template, """{ "xs": ["a", "b"] }""", "text", "xs"));
    }

    [Fact]
    public void FR618_standalone_if_and_else_lines_leave_no_blank_line()
    {
        const string Template = "A\n  {{#if ok}}\nyes\n  {{else}}\nno\n  {{/if}}\nB";

        Assert.Equal("A\nyes\nB", Output(Template, """{ "ok": true }""", "text", "ok"));
        Assert.Equal("A\nno\nB", Output(Template, """{ "ok": false }""", "text", "ok"));
    }

    [Fact]
    public void FR618_blocks_nest_up_to_8_deep_and_9_is_FORMULA_LIMIT()
    {
        static string Nested(int depth) => string.Concat(Enumerable.Repeat("{{#if ok}}", depth)) + "x" + string.Concat(Enumerable.Repeat("{{/if}}", depth));

        Assert.Equal("x", Output(Nested(8), """{ "ok": true }""", "text", "ok"));
        var problem = Assert.Single(Parse(Nested(9), inputs: ["ok"]).Diagnostics);
        Assert.Equal(FormulaErrorCodes.Limit, problem.Code);
    }

    [Fact]
    public void FR618_a_template_is_at_most_60000_characters()
    {
        Assert.True(Parse(new string('a', RenderTemplate.MaxLength)).IsValid);
        var problem = Assert.Single(Parse(new string('a', RenderTemplate.MaxLength + 1)).Diagnostics);
        Assert.Equal((FormulaErrorCodes.Limit, "template"), (problem.Code, problem.Path));
    }

    [Fact]
    public void FR618_each_takes_at_most_10000_items()
    {
        var rule = Rule("{{#each xs as x}}.{{/each}}", inputs: ["xs"]);

        var fits = Render(rule, $$"""{ "xs": [{{string.Join(",", Enumerable.Repeat("1", 10_000))}}] }""");
        Assert.True(fits.Completed, fits.Message);
        Assert.Equal(new string('.', 10_000), fits.Output);
        var over = Render(rule, $$"""{ "xs": [{{string.Join(",", Enumerable.Repeat("1", 10_001))}}] }""");
        Assert.Equal((EngineErrorCodes.RenderFailed, true), (over.ErrorCode, over.LimitHit));
    }

    [Fact]
    public void FR618_the_output_is_at_most_1_MB()
    {
        var rule = Rule("{{#each xs as x}}{{ big }}{{/each}}", inputs: ["xs", "big"]);
        var big = new string('a', 200_000);

        var fits = Render(rule, $$"""{ "xs": [1, 2, 3, 4, 5], "big": "{{big}}" }""");
        var over = Render(rule, $$"""{ "xs": [1, 2, 3, 4, 5, 6], "big": "{{big}}" }""");

        Assert.True(fits.Completed, fits.Message);
        Assert.Equal((EngineErrorCodes.RenderFailed, true), (over.ErrorCode, over.LimitHit));
    }

    [Fact]
    public void FR618_markdown_inserted_text_has_line_breaks_as_spaces_and_list_markers_escaped()
    {
        Assert.Equal("a b c", Output("{{ t }}", """{ "t": "a\nb\r\nc" }""", "markdown", "t"));
        Assert.Equal("\\# Title \\[x\\](y)", Output("{{ t }}", """{ "t": "# Title [x](y)" }""", "markdown", "t"));
        Assert.Equal("\\- item", Output("{{ t }}", """{ "t": "- item" }""", "markdown", "t"));
        Assert.Equal("1\\. first", Output("{{ t }}", """{ "t": "1. first" }""", "markdown", "t"));
        Assert.Equal("0.4 -2", Output("{{ a }} {{ b }}", """{ "a": 0.4, "b": -2 }""", "markdown", "a", "b"));
    }

    [Fact]
    public void FR618_text_format_inserts_text_unescaped() =>
        Assert.Equal("*x* <b>", Output("{{ t }}", """{ "t": "*x* <b>" }""", "text", "t"));

    [Fact]
    public void FR618_md_inserts_Markdown_as_it_is_without_raw_HTML() =>
        Assert.Equal("**bold** &lt;script>x&lt;/script>", Output("{{ md(t) }}", """{ "t": "**bold** <script>x</script>" }""", "markdown", "t"));

    [Fact]
    public void FR618_links_keep_only_https_http_and_mailto()
    {
        const string Links = "[a](https://a.test) [b](http://b.test) [c](mailto:c@c.test) [d](javascript:alert(1)) [e](JaVaScRiPt:x) [f](data:text/html,x)";

        var output = Output("{{ md(t) }}", JsonSerializer.Serialize(new { t = Links }), "markdown", "t");

        Assert.Contains("[a](https://a.test)", output, StringComparison.Ordinal);
        Assert.Contains("[b](http://b.test)", output, StringComparison.Ordinal);
        Assert.Contains("[c](mailto:c@c.test)", output, StringComparison.Ordinal);
        Assert.DoesNotContain("javascript", output, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data:", output, StringComparison.Ordinal);
    }

    public static TheoryData<string> DangerousLinks => new()
    {
        "[a [b] c](javascript:alert(1))",
        "[x](javascript:a((1)))",
        "[![i](https://ok.test/i.png)](javascript:alert(1))",
        "[a]:\njavascript:alert(1)\n\n[t][a]",
        "[e](JaVaScRiPt:alert(1))",
        "[e](java\tscript:alert(1))",
        "[e](java&#115;cript:alert(1))",
        "[e](java&#x73;cript&#58;alert(1))",
        "[e](javascript&colon;alert(1))",
        "[e](&#106avascript:alert(1))",
        "[e](%6Aavascript:alert(1))",
        "[e](java\\script:alert(1))",
        "[e](vbscript:msgbox(1))",
        "[e](data:text/html;base64,PHNjcmlwdD4=)",
        "[a]: <javascript:alert(1)>\n\n[t][a]",
    };

    /// <summary>A browser's reading of a link destination: entities and escapes decoded, tab/newline dropped, lower case.</summary>
    private static bool RunsScript(string output)
    {
        // Numeric entities without their ';' decode too, as browsers read them.
        var terminated = System.Text.RegularExpressions.Regex.Replace(output, "(&#[0-9]+(?![0-9;])|&#[xX][0-9a-fA-F]+(?![0-9a-fA-F;]))", "$1;");
        var decoded = System.Net.WebUtility.HtmlDecode(terminated.Replace("&colon;", ":", StringComparison.Ordinal))
            .Replace("\\", string.Empty, StringComparison.Ordinal)
            .Replace("\t", string.Empty, StringComparison.Ordinal)
            .Replace("\n", string.Empty, StringComparison.Ordinal)
            .Replace("%6A", "j", StringComparison.OrdinalIgnoreCase)
            .ToLowerInvariant();
        return decoded.Contains("javascript:", StringComparison.Ordinal) || decoded.Contains("vbscript:", StringComparison.Ordinal)
            || decoded.Contains("data:", StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(DangerousLinks))]
    public void FR618_md_output_never_keeps_a_script_or_data_link_in_any_CommonMark_form(string markdown)
    {
        var output = Output("{{ md(t) }}", JsonSerializer.Serialize(new { t = markdown }), "markdown", "t");

        Assert.True(RunsScript(markdown));
        Assert.False(RunsScript(output), output);
    }

    [Fact]
    public void FR618_a_broken_scheme_only_gains_an_invisible_character()
    {
        var output = RenderMarkdown.NeutraliseSchemes("see javascript:x and https://ok.test");

        Assert.Equal("see javascript" + RenderMarkdown.SchemeBreak + ":x and https://ok.test", output);
    }

    [Fact]
    public void FR618_a_text_document_written_as_Markdown_has_no_raw_HTML_or_script_links() =>
        Assert.Equal("&lt;b> [x](https://a.test) y", RenderMarkdown.Safe("<b> [x](https://a.test) [y](javascript:z)"));

    [Fact]
    public void FR618_an_unknown_name_is_FORMULA_UNKNOWN_NAME_and_a_bad_formula_FORMULA_SYNTAX_when_saved()
    {
        Assert.Contains(Parse("{{ nope }}").Diagnostics, d => d.Code == FormulaErrorCodes.UnknownName);
        Assert.Contains(Parse("ab {{ 1 + }}").Diagnostics, d => d.Code == FormulaErrorCodes.Syntax && d.Position >= 3);
    }

    [Fact]
    public void FR618_mismatched_and_stray_tags_are_FORMULA_SYNTAX()
    {
        Assert.Equal(FormulaErrorCodes.Syntax, Assert.Single(Parse("{{#if ok}}x{{/each}}", inputs: ["ok"]).Diagnostics).Code);
        Assert.Equal(FormulaErrorCodes.Syntax, Assert.Single(Parse("x{{/if}}").Diagnostics).Code);
        Assert.Equal(FormulaErrorCodes.Syntax, Assert.Single(Parse("{{else}}").Diagnostics).Code);
        Assert.Equal(FormulaErrorCodes.Syntax, Assert.Single(Parse("{{ x").Diagnostics).Code);
    }

    [Fact]
    public void FR618_format_and_template_are_required()
    {
        var parsed = RuleParser.Parse("doc", UserPackRuleType.Render, """{ "inputs": {} }""");

        Assert.Contains(parsed.Diagnostics, d => d.Path == "format");
        Assert.Contains(parsed.Diagnostics, d => d.Path == "template");
        Assert.Contains(RuleParser.Parse("doc", UserPackRuleType.Render, """{ "format": "html", "template": "x" }""").Diagnostics, d => d.Path == "format");
    }

    [Fact]
    public void FR618_the_rule_step_budget_stops_a_runaway_template()
    {
        // 10,000 items each building a 1,000-item list: far past the step budget or the work limit.
        var rule = Rule("{{#each xs as x}}{{ size(range(1000)) }}{{/each}}", inputs: ["xs"]);

        var result = Render(rule, $$"""{ "xs": [{{string.Join(",", Enumerable.Repeat("1", 10_000))}}] }""");

        Assert.Equal((EngineErrorCodes.RenderFailed, true), (result.ErrorCode, result.LimitHit));
    }
}
