using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-464, §4.104 (1.0.0): the size-limited user pack caches, and the JSON a pack may store.</summary>
public sealed class UserPackCacheAndStorageTests
{
    [Fact]
    public void FR464_the_lru_cache_evicts_the_least_recently_used_entries_past_its_budget()
    {
        var cache = new SizedLruCache<string, int>(10, StringComparer.Ordinal);
        cache.GetOrAdd("a", 1, 4);
        cache.GetOrAdd("b", 2, 4);
        Assert.True(cache.TryGet("a", out _)); // a is now the most recently used

        cache.GetOrAdd("c", 3, 4);

        Assert.True(cache.TryGet("a", out var a));
        Assert.False(cache.TryGet("b", out _));
        Assert.True(cache.TryGet("c", out _));
        Assert.Equal((1, 2, 8L), (a, cache.Count, cache.Size));
    }

    [Fact]
    public void FR464_an_entry_larger_than_the_budget_is_not_kept_and_the_first_value_for_a_key_wins()
    {
        var cache = new SizedLruCache<string, int>(10, StringComparer.Ordinal);

        Assert.Equal(7, cache.GetOrAdd("big", 7, 11));
        Assert.Equal(1, cache.GetOrAdd("k", 1, 2));
        Assert.Equal(1, cache.GetOrAdd("k", 2, 2));
        Assert.False(cache.TryGet("big", out _));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void FR464_the_version_cache_is_bounded_by_snapshot_size()
    {
        var first = Version(Content);
        var second = Version(Content with { Agents = [Writer with { Prompt = "Another prompt for {{brief}}.", PromptVersion = 2 }, Editor] });
        var cache = new UserPackVersionCache(first.Size + (second.Size / 2));

        cache.Add(Guid.CreateVersion7(), first);
        var secondId = Guid.CreateVersion7();
        cache.Add(secondId, second);

        Assert.False(cache.TryGet(first.EnginePackId, out _));
        Assert.True(cache.TryGet(second.EnginePackId, out _));
        Assert.True(cache.TryGet(secondId, out var byId));
        Assert.Same(second, byId);
        Assert.True(first.Size > 0);
    }

    [Theory]
    [InlineData("""{"type":"object","minimum":-1.50,"items":[0,10,0.25]}""", true)]
    [InlineData("""{"n":1e3}""", false)]
    [InlineData("""{"n":1E-2}""", false)]
    [InlineData("""{"n":-0}""", false)]
    [InlineData("""{"n":-0.00}""", false)]
    [InlineData("""{"n":-0.5}""", true)]
    [InlineData("""{"a":1,"a":2}""", false)]
    [InlineData("""{"a":{"b":1,"b":1}}""", false)]
    [InlineData("""{"a":"\u0000"}""", false)]
    public void FR464_stored_json_must_read_back_from_jsonb_unchanged(string json, bool storable) =>
        Assert.Equal(storable, StoredJson.Problem(json) is null);

    [Fact]
    public void FR464_text_with_a_NUL_character_is_VALIDATION()
    {
        Assert.Null(UserPackEdits.CheckText(("prompt", "Hello"), ("model", null)));
        Assert.Equal("prompt", UserPackEdits.CheckText(("title", "Ok"), ("prompt", "a\0b"))!.Field);
        Assert.Equal("schema", UserPackEdits.CheckStoredJson("schema", """{"n":1e3}""")!.Field);
    }

    private static UserPackVersion Version(UserPackContent content) =>
        UserPackVersion.FromSnapshot(UserPackCompiler.Compile(content, null, Official).Snapshot!)!;
}
