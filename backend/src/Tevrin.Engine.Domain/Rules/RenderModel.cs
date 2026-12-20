using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>FR-618 (1.1.0, §4.129): how a template rule writes its document: <c>markdown</c> (inserted text escaped) or
/// <c>text</c> (inserted as is).</summary>
public enum RenderFormat
{
    Markdown = 0,
    Text = 1,
}

/// <summary>FR-618: a node of a parsed template.</summary>
public abstract record TemplateNode;

/// <summary>Literal template text, written as it is (after a standalone block tag's line is removed).</summary>
public sealed record TemplateText(string Text) : TemplateNode;

/// <summary><c>{{ formula }}</c>, or with <see cref="Markdown"/> <c>{{ md(formula) }}</c>: the value written at
/// <see cref="Position"/> (the tag's offset in the template).</summary>
public sealed record TemplateInsert(RuleFormula Formula, bool Markdown, int Position) : TemplateNode;

/// <summary><c>{{#if condition}} … {{else}} … {{/if}}</c>.</summary>
public sealed record TemplateIf(RuleFormula Condition, IReadOnlyList<TemplateNode> Then, IReadOnlyList<TemplateNode> Else, int Position) : TemplateNode;

/// <summary><c>{{#each list as name}} … {{else}} … {{/each}}</c>: <see cref="Body"/> once per item, with <c>name</c> the item
/// and <c>name_index</c> its index from 0; <see cref="Else"/> when the list is empty or <c>null</c>.</summary>
public sealed record TemplateEach(RuleFormula List, string Name, IReadOnlyList<TemplateNode> Body, IReadOnlyList<TemplateNode> Else, int Position) : TemplateNode
{
    /// <summary>The name of the item's index: <c>&lt;name&gt;_index</c>.</summary>
    public string IndexName => Name + RenderTemplate.IndexSuffix;
}

/// <summary>FR-618: a parsed template: its source and nodes.</summary>
public sealed record RenderTemplate(string Source, IReadOnlyList<TemplateNode> Nodes)
{
    /// <summary>The longest template, in characters.</summary>
    public const int MaxLength = 60_000;

    /// <summary>How deep <c>if</c> and <c>each</c> blocks nest.</summary>
    public const int MaxDepth = 8;

    /// <summary>The most items one <c>each</c> goes through.</summary>
    public const int MaxEachItems = 10_000;

    /// <summary>The largest document a template writes, as UTF-8 (1 MB).</summary>
    public const int MaxOutputBytes = 1024 * 1024;

    /// <summary>The suffix of an <c>each</c> item's index name.</summary>
    public const string IndexSuffix = "_index";
}

/// <summary>
/// FR-618 (1.1.0, §4.129): a template rule (<c>type: render</c>). Its <see cref="Lets"/> are evaluated in order, each once,
/// then its <see cref="Template"/> is filled in as a Markdown or text document. Every formula shares one budget
/// (<see cref="Formulas.FormulaLimits.MaxRenderSteps"/> steps and the work limit). There are no includes, user functions
/// or I/O. A run-time problem is <c>RENDER_FAILED</c> and fails the stage.
/// </summary>
public sealed record RenderRule(string Key, IReadOnlyList<RuleLet> Lets, RenderFormat Format, RenderTemplate Template)
    : RuleDefinition(Key, UserPackRuleType.Render)
{
    /// <summary>The <see cref="RuleScopeNames"/> its formulas read.</summary>
    public IReadOnlyList<string> PlaceNames { get; init; } = [];
}
