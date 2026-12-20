using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-618: what a template rule produced: the document (<see cref="Output"/>), or, when it couldn't be filled in, the stage
/// error (<see cref="Message"/>, code <see cref="EngineErrorCodes.RenderFailed"/>) and the formula error under it.
/// </summary>
public sealed record RenderRuleResult(string? Output, int Steps, IReadOnlyList<RuleTraceEntry> Trace)
{
    public string? Message { get; init; }

    public FormulaError? Error { get; init; }

    public bool Completed => Message is null;

    /// <summary>The stage error code: <c>RENDER_FAILED</c> when it failed, else <c>null</c>.</summary>
    public string? ErrorCode => Completed ? null : EngineErrorCodes.RenderFailed;

    /// <summary>It stopped on a bound (steps, work, output size, items per <c>each</c>).</summary>
    public bool LimitHit => Error?.Code == FormulaErrorCodes.Limit;
}

/// <summary>
/// FR-618 (1.1.0, §4.129): fills in a template rule, pure and deterministic. The <c>let</c> names in order, then the
/// template: a <c>{{ formula }}</c> writes a string as it is (escaped in a <c>markdown</c> template,
/// <see cref="RenderMarkdown.Escape"/>), a number without trailing zeros, a boolean as <c>true</c>/<c>false</c> and
/// <c>null</c> as nothing; a list or map can't be written. <c>{{ md(formula) }}</c> writes Markdown as it is, without raw
/// HTML. An <c>if</c> condition is <c>true</c>, or <c>false</c>/<c>null</c> for its <c>else</c>; an <c>each</c> list is a
/// list (<c>null</c> is empty), at most 10,000 items. A <c>markdown</c> document then keeps only https, http and mailto
/// links. Every formula shares one budget (<see cref="FormulaLimits.MaxRenderSteps"/> steps, and the work limit, which the
/// text written is charged to); the document is at most 1 MB. Any problem is <c>RENDER_FAILED</c>; nothing throws but
/// cancellation.
/// </summary>
public static class RenderRuleEvaluator
{
    public static RenderRuleResult Evaluate(
        RenderRule rule,
        JsonElement inputs,
        IReadOnlyDictionary<string, FormulaValue>? place,
        CancellationToken cancellationToken,
        RuleEvaluationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var (run, inputError) = RuleRun.Start(rule, inputs, place, cancellationToken, options, FormulaLimits.MaxRenderSteps);
        if (inputError is not null)
        {
            return Failed(rule, run, inputError);
        }

        try
        {
            foreach (var let in rule.Lets)
            {
                run.Set(let.Name, run.Evaluate(let.Formula));
            }

            var writer = new Writer(run, rule.Format);
            writer.Write(rule.Template.Nodes);
            var output = rule.Format == RenderFormat.Markdown ? RenderMarkdown.KeepSafeLinks(writer.Text) : writer.Text;
            return new RenderRuleResult(output, run.Steps, run.Trace);
        }
        catch (RuleStopException e)
        {
            return Failed(rule, run, e.Error);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Failed(rule, run, new FormulaError(FormulaErrorCodes.Eval, e.Message));
        }
    }

    private static RenderRuleResult Failed(RenderRule rule, RuleRun run, FormulaError error) =>
        new(null, run.Steps, run.Trace) { Message = $"{rule.Key}: {EngineErrorCodes.RenderFailed}: {error.Message}", Error = error };

    /// <summary>Writes the nodes into a document of at most <see cref="RenderTemplate.MaxOutputBytes"/>.</summary>
    private sealed class Writer(RuleRun run, RenderFormat format)
    {
        private readonly StringBuilder _text = new();
        private long _bytes;

        public string Text => _text.ToString();

        public void Write(IReadOnlyList<TemplateNode> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case TemplateText text:
                        Append(text.Text);
                        break;
                    case TemplateInsert insert:
                        Insert(insert);
                        break;
                    case TemplateIf branch:
                        Write(Holds(branch.Condition) ? branch.Then : branch.Else);
                        break;
                    case TemplateEach each:
                        Each(each);
                        break;
                }
            }
        }

        private void Insert(TemplateInsert insert)
        {
            var text = run.Evaluate(insert.Formula) switch
            {
                FormulaNull => string.Empty,
                FormulaString s => s.Value,
                FormulaNumber n => MessageTemplate.Number(n.Value),
                FormulaBoolean b => b.Value ? "true" : "false",
                var other => throw Wrong(insert.Formula, $"a {other.KindName} can't be inserted; insert its fields, or go through it with {{{{#each}}}}"),
            };
            if (format == RenderFormat.Markdown)
            {
                text = insert.Markdown ? RenderMarkdown.WithoutHtml(text) : RenderMarkdown.Escape(text);
            }

            Append(text);
        }

        private bool Holds(RuleFormula condition) => run.Evaluate(condition) switch
        {
            FormulaBoolean b => b.Value,
            FormulaNull => false,
            var other => throw Wrong(condition, $"an 'if' condition must be true or false, not {other.KindName}"),
        };

        private void Each(TemplateEach each)
        {
            // The list is only read, so it is held to the per-value bound (1 MB), not the 256 KB of a stored result.
            var items = run.Evaluate(each.List, (int)FormulaLimits.MaxValueBytes) switch
            {
                FormulaList l => l.Items,
                FormulaNull => [],
                var other => throw Wrong(each.List, $"'each' goes through a list, not {other.KindName}"),
            };
            if (items.Count > RenderTemplate.MaxEachItems)
            {
                throw new RuleStopException(new FormulaError(FormulaErrorCodes.Limit,
                    $"{each.List.Path}: 'each' goes through at most {RenderTemplate.MaxEachItems:N0} items, not {items.Count:N0}", each.Position));
            }

            if (items.Count == 0)
            {
                Write(each.Else);
                return;
            }

            for (var i = 0; i < items.Count; i++)
            {
                run.Step();
                run.Set(each.Name, items[i]);
                run.Set(each.IndexName, FormulaValue.FromNumber(i));
                Write(each.Body);
            }

            run.Set(each.Name, FormulaValue.Null);
            run.Set(each.IndexName, FormulaValue.Null);
        }

        private void Append(string text)
        {
            if (text.Length == 0)
            {
                return;
            }

            run.Charge(text.Length);
            _bytes += Encoding.UTF8.GetByteCount(text);
            if (_bytes > RenderTemplate.MaxOutputBytes)
            {
                throw new RuleStopException(new FormulaError(FormulaErrorCodes.Limit, $"the document is larger than {RenderTemplate.MaxOutputBytes / (1024 * 1024)} MB"));
            }

            _text.Append(text);
        }

        private static RuleStopException Wrong(RuleFormula formula, string message) => RuleRun.Wrong(formula, message);
    }
}
