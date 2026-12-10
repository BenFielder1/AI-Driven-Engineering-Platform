using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.UnitTests.Publishing;

/// <summary>FR-479, FR-522 (1.0.0, M101): version numbers, the slug of a publish, notes, the unchanged check and which
/// missing secrets block a publish.</summary>
public class PackPublishRulesTests
{
    [Theory]
    [InlineData("1.0.0", 1, 0, 0)]
    [InlineData("0.1.0", 0, 1, 0)]
    [InlineData("10.20.30", 10, 20, 30)]
    [InlineData(" 1.2.3 ", 1, 2, 3)]
    public void FR479_x_y_z_parses(string text, int major, int minor, int patch) =>
        Assert.Equal(new PackVersionNumber(major, minor, patch), PackVersionNumber.Parse(text).Value);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("v1.2.3")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.3-beta")]
    [InlineData("1.2.3+build")]
    [InlineData("1..3")]
    [InlineData("a.b.c")]
    [InlineData("1234567890.0.0")]
    public void FR479_anything_but_x_y_z_is_VERSION_INVALID(string? text)
    {
        var parsed = PackVersionNumber.Parse(text);

        Assert.True(parsed.IsFailure);
        Assert.Equal(EngineErrorCodes.VersionInvalid, parsed.Error!.Code);
        Assert.Equal("version", parsed.Error.Field);
    }

    [Fact]
    public void FR479_worked_example_after_1_2_0_a_lower_or_equal_version_is_VERSION_NOT_GREATER()
    {
        string[] published = ["1.0.0", "1.2.0", "1.1.0"];

        Assert.Equal(EngineErrorCodes.VersionNotGreater, PackVersionNumber.CheckGreater(PackVersionNumber.Parse("1.1.9").Value, published)?.Code);
        Assert.Equal(EngineErrorCodes.VersionNotGreater, PackVersionNumber.CheckGreater(PackVersionNumber.Parse("1.2.0").Value, published)?.Code);
        Assert.Null(PackVersionNumber.CheckGreater(PackVersionNumber.Parse("1.2.1").Value, published));
        Assert.Null(PackVersionNumber.CheckGreater(PackVersionNumber.Parse("1.3.0").Value, published));
        Assert.Null(PackVersionNumber.CheckGreater(PackVersionNumber.Parse("0.0.1").Value, []));
    }

    [Fact]
    public void FR479_versions_compare_numerically_not_as_text()
    {
        Assert.True(PackVersionNumber.Parse("1.10.0").Value > PackVersionNumber.Parse("1.9.9").Value);
        Assert.Equal(new PackVersionNumber(2, 0, 0), PackVersionNumber.Highest(["1.10.0", "2.0.0", "1.9.0"]));
        Assert.Null(PackVersionNumber.Highest([]));
        Assert.Equal("1.10.0", new PackVersionNumber(1, 10, 0).ToString());
    }

    [Fact]
    public void FR479_the_first_publish_requires_a_slug_and_sets_it()
    {
        Assert.Equal(EngineErrorCodes.Validation, PackPublishRules.ChooseSlug(null, null).Error!.Code);
        Assert.Equal(EngineErrorCodes.Validation, PackPublishRules.ChooseSlug(null, "  ").Error!.Code);
        Assert.Equal(new PublishSlug("acme-tools", true), PackPublishRules.ChooseSlug(null, " acme-tools ").Value);
    }

    [Theory]
    [InlineData("ab", EngineErrorCodes.Validation)]
    [InlineData("Acme", EngineErrorCodes.Validation)]
    [InlineData("1acme", EngineErrorCodes.Validation)]
    [InlineData("acme-", EngineErrorCodes.Validation)]
    [InlineData("acme--tools", EngineErrorCodes.Validation)]
    [InlineData("coach", EngineErrorCodes.PackSlugTaken)]
    [InlineData("markets", EngineErrorCodes.PackSlugTaken)]
    [InlineData("admin", EngineErrorCodes.PackSlugTaken)]
    public void FR479_section_4_103_a_first_slug_with_a_bad_format_or_reserved_is_refused(string slug, string code) =>
        Assert.Equal(code, PackPublishRules.ChooseSlug(null, slug).Error!.Code);

    [Fact]
    public void FR479_the_slug_is_immutable_after_the_first_publish()
    {
        Assert.Equal(new PublishSlug("acme", false), PackPublishRules.ChooseSlug("acme", null).Value);
        Assert.Equal(new PublishSlug("acme", false), PackPublishRules.ChooseSlug("acme", "acme").Value);

        var changed = PackPublishRules.ChooseSlug("acme", "acme-two");
        Assert.Equal(EngineErrorCodes.Validation, changed.Error!.Code);
        Assert.Equal("slug", changed.Error.Field);
    }

    [Fact]
    public void FR479_notes_are_optional_trimmed_and_at_most_10000_characters()
    {
        Assert.Null(PackPublishRules.CheckNotes("   ").Value);
        Assert.Equal("Fixes", PackPublishRules.CheckNotes(" Fixes ").Value);
        Assert.True(PackPublishRules.CheckNotes(new string('a', 10_000)).IsSuccess);

        var tooLong = PackPublishRules.CheckNotes(new string('a', 10_001));
        Assert.Equal(EngineErrorCodes.Validation, tooLong.Error!.Code);
        Assert.Equal("notes", tooLong.Error.Field);
        Assert.True(PackPublishRules.CheckNotes("a\0b").IsFailure);
    }

    [Fact]
    public void FR479_publishing_unchanged_content_is_CONFLICT()
    {
        Assert.Equal(EngineErrorCodes.Conflict, PackPublishRules.CheckChanged("sha256:aa", "sha256:aa", "1.0.0")?.Code);
        Assert.Null(PackPublishRules.CheckChanged("sha256:bb", "sha256:aa", "1.0.0"));
        Assert.Null(PackPublishRules.CheckChanged("sha256:aa", null, null));
    }

    [Fact]
    public void FR522_a_consumer_provided_secret_without_a_value_does_not_block_a_publish()
    {
        var providers = new Dictionary<string, UserPackSecretProvider>
        {
            ["CONSUMER_KEY"] = UserPackSecretProvider.Consumer,
            ["EITHER_KEY"] = UserPackSecretProvider.Either,
            ["PUBLISHER_KEY"] = UserPackSecretProvider.Publisher,
        };

        var blocking = PackPublishRules.BlockingSecrets(["PUBLISHER_KEY", "CONSUMER_KEY", "UNDECLARED", "EITHER_KEY"], providers);

        Assert.Equal(["EITHER_KEY", "PUBLISHER_KEY", "UNDECLARED"], blocking);
    }
}
