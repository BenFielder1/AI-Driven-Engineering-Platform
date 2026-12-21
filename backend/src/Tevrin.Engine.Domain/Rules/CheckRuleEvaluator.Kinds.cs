using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>FR-512, §4.119: the check kinds with their own logic (<c>require</c> and <c>each</c> are conditions).</summary>
public static partial class CheckRuleEvaluator
{
    private sealed partial class Evaluation
    {
        /// <summary><c>references</c>: one finding per id (in <c>ids</c> order, each once) that isn't in <c>in</c>; per item
        /// with <c>over</c>, else once.</summary>
        private void References(CheckDefinition check)
        {
            // 'in' that doesn't read the item is the same set for every item: built once.
            HashSet<FormulaValue>? shared = null;
            HashSet<FormulaValue> Known(RuleScope scope, string? path)
            {
                if (shared is not null)
                {
                    return shared;
                }

                var valid = List(check.Formula("in")!, scope, path, "in");
                budget.Charge(valid.Sum(v => v.Nodes), 0);
                var set = new HashSet<FormulaValue>(valid);
                if (!check.Formula("in")!.UsesItem)
                {
                    shared = set;
                }

                return set;
            }

            void Item(RuleScope scope, string? path)
            {
                var ids = List(check.Formula("ids")!, scope, path, "ids", single: true);
                budget.Charge(ids.Sum(v => v.Nodes), 0);
                var known = Known(scope, path);
                var reported = new HashSet<FormulaValue>();
                foreach (var id in ids.Where(id => !known.Contains(id) && reported.Add(id)))
                {
                    Find(check, scope, path, ("id", id));
                }
            }

            if (check.Formula("over") is null)
            {
                Item(Scope(), null);
            }
            else
            {
                ForEachItem(check, Item);
            }
        }

        /// <summary><c>unique</c>: one finding per value that occurs more than once, in order of its first occurrence, with
        /// its count.</summary>
        private void Unique(CheckDefinition check)
        {
            var scope = Scope();
            var values = List(check.Formula("values")!, scope, null, "values");
            budget.Charge(values.Sum(v => v.Nodes), 0);
            var counts = new Dictionary<FormulaValue, int>();
            var order = new List<FormulaValue>();
            foreach (var value in values)
            {
                if (counts.TryGetValue(value, out var count))
                {
                    counts[value] = count + 1;
                }
                else
                {
                    counts[value] = 1;
                    order.Add(value);
                }
            }

            foreach (var value in order.Where(v => counts[v] > 1))
            {
                Find(check, scope, null, ("value", value), ("count", FormulaValue.FromNumber(counts[value])));
            }
        }

        /// <summary><c>quote_in_source</c>: the normalised quote (§4.89) must be within <c>min</c>–<c>max</c> characters
        /// and a substring of the normalised source; <c>{reason}</c> says which failed.</summary>
        private void QuoteInSource(CheckDefinition check, RuleScope scope, string path)
        {
            var quote = Text(check.Formula("quote")!, scope, path, "quote");
            var source = Text(check.Formula("source")!, scope, path, "source");
            budget.Charge(quote.Length + source.Length, 0);
            var (min, max) = (Bound(check.Formula("min"), scope, path, "min"), Bound(check.Formula("max"), scope, path, "max"));
            var normalised = FormulaText.Normalise(quote);
            string? reason = null;
            if (min is { } least && normalised.Length < least)
            {
                reason = $"is shorter than {MessageTemplate.Number(least)} characters";
            }
            else if (max is { } most && normalised.Length > most)
            {
                reason = $"is longer than {MessageTemplate.Number(most)} characters";
            }
            else if (!FormulaText.Normalise(source).Contains(normalised, StringComparison.Ordinal))
            {
                reason = "isn't in the source";
            }

            if (reason is not null)
            {
                Find(check, scope, path,
                    ("quote", FormulaValue.FromText(quote)), ("length", FormulaValue.FromNumber(normalised.Length)), ("reason", FormulaValue.FromText(reason)));
            }
        }

        /// <summary><c>numbers_grounded</c>: each number of <c>text</c> (0.9.0 §4.80; lengths of time left out with
        /// <c>skip_windows</c>) must be among the numbers of <c>sources</c> (texts, read the same way without the window
        /// exception, or numbers; with <c>allow_absolute</c> also their absolute values). Each unsupported value once, as
        /// written.</summary>
        private void NumbersGrounded(CheckDefinition check, RuleScope scope, string path)
        {
            var text = Text(check.Formula("text")!, scope, path, "text");
            var sources = List(check.Formula("sources")!, scope, path, "sources", single: true);
            var allowed = new HashSet<decimal>();
            foreach (var source in sources)
            {
                switch (source)
                {
                    case FormulaString s:
                        budget.Charge(s.Value.Length, 0);
                        allowed.UnionWith(FormulaText.Numbers(s.Value).Select(n => n.Value));
                        break;
                    case FormulaNumber n:
                        allowed.Add(n.Value);
                        break;
                    case FormulaNull:
                        break;
                    default:
                        throw Wrong(check.Formula("sources")!, $"'sources' must hold texts or numbers, not {source.KindName}");
                }
            }

            if (check.AllowAbsolute)
            {
                allowed.UnionWith([.. allowed.Select(Math.Abs)]);
            }

            budget.Charge(text.Length, 0);
            var reported = new HashSet<decimal>();
            foreach (var number in FormulaText.Numbers(text, check.SkipWindows).Where(n => !allowed.Contains(n.Value) && reported.Add(n.Value)))
            {
                Find(check, scope, path, ("value", FormulaValue.FromText(check.AsWritten ? number.Written : number.Digits)));
            }
        }

        /// <summary><c>banned_phrases</c>: one finding per text (in order) and phrase (in order) where the phrase occurs as
        /// whole words, ignoring case.</summary>
        private void BannedPhrases(CheckDefinition check)
        {
            var scope = Scope();
            var texts = List(check.Formula("texts")!, scope, null, "texts", single: true);
            var phrases = List(check.Formula("phrases")!, scope, null, "phrases", single: true)
                .Select(p => p switch
                {
                    FormulaString s => s.Value,
                    FormulaNull => string.Empty,
                    _ => throw Wrong(check.Formula("phrases")!, $"'phrases' must hold texts, not {p.KindName}"),
                })
                .ToList();
            for (var i = 0; i < texts.Count; i++)
            {
                budget.Step(0);
                var text = texts[i] switch
                {
                    FormulaString s => s.Value,
                    FormulaNull => string.Empty,
                    var other => throw Wrong(check.Formula("texts")!, $"'texts' must hold texts, not {other.KindName}"),
                };
                budget.Charge((long)text.Length * Math.Max(1, phrases.Count), 0);
                foreach (var phrase in phrases.Where(p => FormulaText.ContainsPhrase(text, p)))
                {
                    Find(check, scope, RulePaths.Item(check.ItemPath, i), ("phrase", FormulaValue.FromText(phrase.Trim())), ("text", texts[i]));
                }
            }
        }

        /// <summary><c>length</c>: a text's characters or words, or a list's items, within <c>min</c>–<c>max</c>.</summary>
        private void Length(CheckDefinition check)
        {
            var scope = Scope();
            var formula = check.Formula("value")!;
            var value = Evaluate(formula, scope, null);
            int length = (check.Unit, value) switch
            {
                (_, FormulaNull) => 0,
                (CheckUnit.Items, FormulaList l) => l.Items.Count,
                (CheckUnit.Characters, FormulaString s) => s.Value.Length,
                (CheckUnit.Words, FormulaString s) => FormulaText.Words(s.Value),
                (CheckUnit.Items, _) => throw Wrong(formula, $"'value' must be a list to count items, not {value.KindName}"),
                _ => throw Wrong(formula, $"'value' must be text to count {(check.Unit == CheckUnit.Words ? "words" : "characters")}, not {value.KindName}"),
            };
            var (min, max) = (Bound(check.Formula("min"), scope, null, "min"), Bound(check.Formula("max"), scope, null, "max"));
            if (length < min || length > max)
            {
                Find(check, scope, null,
                    ("length", FormulaValue.FromNumber(length)),
                    ("min", min is { } least ? FormulaValue.FromNumber(least) : FormulaValue.Null),
                    ("max", max is { } most ? FormulaValue.FromNumber(most) : FormulaValue.Null));
            }
        }
    }
}
