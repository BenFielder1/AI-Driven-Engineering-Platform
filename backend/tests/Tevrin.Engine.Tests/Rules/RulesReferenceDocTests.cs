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

        md.Append("{% endraw %}\n");
        return md.ToString();
    }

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
