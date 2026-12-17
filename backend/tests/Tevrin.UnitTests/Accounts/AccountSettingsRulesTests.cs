using System.Text;
using Tevrin.Domain.Accounts;
using Tevrin.Domain.Common;
using Tevrin.Platform.Domain.Accounts;

namespace Tevrin.UnitTests.Accounts;

/// <summary>FR-587–FR-590 (1.1.0, M122): the pure account settings rules: the display name, preferences, the picture
/// checks made before decoding, and the Change password page's recent sign-in rule.</summary>
public sealed class AccountSettingsRulesTests
{
    // ---- FR-587: display name ----

    [Theory]
    [InlineData("Ada Lovelace", "Ada Lovelace")]
    [InlineData("  Ada  ", "Ada")]
    [InlineData("A", "A")]
    [InlineData("Zoë 🙂", "Zoë 🙂")]
    public void FR587_a_name_is_trimmed_and_kept(string given, string kept)
    {
        var result = ProfileRules.DisplayName(given);

        Assert.True(result.IsSuccess);
        Assert.Equal(kept, result.Value);
    }

    [Fact]
    public void FR587_eighty_characters_are_allowed_after_trimming() =>
        Assert.True(ProfileRules.DisplayName("  " + new string('a', 80) + "  ").IsSuccess);

    [Fact]
    public void FR587_an_emoji_counts_as_one_character() =>
        Assert.True(ProfileRules.DisplayName(string.Concat(Enumerable.Repeat("🙂", 80))).IsSuccess);

    [Theory]
    [InlineData(81)]
    [InlineData(200)]
    public void FR587_acceptance_a_name_of_81_characters_is_VALIDATION(int length) =>
        AssertNameRefused(new string('a', length));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t \u00A0")]
    [InlineData(null)]
    public void FR587_acceptance_a_name_of_only_spaces_is_VALIDATION(string? name) => AssertNameRefused(name);

    [Theory]
    [InlineData("Ada\u0000")]
    [InlineData("Ada\nLovelace")]
    [InlineData("Ada\u001BLovelace")]
    [InlineData("Ada\u007F")]
    [InlineData("Ada\u2028Lovelace")]
    public void FR587_a_name_with_a_control_character_is_VALIDATION(string name) => AssertNameRefused(name);

    // ---- FR-590: preferences ----

    [Fact]
    public void FR590_the_defaults_are_system_detailed_and_no_time_zone() =>
        Assert.Equal(new UserPreferenceValues(ThemePreference.System, TimelineVerbosity.Detailed, null), UserPreferenceRules.Defaults);

    [Theory]
    [InlineData("Europe/London", "Europe/London")]
    [InlineData("America/New_York", "America/New_York")]
    [InlineData(" Asia/Tokyo ", "Asia/Tokyo")]
    public void FR590_preferences_with_an_IANA_time_zone_are_kept(string zone, string kept)
    {
        // CI and the images run on Linux (the tz database); a Windows machine with invariant globalization has no IANA ids.
        Assert.SkipUnless(TimeZoneInfo.TryFindSystemTimeZoneById("Europe/London", out var london) && london.HasIanaId, "No IANA time zone data here.");

        var result = UserPreferenceRules.Check(ThemePreference.Dark, TimelineVerbosity.Summary, zone);

        Assert.True(result.IsSuccess);
        Assert.Equal(new UserPreferenceValues(ThemePreference.Dark, TimelineVerbosity.Summary, kept), result.Value);
    }

    [Theory]
    [InlineData("UTC", "UTC")]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void FR590_UTC_or_no_time_zone_is_kept(string? zone, string? kept)
    {
        var result = UserPreferenceRules.Check(ThemePreference.Dark, TimelineVerbosity.Summary, zone);

        Assert.True(result.IsSuccess);
        Assert.Equal(new UserPreferenceValues(ThemePreference.Dark, TimelineVerbosity.Summary, kept), result.Value);
    }

    [Theory]
    [InlineData("Mars/Olympus")]
    [InlineData("GMT Standard Time")]
    [InlineData("Europe/London; DROP TABLE users")]
    public void FR590_a_time_zone_that_isnt_IANA_is_VALIDATION(string zone)
    {
        var result = UserPreferenceRules.Check(ThemePreference.Light, TimelineVerbosity.Detailed, zone);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.Contains(result.Error.Details, d => d.StartsWith("timeZone: ", StringComparison.Ordinal));
    }

    [Fact]
    public void FR590_missing_theme_and_verbosity_are_both_reported()
    {
        var result = UserPreferenceRules.Check(null, (TimelineVerbosity)7, null);

        Assert.True(result.IsFailure);
        Assert.Equal(["theme", "timelineVerbosity"], result.Error!.Details.Select(d => d.Split(':')[0]));
    }

    [Fact]
    public void FR590_the_wire_values_are_the_ones_the_web_app_stored()
    {
        Assert.Equal(["system", "light", "dark"], Enum.GetValues<ThemePreference>().Select(t => Engine.Domain.Common.EnumStrings.ToWire(t)));
        Assert.Equal(["detailed", "summary"], Enum.GetValues<TimelineVerbosity>().Select(v => Engine.Domain.Common.EnumStrings.ToWire(v)));
    }

    // ---- FR-589: picture checks before decoding ----

    [Fact]
    public void FR589_the_type_comes_from_the_bytes()
    {
        Assert.Equal(AvatarImageFormat.Jpeg, AvatarRules.Sniff([0xFF, 0xD8, 0xFF, 0xE0, 0, 0]));
        Assert.Equal(AvatarImageFormat.Png, AvatarRules.Sniff([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        Assert.Equal(AvatarImageFormat.WebP, AvatarRules.Sniff(Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ")));
        Assert.Null(AvatarRules.Sniff(Encoding.ASCII.GetBytes("GIF89a")));
        Assert.Null(AvatarRules.Sniff([]));
    }

    [Fact]
    public void FR589_acceptance_an_SVG_named_me_png_is_AVATAR_INVALID()
    {
        // The file name and Content-Type never reach the rules: only the bytes do.
        var svg = Encoding.UTF8.GetBytes("""<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><script>alert(1)</script></svg>""");

        AssertRefused(AvatarRules.Precheck(svg), AvatarRejection.UnsupportedType);
    }

    [Fact]
    public void FR589_an_empty_upload_is_AVATAR_INVALID() => AssertRefused(AvatarRules.Precheck([]), AvatarRejection.Empty);

    [Fact]
    public void FR589_more_than_2_MB_is_AVATAR_INVALID()
    {
        var upload = new byte[AvatarRules.MaxBytes + 1];
        upload[0] = 0xFF;
        upload[1] = 0xD8;
        upload[2] = 0xFF;

        AssertRefused(AvatarRules.Precheck(upload), AvatarRejection.TooLarge);
        Assert.True(AvatarRules.Precheck(upload.AsSpan(0, AvatarRules.MaxBytes)).IsSuccess);
    }

    [Fact]
    public void FR589_an_animated_PNG_is_AVATAR_INVALID()
    {
        byte[] still = [.. PngSignature, .. Chunk("IHDR", new byte[13]), .. Chunk("IDAT", [0]), .. Chunk("IEND", [])];
        byte[] animated = [.. PngSignature, .. Chunk("IHDR", new byte[13]), .. Chunk("acTL", new byte[8]), .. Chunk("IDAT", [0]), .. Chunk("IEND", [])];

        Assert.True(AvatarRules.Precheck(still).IsSuccess);
        AssertRefused(AvatarRules.Precheck(animated), AvatarRejection.Animated);
    }

    [Fact]
    public void FR589_an_animated_WebP_is_AVATAR_INVALID()
    {
        AssertRefused(AvatarRules.Precheck(WebP(("VP8X", [0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0]))), AvatarRejection.Animated);
        AssertRefused(AvatarRules.Precheck(WebP(("VP8X", new byte[10]), ("ANIM", new byte[6]))), AvatarRejection.Animated);
        Assert.True(AvatarRules.Precheck(WebP(("VP8X", new byte[10]), ("VP8 ", new byte[10]))).IsSuccess);
    }

    [Theory]
    [InlineData(4096, 4096, 1, null)]
    [InlineData(1, 1, 1, null)]
    [InlineData(5000, 100, 1, AvatarRejection.TooManyPixels)]
    [InlineData(100, 4097, 1, AvatarRejection.TooManyPixels)]
    [InlineData(100, 100, 2, AvatarRejection.Animated)]
    [InlineData(0, 100, 1, AvatarRejection.Unreadable)]
    public void FR589_acceptance_the_header_must_be_at_most_4096_px_and_one_frame(int width, int height, int frames, AvatarRejection? expected) =>
        Assert.Equal(expected, AvatarRules.CheckHeader(width, height, frames));

    [Theory]
    [InlineData(400, 200, 100, 0, 200)]
    [InlineData(200, 400, 0, 100, 200)]
    [InlineData(300, 300, 0, 0, 300)]
    [InlineData(301, 300, 0, 0, 300)]
    public void FR589_the_crop_is_the_centred_square(int width, int height, int x, int y, int side) =>
        Assert.Equal((x, y, side), AvatarRules.CentredSquare(width, height));

    [Fact]
    public void FR589_orientations_5_to_8_swap_the_sides() =>
        Assert.Equal([false, false, false, false, true, true, true, true], Enumerable.Range(1, 8).Select(AvatarRules.SwapsSides));

    [Fact]
    public void FR589_the_address_is_the_sha256_of_the_stored_bytes()
    {
        var hash = AvatarRules.ContentHash("abc"u8);

        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash);
        Assert.True(AvatarRules.IsContentHash(hash));
        Assert.Equal("/api/avatars/" + hash, AvatarRules.Url(hash));
        Assert.Null(AvatarRules.Url(null));
    }

    [Theory]
    [InlineData("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
    [InlineData("ba7816bf")]
    [InlineData("../../etc/passwd")]
    [InlineData(null)]
    public void FR589_only_a_lowercase_sha256_is_an_address(string? value) => Assert.False(AvatarRules.IsContentHash(value));

    [Fact]
    public void FR589_AVATAR_INVALID_is_400() => Assert.Equal(400, ErrorCodes.StatusCodeFor(ErrorCodes.AvatarInvalid));

    // ---- FR-588: the Change password page ----

    private static readonly DateTimeOffset Now = new(2026, 12, 16, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, PasswordPageAccess.Allowed)]
    [InlineData(9 * 60, PasswordPageAccess.Allowed)]
    [InlineData(10 * 60, PasswordPageAccess.Allowed)]
    [InlineData((10 * 60) + 1, PasswordPageAccess.SignInAgain)]
    [InlineData(11 * 60, PasswordPageAccess.SignInAgain)]
    [InlineData(-30, PasswordPageAccess.Allowed)]
    [InlineData(-10 * 60, PasswordPageAccess.SignInAgain)]
    public void FR588_acceptance_a_sign_in_older_than_10_minutes_signs_in_again(int secondsAgo, PasswordPageAccess expected) =>
        Assert.Equal(expected, PasswordChangeRules.Access(Now.AddSeconds(-secondsAgo).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), Now));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("soon")]
    [InlineData("-5")]
    [InlineData("99999999999999999999")]
    public void FR588_a_session_without_a_readable_auth_time_signs_in_again(string? claim) =>
        Assert.Equal(PasswordPageAccess.SignInAgain, PasswordChangeRules.Access(claim, Now));

    [Fact]
    public void FR588_an_account_without_a_password_sets_a_first_one()
    {
        Assert.Equal(PasswordChangeMode.Change, PasswordChangeRules.Mode(hasPassword: true));
        Assert.Equal(PasswordChangeMode.SetFirst, PasswordChangeRules.Mode(hasPassword: false));
    }

    [Fact]
    public void FR588_signing_in_again_returns_to_the_password_page()
    {
        Assert.Equal("/account/signin?ReturnUrl=%2Faccount%2Fpassword", PasswordChangeRules.SignInAgainUrl());
        Assert.True(SignInTicketRules.IsReturnUrl("/account/password"));
        Assert.False(SignInTicketRules.IsReturnUrl("/account/password?x=1"));
        Assert.False(SignInTicketRules.IsReturnUrl("/account/passwords"));
        Assert.False(SignInTicketRules.IsReturnUrl("https://evil.example/account/password"));
        Assert.True(SignInTicketRules.IsReturnUrl("/connect/authorize?client_id=tevrin-web"));
        Assert.Equal("/account/password", Tevrin.Auth.Account.AuthReturnUrls.Followable("/account/password"));
    }

    [Fact]
    public void FR588_the_page_is_on_the_issuer() =>
        Assert.Equal("https://auth.tevrin.test/account/password", WebSignInUrls.AccountPassword(new Uri("https://auth.tevrin.test")));

    [Fact]
    public void FR588_a_link_completed_for_the_password_page_continues_there() =>
        Assert.Equal(
            "https://auth.tevrin.test/account/password",
            WebSignInUrls.AuthorizeContinuation(new Uri("https://auth.tevrin.test/"), "/account/password"));

    private static void AssertNameRefused(string? name)
    {
        var result = ProfileRules.DisplayName(name);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.Equal(ProfileRules.NameField, result.Error.Field);
    }

    private static void AssertRefused(Engine.Domain.Common.Result<AvatarImageFormat> result, AvatarRejection rejection)
    {
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.AvatarInvalid, result.Error!.Code);
        Assert.Equal(Engine.Domain.Common.EnumStrings.ToWire(rejection), result.Error.Reason);
    }

    private static byte[] PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static byte[] Chunk(string type, byte[] data)
    {
        var length = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        return [.. length, .. Encoding.ASCII.GetBytes(type), .. data, 0, 0, 0, 0];
    }

    private static byte[] WebP(params (string FourCc, byte[] Data)[] chunks)
    {
        var body = new List<byte>(Encoding.ASCII.GetBytes("WEBP"));
        foreach (var (fourCc, data) in chunks)
        {
            var size = new byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(size, data.Length);
            body.AddRange(Encoding.ASCII.GetBytes(fourCc));
            body.AddRange(size);
            body.AddRange(data);
            if (data.Length % 2 == 1)
            {
                body.Add(0);
            }
        }

        var riffSize = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(riffSize, body.Count);
        return [.. Encoding.ASCII.GetBytes("RIFF"), .. riffSize, .. body];
    }
}
