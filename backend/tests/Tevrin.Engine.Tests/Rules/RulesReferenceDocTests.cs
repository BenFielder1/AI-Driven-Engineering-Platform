using System.Runtime.CompilerServices;
using System.Text;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-520 (1.0.0 M94): <c>docs/reference/rules.md</c> is generated from the engine's own catalogue metadata
/// (<see cref="CheckKinds.All"/>, <see cref="FormulaCatalogue.Functions"/>, <see cref="FormulaCatalogue.Macros"/>), the same
/// metadata <c>GET /api/rules/catalogue</c> returns. CI runs this test, so a check kind or function added without
/// regenerating the page fails the build. To regenerate after an intended change, run the engine tests with
/// <c>UPDATE_RULES_DOC=1</c> (for example <c>UPDATE_RULES_DOC=1 dotnet test --project tests/Tevrin.Engine.Tests</c> from
/// <c>backend/</c>) and commit the page.
/// </summary>
public sealed class RulesReferenceDocTests
{
    private const string UpdateVariable = "UPDATE_RULES_DOC";

    [Fact]
    public void FR520_docs_reference_rules_md_is_generated_from_the_catalogue()
    {
        var expected = RulesReferenceDoc.Render();
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            File.WriteAllText(CommittedPath(), expected, new UTF8Encoding(false));
            return;
        }

        var path = Path.Combine(AppContext.BaseDirectory, "Docs", "rules.md");
        Assert.True(File.Exists(path), $"docs/reference/rules.md is missing: run the engine tests with {UpdateVariable}=1.");
        var committed = File.ReadAllText(path).ReplaceLineEndings("\n");
        Assert.True(
            string.Equals(expected, committed, StringComparison.Ordinal),
            $"docs/reference/rules.md is stale: the catalogue changed. Run the engine tests with {UpdateVariable}=1 and commit the page.");
    }

    [Fact]
    public void FR520_the_page_names_every_check_kind_function_and_macro()
    {
        var page = RulesReferenceDoc.Render();

        Assert.All(CheckKinds.All, k => Assert.Contains($"### `{k.Name}`", page, StringComparison.Ordinal));
        Assert.All(FormulaCatalogue.Functions, f => Assert.Contains($"#### `{f.Name}`", page, StringComparison.Ordinal));
        Assert.All(FormulaCatalogue.Macros, m => Assert.Contains($"#### `{m.Name}`", page, StringComparison.Ordinal));
    }

    [Fact]
    public void FR520_a_catalogue_change_changes_the_page()
    {
        // What the CI check relies on: the page is a function of the metadata, so a new function changes it.
        var page = RulesReferenceDoc.Render();
        var extra = new FormulaFunctionInfo("triple", FormulaCatalogue.NumbersGroup, "triple(x)", [new("x", "number", "A number.")], "number", "Three times x.", "triple(2)", "6");

        var withExtra = RulesReferenceDoc.Render(CheckKinds.All, [.. FormulaCatalogue.Functions, extra], FormulaCatalogue.Macros);

        Assert.NotEqual(page, withExtra);
        Assert.Contains("#### `triple`", withExtra, StringComparison.Ordinal);
    }

    private static string CommittedPath([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "..", "..", "docs", "reference", "rules.md"));
}

/// <summary>FR-520: the Markdown of <c>docs/reference/rules.md</c>, from the catalogue metadata.</summary>
internal static class RulesReferenceDoc
{
    public static string Render() => Render(CheckKinds.All, FormulaCatalogue.Functions, FormulaCatalogue.Macros);

    public static string Render(
        IReadOnlyList<CheckKindInfo> kinds, IReadOnlyList<FormulaFunctionInfo> functions, IReadOnlyList<FormulaFunctionInfo> macros)
    {
        var md = new StringBuilder();
        md.Append("---\ntitle: Rules and formulas\nparent: Reference\nnav_order: 8\n---\n\n");
        md.Append("{% raw %}\n");
        md.Append("<!-- Generated from the engine's catalogue (CheckKinds, FormulaCatalogue) by RulesReferenceDocTests in\n");
        md.Append("     backend/tests/Tevrin.Engine.Tests. Don't edit by hand: run the engine tests with UPDATE_RULES_DOC=1. -->\n\n");
        md.Append("# Rules and formulas\n\n");
        md.Append("A user pack's rules (FR-513) check an agent's output, or a run's artefacts, with an ordered list of checks. ");
        md.Append("Each check is one of the kinds below, and its parameters are formulas: expressions in the engine's formula ");
        md.Append("language that may call only the functions and macros listed here. `GET /api/rules/catalogue` returns the same ");
        md.Append("catalogue, and the Rules page uses it for completion and help.\n\n");

        md.Append("## Check kinds\n\n");
        md.Append("Every check has `kind`, an optional `id` (a finding reads `<id>: <message>`), an optional `when` (the check is ");
        md.Append("skipped unless it is true) and a `message`. In a message, `{name}` inserts a formula's value or one of the ");
        md.Append("kind's message values.\n\n");
        foreach (var kind in kinds)
        {
            md.Append("### `").Append(kind.Name).Append("`\n\n");
            md.Append("Finds something when ").Append(kind.FindingWhen).Append(".\n\n");
            md.Append("| Parameter | Written as | Required | Per item | Description |\n| --- | --- | --- | --- | --- |\n");
            foreach (var p in kind.Parameters)
            {
                md.Append("| `").Append(Cell(p.Name)).Append("` | ").Append(Written(p.Type)).Append(" | ")
                    .Append(p.Required ? "yes" : "no").Append(" | ").Append(p.PerItem ? "yes" : "no").Append(" | ")
                    .Append(Cell(p.Description)).Append(" |\n");
            }

            md.Append('\n');
            if (kind.MessageValues.Count > 0)
            {
                md.Append("Message values: ").Append(string.Join(", ", kind.MessageValues.Select(v => "`{" + v + "}`"))).Append(".\n\n");
            }

            md.Append("Example:\n\n```yaml\n").Append(kind.Example).Append("\n```\n\n");
            md.Append("finds `").Append(kind.ExampleFinding).Append("`.\n\n");
        }

        md.Append("## Functions\n\n");
        md.Append("A formula calls only these functions. A function's behaviour never changes once released: a different ");
        md.Append("behaviour is a new name. Each example is checked by the engine's tests.\n\n");
        foreach (var group in functions.GroupBy(f => f.Group, StringComparer.Ordinal))
        {
            md.Append("### ").Append(group.Key).Append("\n\n");
            foreach (var function in group)
            {
                Function(md, function);
            }
        }

        md.Append("## Macros\n\n");
        md.Append("The list macros are written after a list: `list.macro(x, expression)`, with `x` naming each item.\n\n");
        foreach (var macro in macros)
        {
            Function(md, macro);
        }

        md.Append(RuleTypes);
        md.Append("{% endraw %}\n");
        return md.ToString();
    }

    /// <summary>FR-618, FR-619, FR-620 (1.1.0): the inputs every rule may declare, template rules, and the data source and
    /// computation additions. Kept here, beside the catalogue, so the page is generated in one place.</summary>
    private const string RuleTypes = """
        ## Rule inputs

        Every rule type declares `inputs`, each a name the formulas read:

        | Input | Value |
        | --- | --- |
        | `output` | The stage's own output. |
        | `{ artifact: <key> }` | The run's current version of the artefact (`optional: true` allows none). |
        | `{ parse_error: <key> }` | `null` when the artefact's current version is a JSON object (or there is none), else why not: `"<key> is empty."`, `"<key> is not valid JSON: …"` or `"<key> is not a JSON object."` (1.1.0). |
        | `{ from_runs: { pipeline, artifact, window, … } }` | The artefact's final version from the project's earlier runs of the pipeline within the window, newest first, at most 1,000 runs (below). |
        | `{ fetch: <key> }` | A computation only: the output of data source `<key>`, run first with the computation's inputs (1.1.0, below). |

        `from_runs` takes `status` (one run status, default `completed`, which includes vetoed runs) or, from 1.1.0, `statuses`: a list of `completed` (completed, not vetoed), `vetoed`, `failed`, `cancelled` and `active` (not ended). With `statuses` a run is placed in the window by its completion, or by its start while it hasn't ended, and each item also has `runId`, `startedAt`, `completedAt` (`null` while active) and `status`. `anchor: run_start` measures the window back from the current run's start, and ends it there, so the list doesn't change as the run goes on; the default is `anchor: now`. `with_outcomes: true` adds each run's declared outcome scores. `current_only: true` takes each run's newest version of the artifact that is still current (not rejected, invalidated or corrupted); by default it is the newest version that isn't superseded.

        ```yaml
        inputs:
          past: { from_runs: { pipeline: job-application, artifact: job_posting, window: 30d, statuses: [completed, vetoed], anchor: run_start } }
        ```

        ## Template rules

        A `render` rule (1.1.0) writes a document: `inputs`, optional `let` (named formulas, in order), `format` (`markdown` or `text`) and `template`. A stage names it with `render: <key>`, and its output artefact is Markdown.

        - `{{ formula }}` inserts a value: a string as it is, a number without trailing zeros, `true` or `false`; `null` inserts nothing; a list or map is an error.
        - `{{#if formula}} … {{else}} … {{/if}}`: the condition is `true`, or `false`/`null` for the `else` part; anything else is an error.
        - `{{#each formula as name}} … {{else}} … {{/each}}` goes through a list (`null` is empty; the `else` part runs for an empty list); inside it `name_index` counts from 0.
        - Blocks nest up to 8 deep. A block tag alone on its line leaves no blank line.
        - In `markdown`, inserted text has Markdown control characters backslash-escaped, `&`, `<` and `>` as entities, and line breaks as spaces. `{{ md(formula) }}` inserts Markdown as it is, without raw HTML. In the whole document a link keeps only `https`, `http` and `mailto`; any other link keeps its text only, and a `javascript:`, `vbscript:` or `data:` scheme left anywhere is broken.
        - A `text` template inserts values as they are; written into a Markdown artefact by a stage, it has no raw HTML and the same link rules.
        - Limits: the template is at most 60,000 characters, the document at most 1 MB, 1,000,000 steps, 10,000 items per `each`. There are no includes, user functions or I/O.
        - A template that doesn't parse is `FORMULA_SYNTAX` (with its position) when saved; one that can't be filled in is `RENDER_FAILED` at run time, and the stage fails.

        | Template | Inputs | Output |
        | --- | --- | --- |
        | `Hi {{ name }}` | `name = "Sam"` | `Hi Sam` |
        | `{{#each xs as x}}- {{ x }}\n{{/each}}` | `xs = ["a", "b"]` | `- a\n- b\n` |
        | `{{#if n > 3}}many{{else}}few{{/if}}` | `n = 2` | `few` |
        | `{{ t }}` (markdown) | `t = "*x* <b>"` | `\*x\* &lt;b&gt;` |
        | `{{ m }}` | `m = { "a": 1 }` | `RENDER_FAILED` |
        | `{{#if x}}` | | `FORMULA_SYNTAX` (block not closed) |

        ## Data sources and computations

        A check rule's checks share 1,000,000 steps (1.1.0); the 10,000,000-unit work limit still applies.

        A data source (`fetch`) sends its `requests` in order to its `base`, a fixed `https://` host. From 1.1.0:

        - A request may have its own `base`, another fixed host, so one data source can reach several hosts.
        - A request may have a `fallback: { path, params?, headers?, not_found?, base? }`, sent instead when the request answers one of its `not_found` statuses; the fallback's response takes the request's name, and a fallback without a `base` goes where the request goes. Only the fallback's own `not_found` then means "not found".
        - `fail_when: { when, message, error? }` is checked after the requests, over the inputs and every response: when `when` is true the stage fails with the message, as `FETCH_UNAVAILABLE` (`error: unavailable`, the default) or `FETCH_NOT_FOUND` (`error: not_found`). `fail_when` may also be a list of 1 to 5 of them, checked in order: the first whose `when` is true fails the stage, with its own message and error.

        ```yaml
        requests:
          - name: market
            path: /markets/{slug}
            params: { slug: question.slug }
            not_found: [404]
            fallback: { path: /events/{slug}, params: { slug: question.slug }, not_found: [404] }
          - name: book
            base: https://clob.example.com
            path: /book/{id}
            params: { id: market.id }
        fail_when: { when: 'market.closed == true', message: "{question.slug} has closed", error: not_found }
        ```

        A computation (`compute`) may name up to 3 data sources as inputs, `name: { fetch: <key> }` (1.1.0). Each runs first, in order, with the computation's inputs (so every input the data source declares must be declared the same way by the computation), and its output becomes the input's value. A data source that fails fails the stage with its error. In a follow-up stage, `wait_when` then waits, and the next follow-up asks the data source again.


        """;

    private static void Function(StringBuilder md, FormulaFunctionInfo function)
    {
        md.Append("#### `").Append(function.Name).Append("`\n\n");
        md.Append('`').Append(function.Signature).Append("` returns ").Append(function.Returns).Append(". ")
            .Append(function.Description).Append("\n\n");
        if (function.Parameters.Count > 0)
        {
            md.Append("| Parameter | Type | Optional | Description |\n| --- | --- | --- | --- |\n");
            foreach (var p in function.Parameters)
            {
                md.Append("| `").Append(Cell(p.Name)).Append("` | ").Append(Cell(p.Type)).Append(" | ")
                    .Append(p.Optional ? "yes" : "no").Append(" | ").Append(Cell(p.Description)).Append(" |\n");
            }

            md.Append('\n');
        }

        md.Append("Example: `").Append(function.Example).Append("` gives `").Append(function.ExampleResult).Append("`.\n\n");
    }

    private static string Written(CheckParameterType type) => type switch
    {
        CheckParameterType.Formula => "formula",
        CheckParameterType.Name => "name",
        CheckParameterType.Unit => "`characters`, `words` or `items`",
        _ => "`true` or `false`",
    };

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).ReplaceLineEndings(" ");
}
