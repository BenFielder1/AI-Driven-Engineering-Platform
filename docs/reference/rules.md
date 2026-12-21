---
title: Rules and formulas
parent: Reference
nav_order: 8
---

{% raw %}
<!-- Generated from the engine's catalogue (CheckKinds, FormulaCatalogue) by RulesReferenceDocTests in
     backend/tests/Tevrin.Engine.Tests. Don't edit by hand: run the engine tests with UPDATE_RULES_DOC=1. -->

# Rules and formulas

A user pack's rules (FR-513) check an agent's output, or a run's artefacts, with an ordered list of checks. Each check is one of the kinds below, and its parameters are formulas: expressions in the engine's formula language that may call only the functions and macros listed here. `GET /api/rules/catalogue` returns the same catalogue, and the Rules page uses it for completion and help.

## Check kinds

Every check has `kind`, an optional `id` (a finding reads `<id>: <message>`), an optional `when` (the check is skipped unless it is true) and a `message`. In a message, `{name}` inserts a formula's value or one of the kind's message values.

### `require`

Finds something when 'that' isn't true.

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `that` | formula | yes | no | The condition that must be true. |

Example:

```yaml
{ id: R1, kind: require, that: 'size(plan.items) > 0', message: "the plan has no items" }
```

finds `R1: the plan has no items`.

### `each`

Finds something when for an item passing 'where', 'that' isn't true.

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `over` | formula | yes | no | The list to check item by item (null is an empty list). |
| `as` | name | yes | no | The name of the item inside the per-item formulas. |
| `where` | formula | no | yes | Only items for which this is true are checked. |
| `that` | formula | yes | yes | The condition each item must meet. |

Message values: `{path}`.

Example:

```yaml
{ id: S1, kind: each, over: script.lines, as: l, where: 'l.kind == "claim"', that: 'size(l.factIds) > 0', message: "{path} is a claim with no fact" }
```

finds `S1: lines[1] is a claim with no fact`.

### `references`

Finds something when an id isn't in the valid list (one finding per missing id).

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `over` | formula | no | no | The list to check item by item (null is an empty list). Optional: without it the ids are checked once. |
| `as` | name | no | no | The name of the item inside the per-item formulas. |
| `where` | formula | no | yes | Only items for which this is true are checked. |
| `ids` | formula | yes | yes | The ids to check (a list). |
| `in` | formula | yes | yes | The valid ids (a list). |

Message values: `{path}`, `{id}`.

Example:

```yaml
{ id: S2, kind: references, over: script.lines, as: l, ids: l.factIds, in: 'notes.facts.map(f, f.id)', message: "{path} cites {id}, which isn't in the research notes" }
```

finds `S2: lines[0] cites f9, which isn't in the research notes`.

### `unique`

Finds something when a value occurs more than once (one finding per value, with its count).

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `values` | formula | yes | no | The values that must each occur once (a list). |

Message values: `{value}`, `{count}`.

Example:

```yaml
{ id: U1, kind: unique, values: 'cv.roles.map(r, r.id)', message: "{value} is used {count} times" }
```

finds `U1: r2 is used 2 times`.

### `quote_in_source`

Finds something when the normalised quote is outside the length range, or isn't in the normalised source.

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `over` | formula | yes | no | The list to check item by item (null is an empty list). |
| `as` | name | yes | no | The name of the item inside the per-item formulas. |
| `where` | formula | no | yes | Only items for which this is true are checked. |
| `quote` | formula | yes | yes | The quote (text). |
| `source` | formula | yes | yes | The text it must be quoted from. |
| `min` | formula | no | yes | The shortest quote, in characters. |
| `max` | formula | no | yes | The longest quote, in characters. |

Message values: `{path}`, `{quote}`, `{length}`, `{reason}`.

Example:

```yaml
{ id: N2, kind: quote_in_source, over: brief.facts, as: f, quote: f.quote, source: 'news[f.item]', min: 10, max: 500, message: "{path}'s quote {reason}" }
```

finds `N2: facts[0]'s quote isn't in the source`.

### `numbers_grounded`

Finds something when a number in 'text' isn't among the sources' numbers (each unsupported value once per item).

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `over` | formula | yes | no | The list to check item by item (null is an empty list). |
| `as` | name | yes | no | The name of the item inside the per-item formulas. |
| `where` | formula | no | yes | Only items for which this is true are checked. |
| `text` | formula | yes | yes | The text whose numbers must be grounded. |
| `sources` | formula | yes | yes | The texts (their numbers) or numbers that ground it (a list, or one text). |
| `skip_windows` | `true` or `false` | no | no | Leave lengths of time ('30-day', '3 months') out of the text's numbers. |
| `allow_absolute` | `true` or `false` | no | no | A number also matches a source number's absolute value (2.8 matches -2.8). |
| `as_written` | `true` or `false` | no | no | {value} is the number as written, with its currency symbol and suffix ('45%', '£1.2m'), not its digits alone. |

Message values: `{path}`, `{value}`.

Example:

```yaml
{ id: S3, kind: numbers_grounded, over: script.lines, as: l, text: l.text, sources: '[notes.summary]', message: "{path} states {value}, which its facts don't support" }
```

finds `S3: lines[0] states 15, which its facts don't support`.

### `banned_phrases`

Finds something when a phrase occurs in a text as whole words, ignoring case (one finding per text and phrase).

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `texts` | formula | yes | no | The texts to search (a list, or one text). |
| `phrases` | formula | yes | no | The phrases that may not occur (a list). |

Message values: `{path}`, `{phrase}`, `{text}`.

Example:

```yaml
{ id: B1, kind: banned_phrases, texts: 'script.lines.map(l, l.text)', phrases: '["game-changer"]', message: "{path} says {phrase}" }
```

finds `B1: [2] says game-changer`.

### `length`

Finds something when the length is outside the range.

| Parameter | Written as | Required | Per item | Description |
| --- | --- | --- | --- | --- |
| `value` | formula | yes | no | The text or list to measure. |
| `unit` | `characters`, `words` or `items` | yes | no | characters, words or items. |
| `min` | formula | no | no | The least length. |
| `max` | formula | no | no | The most length. |

Message values: `{length}`, `{min}`, `{max}`.

Example:

```yaml
{ id: L1, kind: length, value: script.title, unit: characters, max: 60, message: "the title is {length} characters (at most {max})" }
```

finds `L1: the title is 72 characters (at most 60)`.

## Functions

A formula calls only these functions. A function's behaviour never changes once released: a different behaviour is a new name. Each example is checked by the engine's tests.

### Numbers

#### `round`

`round(x, places)` returns number. Rounds half away from zero (2.5 → 3, −2.5 → −3).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `x` | number | no | The number. |
| `places` | number | yes | Decimal places, 0 to 28 (0 when left out). |

Example: `round(0.125, 2)` gives `0.13`.

#### `fixed`

`fixed(x, places)` returns number. Rounds as round does and keeps exactly that many places, so the JSON keeps trailing zeros.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `x` | number | no | The number. |
| `places` | number | no | Decimal places, 0 to 28. |

Example: `fixed(0.25, 3)` gives `0.250`.

#### `abs`

`abs(x)` returns number. The absolute value.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `x` | number | no | The number. |

Example: `abs(-2.5)` gives `2.5`.

#### `floor`

`floor(x)` returns number. The largest whole number not above x.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `x` | number | no | The number. |

Example: `floor(-1.5)` gives `-2`.

#### `ceil`

`ceil(x)` returns number. The smallest whole number not below x.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `x` | number | no | The number. |

Example: `ceil(1.2)` gives `2`.

#### `min`

`min(list)` returns number or null. The smallest number; null for an empty list.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | A list of numbers. |

Example: `min([0.40, 0.55, 0.70])` gives `0.40`.

#### `max`

`max(list)` returns number or null. The largest number; null for an empty list.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | A list of numbers. |

Example: `max([0.40, 0.55, 0.70])` gives `0.70`.

#### `sum`

`sum(list)` returns number. The total; 0 for an empty list.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | A list of numbers. |

Example: `sum([1, 2.5, 3])` gives `6.5`.

#### `mean`

`mean(list)` returns number or null. The arithmetic mean; null for an empty list.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | A list of numbers. |

Example: `mean([0.40, 0.55, 0.70])` gives `0.55`.

#### `stdev`

`stdev(list)` returns number or null. The sample standard deviation (n − 1), in double precision; null with fewer than 2 numbers.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | A list of numbers. |

Example: `stdev([1, 2, 3])` gives `1`.

#### `sqrt`

`sqrt(x)` returns number. The square root, in double precision.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `x` | number | no | A number, 0 or more. |

Example: `sqrt(16)` gives `4`.

#### `ln`

`ln(x)` returns number. The natural logarithm, in double precision.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `x` | number | no | A number above 0. |

Example: `ln(1)` gives `0`.

### Lists and maps

#### `size`

`size(value)` returns number. The number of items, entries or characters; 0 for null.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `value` | list, map or string | no | The value; null counts as empty. |

Example: `size([1, 2, 3])` gives `3`.

#### `range`

`range(n)` returns list. The numbers 0 to n − 1. Above 10,000 is FORMULA_LIMIT.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `n` | number | no | A whole number from 0 to 10,000. |

Example: `range(3)` gives `[0,1,2]`.

#### `distinct`

`distinct(list)` returns list. The items without repeats (compared by value), first occurrence first.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list. |

Example: `distinct([1, 2, 1, 3])` gives `[1,2,3]`.

#### `sort`

`sort(list)` returns list. The items in ascending order (strings by code point); stable.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | Numbers only, or strings only. |

Example: `sort([3, 1, 2])` gives `[1,2,3]`.

#### `sort_by`

`sort_by(list, key)` returns list. The maps in ascending order of a field (numbers only, or strings only); items without it go last; stable.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | A list of maps. |
| `key` | string | no | The field to sort by. |

Example: `sort_by([{ "n": 2 }, { "n": 1 }], "n")` gives `[{"n":1},{"n":2}]`.

#### `reverse`

`reverse(list)` returns list. The items in reverse order.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list. |

Example: `reverse([1, 2, 3])` gives `[3,2,1]`.

#### `first`

`first(list)` returns any. The first item; null for an empty list.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list; null counts as empty. |

Example: `first([1, 2, 3])` gives `1`.

#### `last`

`last(list)` returns any. The last item; null for an empty list.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list; null counts as empty. |

Example: `last([1, 2, 3])` gives `3`.

#### `take`

`take(list, n)` returns list. The first n items (all of them when there are fewer).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list. |
| `n` | number | no | How many items, 0 or more. |

Example: `take([1, 2, 3], 2)` gives `[1,2]`.

#### `flatten`

`flatten(list)` returns list. Items that are lists replaced by their items (one level).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list. |

Example: `flatten([[1, 2], [3], 4])` gives `[1,2,3,4]`.

#### `keys`

`keys(map)` returns list. The keys, in order.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `map` | map | no | The map; null counts as empty. |

Example: `keys({ "a": 1, "b": 2 })` gives `["a","b"]`.

#### `values`

`values(map)` returns list. The values, in key order.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `map` | map | no | The map; null counts as empty. |

Example: `values({ "a": 1, "b": 2 })` gives `[1,2]`.

#### `has`

`has(map, key)` returns boolean. Whether the map has the key (even with a null value).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `map` | map | no | The map; null has no keys. |
| `key` | string | no | The key. |

Example: `has({ "a": null }, "a")` gives `true`.

#### `group_by`

`group_by(list, key)` returns map. The maps grouped by a field's value: one entry per value (a string, or a number as text) in order of first appearance, each the list of its maps in order. Maps without the field (or with null) are left out (1.1.0 §4.130).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | A list of maps; null counts as empty. |
| `key` | string | no | The field to group by. |

Example: `group_by([{ "k": "a", "v": 1 }, { "k": "b", "v": 2 }, { "k": "a", "v": 3 }], "k")` gives `{"a":[{"k":"a","v":1},{"k":"a","v":3}],"b":[{"k":"b","v":2}]}`.

### Text

#### `lower`

`lower(text)` returns string. Lower-case (invariant).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |

Example: `lower("Hello")` gives `"hello"`.

#### `upper`

`upper(text)` returns string. Upper-case (invariant).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |

Example: `upper("Hello")` gives `"HELLO"`.

#### `trim`

`trim(text)` returns string. Without whitespace at either end.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |

Example: `trim("  a b ")` gives `"a b"`.

#### `length`

`length(text)` returns number. The number of characters (UTF-16 code units); 0 for null.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |

Example: `length("hello")` gives `5`.

#### `contains`

`contains(text, part)` returns boolean. Whether the text contains the part (case-sensitive).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `part` | string | no | The text to look for. |

Example: `contains("Rust 2027", "2027")` gives `true`.

#### `starts_with`

`starts_with(text, prefix)` returns boolean. Whether the text starts with the prefix (case-sensitive).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `prefix` | string | no | The start to check. |

Example: `starts_with("f12", "f")` gives `true`.

#### `ends_with`

`ends_with(text, suffix)` returns boolean. Whether the text ends with the suffix (case-sensitive).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `suffix` | string | no | The end to check. |

Example: `ends_with("report.pdf", ".pdf")` gives `true`.

#### `equals_ignore_case`

`equals_ignore_case(a, b)` returns boolean. Whether the texts are equal ignoring case, character by character (ordinal: "Straße" isn't "STRASSE") (1.1.0 §4.130).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `a` | string | no | A text; null reads as empty. |
| `b` | string | no | A text; null reads as empty. |

Example: `equals_ignore_case("Rust", "RUST")` gives `true`.

#### `split`

`split(text, separator)` returns list. The parts between separators (empty parts kept).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `separator` | string | no | A non-empty separator. |

Example: `split("a,b,,c", ",")` gives `["a","b","","c"]`.

#### `join`

`join(list, separator)` returns string. The items joined into one string.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | Strings and numbers (null as empty). |
| `separator` | string | yes | Between items (none when left out). |

Example: `join(["a", 1, "b"], "-")` gives `"a-1-b"`.

#### `truncate`

`truncate(text, n)` returns string. The first n characters (the whole text when it is shorter).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `n` | number | no | The most characters to keep, 0 or more. |

Example: `truncate("abcdef", 3)` gives `"abc"`.

#### `words`

`words(text)` returns number. The number of whitespace-separated words.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |

Example: `words("one two  three")` gives `3`.

#### `matches`

`matches(text, pattern)` returns boolean. Whether the pattern matches somewhere in the text. Runs in linear time with a 100 ms timeout (FORMULA_LIMIT).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `pattern` | string | no | A .NET regular expression of at most 500 characters (no backreferences or lookarounds). |

Example: `matches("order-1234", "^order-[0-9]+$")` gives `true`.

#### `normalise`

`normalise(text)` returns string. Curly quotes and dashes made straight, whitespace collapsed and trimmed, lower-case (0.9.0 §4.89).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |

Example: `normalise("Hello   World")` gives `"hello world"`.

#### `slug`

`slug(text)` returns string. Lower-case, every run of characters other than a–z and 0–9 as one '-', ends trimmed (0.9.0 §4.89).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |

Example: `slug("Why Rust? (Part 2)")` gives `"why-rust-part-2"`.

#### `numbers`

`numbers(text, options)` returns list. The numbers in the text, in order (0.9.0 §4.80): thousands separators removed, currency symbols, % and k/m suffixes ignored.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `options` | map | yes | { "skip_windows": true } leaves out lengths of time such as "30-day" (0.9.0 §4.90). |

Example: `numbers("Cut costs by 40% across 3 teams")` gives `[40,3]`.

#### `contains_phrase`

`contains_phrase(text, phrase)` returns boolean. Whether the phrase occurs as whole words, ignoring case.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | The text; null reads as empty. |
| `phrase` | string | no | The phrase (trimmed). |

Example: `contains_phrase("A Game-Changer here", "game-changer")` gives `true`.

#### `url_identity`

`url_identity(url)` returns string. The normalised URL of 0.9.0 §4.78: scheme and host lower-case, no www., fragment, tracking parameters (utm_*, ref, source, trk) or trailing '/', other parameters sorted.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `url` | string | no | The URL. |

Example: `url_identity("https://www.Example.com/jobs/123/?utm_source=li&b=2&a=1#apply")` gives `"https://example.com/jobs/123?a=1&b=2"`.

### Dates

#### `date`

`date(text)` returns string or null. The calendar date (yyyy-MM-dd) of a date or date-time, in its own offset.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | An ISO 8601 date or date-time. |

Example: `date("2026-03-01T23:30:00-05:00")` gives `"2026-03-01"`.

#### `days_between`

`days_between(a, b)` returns number or null. Whole days from a to b (negative when b is earlier), counting down to a whole day.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `a` | string | no | An ISO 8601 date or date-time. |
| `b` | string | no | An ISO 8601 date or date-time. |

Example: `days_between("2026-03-01", "2026-03-22")` gives `21`.

#### `hours_between`

`hours_between(a, b)` returns number or null. Whole hours from a to b (negative when b is earlier), counting down to a whole hour.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `a` | string | no | An ISO 8601 date or date-time. |
| `b` | string | no | An ISO 8601 date or date-time. |

Example: `hours_between("2026-03-01T08:00:00Z", "2026-03-01T20:30:00Z")` gives `12`.

#### `add_days`

`add_days(date, n)` returns string or null. The date n days later, written as it came: a date as yyyy-MM-dd, a date-time with its offset.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `date` | string | no | An ISO 8601 date or date-time. |
| `n` | number | no | Whole days to add (negative to subtract). |

Example: `add_days("2026-02-27", 2)` gives `"2026-03-01"`.

#### `week_start`

`week_start(date)` returns string or null. The Monday of the date's week (yyyy-MM-dd); a date-time counts by its calendar date in its own offset (1.1.0 §4.130).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `date` | string | no | An ISO 8601 date or date-time. |

Example: `week_start("2026-12-16")` gives `"2026-12-14"`.

### JSON

#### `parse_json`

`parse_json(text)` returns any. The value of a JSON text (numbers as decimals); null when it doesn't parse.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `text` | string | no | JSON text. |

Example: `parse_json("[\"Yes\",\"No\"]")` gives `["Yes","No"]`.

#### `to_text`

`to_text(value)` returns string. A string as it is; anything else as compact JSON.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `value` | any | no | Any value. |

Example: `to_text({ "a": [1, 2.50] })` gives `"{\"a\":[1,2.50]}"`.

## Macros

The list macros are written after a list: `list.macro(x, expression)`, with `x` naming each item.

#### `all`

`list.all(x, condition)` returns boolean. Whether the condition is true for every item (true for an empty list).

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list to go through; anything else is FORMULA_EVAL. |
| `x` | name | no | The name each item has inside the condition. |
| `condition` | boolean | no | Evaluated once per item. |

Example: `[1, 2, 3].all(x, x > 0)` gives `true`.

#### `exists`

`list.exists(x, condition)` returns boolean. Whether the condition is true for at least one item.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list to go through; anything else is FORMULA_EVAL. |
| `x` | name | no | The name each item has inside the condition. |
| `condition` | boolean | no | Evaluated once per item. |

Example: `[1, 2, 3].exists(x, x > 2)` gives `true`.

#### `map`

`list.map(x, expression)` returns list. The expression's value for each item, in order.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list to go through; anything else is FORMULA_EVAL. |
| `x` | name | no | The name each item has inside the expression. |
| `expression` | any | no | Evaluated once per item. |

Example: `[1, 2, 3].map(x, x * 10)` gives `[10,20,30]`.

#### `filter`

`list.filter(x, condition)` returns list. The items for which the condition is true, in order.

| Parameter | Type | Optional | Description |
| --- | --- | --- | --- |
| `list` | list | no | The list to go through; anything else is FORMULA_EVAL. |
| `x` | name | no | The name each item has inside the condition. |
| `condition` | boolean | no | Evaluated once per item. |

Example: `[1, 2, 3].filter(x, x != 2)` gives `[1,3]`.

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

{% endraw %}
