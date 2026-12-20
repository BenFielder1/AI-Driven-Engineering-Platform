using static Tevrin.Engine.Domain.Formulas.Def;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>FR-511, §4.118 "Lists and maps". Lists are never changed in place: every function returns a new value.</summary>
internal static class CatalogueLists
{
    private const string G = FormulaCatalogue.ListsGroup;

    public static IEnumerable<FormulaFunction> Functions() =>
    [
        F(G, "size", "size(value)", [P("value", "list, map or string", "The value; null counts as empty.")], "number",
            "The number of items, entries or characters; 0 for null.", ("size([1, 2, 3])", "3"), Size),
        F(G, "range", "range(n)", [P("n", "number", "A whole number from 0 to 10,000.")], "list",
            "The numbers 0 to n − 1. Above 10,000 is FORMULA_LIMIT.", ("range(3)", "[0,1,2]"), Range),
        F(G, "distinct", "distinct(list)", [P("list", "list", "The list.")], "list",
            "The items without repeats (compared by value), first occurrence first.", ("distinct([1, 2, 1, 3])", "[1,2,3]"),
            c => List(c.Budget.ChargedList(c[0], c.Position, c.List(0)).Distinct())),
        F(G, "sort", "sort(list)", [P("list", "list", "Numbers only, or strings only.")], "list",
            "The items in ascending order (strings by code point); stable.", ("sort([3, 1, 2])", "[1,2,3]"), Sort),
        F(G, "sort_by", "sort_by(list, key)", [P("list", "list", "A list of maps."), P("key", "string", "The field to sort by.")], "list",
            "The maps in ascending order of a field (numbers only, or strings only); items without it go last; stable.",
            ("sort_by([{ \"n\": 2 }, { \"n\": 1 }], \"n\")", "[{\"n\":1},{\"n\":2}]"), SortBy),
        F(G, "reverse", "reverse(list)", [P("list", "list", "The list.")], "list", "The items in reverse order.",
            ("reverse([1, 2, 3])", "[3,2,1]"), c => List(c.List(0).Reverse())),
        F(G, "first", "first(list)", [P("list", "list", "The list; null counts as empty.")], "any", "The first item; null for an empty list.",
            ("first([1, 2, 3])", "1"), c => c.ListOrEmpty(0) is { Count: > 0 } l ? l[0] : FormulaValue.Null),
        F(G, "last", "last(list)", [P("list", "list", "The list; null counts as empty.")], "any", "The last item; null for an empty list.",
            ("last([1, 2, 3])", "3"), c => c.ListOrEmpty(0) is { Count: > 0 } l ? l[^1] : FormulaValue.Null),
        F(G, "take", "take(list, n)", [P("list", "list", "The list."), P("n", "number", "How many items, 0 or more.")], "list",
            "The first n items (all of them when there are fewer).", ("take([1, 2, 3], 2)", "[1,2]"),
            c => List(c.List(0).Take(c.Integer(1, 0, int.MaxValue)))),
        F(G, "flatten", "flatten(list)", [P("list", "list", "The list.")], "list",
            "Items that are lists replaced by their items (one level).", ("flatten([[1, 2], [3], 4])", "[1,2,3,4]"),
            c => List(c.List(0).SelectMany(i => i is FormulaList inner ? inner.Items : [i]))),
        F(G, "keys", "keys(map)", [P("map", "map", "The map; null counts as empty.")], "list", "The keys, in order.",
            ("keys({ \"a\": 1, \"b\": 2 })", "[\"a\",\"b\"]"), c => List(MapOrEmpty(c).Keys.Select(FormulaValue.FromText))),
        F(G, "values", "values(map)", [P("map", "map", "The map; null counts as empty.")], "list", "The values, in key order.",
            ("values({ \"a\": 1, \"b\": 2 })", "[1,2]"), c => List(MapOrEmpty(c).Entries.Select(e => e.Value))),
        F(G, "has", "has(map, key)", [P("map", "map", "The map; null has no keys."), P("key", "string", "The key.")], "boolean",
            "Whether the map has the key (even with a null value).", ("has({ \"a\": null }, \"a\")", "true"),
            c => FormulaValue.FromBoolean(MapOrEmpty(c).Has(c.Text(1)))),
        F(G, "group_by", "group_by(list, key)", [P("list", "list", "A list of maps; null counts as empty."), P("key", "string", "The field to group by.")], "map",
            "The maps grouped by a field's value: one entry per value (a string, or a number as text) in order of first appearance, each the list of its maps in order. Maps without the field (or with null) are left out (1.1.0 §4.130).",
            ("group_by([{ \"k\": \"a\", \"v\": 1 }, { \"k\": \"b\", \"v\": 2 }, { \"k\": \"a\", \"v\": 3 }], \"k\")",
                "{\"a\":[{\"k\":\"a\",\"v\":1},{\"k\":\"a\",\"v\":3}],\"b\":[{\"k\":\"b\",\"v\":2}]}"), GroupBy),
    ];

    /// <summary>The order of two numbers or two strings; <c>null</c> when they can't be ordered (other kinds, or mixed).</summary>
    public static int? Compare(FormulaValue a, FormulaValue b) => (a, b) switch
    {
        (FormulaNumber x, FormulaNumber y) => x.Value.CompareTo(y.Value),
        (FormulaString x, FormulaString y) => string.CompareOrdinal(x.Value, y.Value),
        _ => null,
    };

    private static FormulaValue List(IEnumerable<FormulaValue> items) => FormulaValue.FromList(items);

    private static FormulaValue Size(FunctionCall c) => FormulaValue.FromNumber(c[0] switch
    {
        FormulaNull => 0,
        FormulaList l => l.Items.Count,
        FormulaMap m => m.Count,
        FormulaString t => t.Value.Length,
        var other => throw c.Fail($"argument 1 must be a list, map or string, not {other.KindName}"),
    });

    private static FormulaValue Range(FunctionCall c)
    {
        var n = c.Number(0);
        if (n > FormulaLimits.MaxRange)
        {
            throw FormulaException.Limit($"range: n is above {FormulaLimits.MaxRange}", c.Position);
        }

        var count = c.Integer(0, 0, FormulaLimits.MaxRange);
        return List(Enumerable.Range(0, count).Select(i => FormulaValue.FromNumber(i)));
    }

    private static FormulaValue Sort(FunctionCall c)
    {
        var items = c.List(0);
        CheckOrderable(c, items, "the list");
        return List(items.Order(Comparer<FormulaValue>.Create((a, b) => Compare(a, b) ?? 0)));
    }

    private static FormulaValue SortBy(FunctionCall c)
    {
        var items = c.List(0);
        var key = c.Text(1);
        var keyed = items
            .Select(i => i is FormulaMap m ? (Item: i, Key: m.Get(key)) : throw c.Fail($"argument 1 must be a list of maps, but holds a {i.KindName}"))
            .ToList();
        CheckOrderable(c, [.. keyed.Select(k => k.Key).Where(k => k is not FormulaNull)], $"the field \"{key}\"");
        return List(keyed
            .OrderBy(k => k.Key is FormulaNull ? 1 : 0)
            .ThenBy(k => k.Key, Comparer<FormulaValue>.Create((a, b) => Compare(a, b) ?? 0))
            .Select(k => k.Item));
    }

    /// <summary>FR-619: groups in order of first appearance, items in list order.</summary>
    private static FormulaValue GroupBy(FunctionCall c)
    {
        var items = c.ListOrEmpty(0);
        var key = c.Text(1);
        var groups = new Dictionary<string, List<FormulaValue>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var item in items)
        {
            if (item is not FormulaMap map)
            {
                throw c.Fail($"argument 1 must be a list of maps, but holds a {item.KindName}");
            }

            var group = map.Get(key) switch
            {
                FormulaString s => s.Value,
                FormulaNumber n => n.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                FormulaNull => null,
                var other => throw c.Fail($"the field \"{key}\" must be a string or a number, not {other.KindName}"),
            };
            if (group is null)
            {
                continue;
            }

            if (!groups.TryGetValue(group, out var list))
            {
                groups[group] = list = [];
                order.Add(group);
            }

            list.Add(item);
        }

        c.Budget.Charge(items.Count, c.Position);
        return FormulaValue.FromMap(order.Select(g => new KeyValuePair<string, FormulaValue>(g, List(groups[g]))));
    }

    private static void CheckOrderable(FunctionCall c, IReadOnlyList<FormulaValue> values, string what)
    {
        if (values.Count == 0)
        {
            return;
        }

        var kind = values[0].Kind;
        if (kind is not (FormulaValueKind.Number or FormulaValueKind.Text) || values.Any(v => v.Kind != kind))
        {
            throw c.Fail($"{what} must hold only numbers or only strings");
        }

        c.Budget.Charge(values.Count, c.Position);
    }

    private static FormulaMap MapOrEmpty(FunctionCall c) => c[0] switch
    {
        FormulaMap m => m,
        FormulaNull => Empty,
        var other => throw c.Fail($"argument 1 must be a map, not {other.KindName}"),
    };

    private static readonly FormulaMap Empty = (FormulaMap)FormulaValue.FromMap([]);
}
