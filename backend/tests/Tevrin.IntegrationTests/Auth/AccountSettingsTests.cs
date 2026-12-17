using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Tevrin.Api.Features.Account;
using Tevrin.Api.Features.Auth;
using Tevrin.Domain.Accounts;
using Tevrin.Domain.Common;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Auth;

/// <summary>
/// FR-587, FR-589, FR-590 (1.1.0, M122), §6: the account settings endpoints: <c>PATCH /api/auth/me</c> with a name,
/// <c>PUT|DELETE /api/me/avatar</c>, <c>GET /api/avatars/{hash}</c> and <c>GET|PUT /api/me/preferences</c>: success, 400
/// (<c>VALIDATION</c>, <c>AVATAR_INVALID</c> with nothing stored), 401, 403 (API token, antiforgery) and 404.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AccountSettingsTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- FR-587: profile ----

    [Fact]
    public async Task FR587_the_name_is_trimmed_and_saved_and_the_email_is_read_only()
    {
        using var session = await ApiSession.RegisterAsync(factory, name: "Before");

        var response = await ProjectApi.PatchAsync(session.Client, "/api/auth/me", new { name = "  Ada Lovelace  ", email = "other@example.com" });

        var user = await ProjectApi.ReadAsync<UserDto>(response);
        Assert.Equal(("Ada Lovelace", session.User!.Email, false), (user.Name, user.Email, user.CommitCreditOptOut));
        Assert.True(user.HasPassword);
        Assert.Null(user.AvatarUrl);
        Assert.Equal("Ada Lovelace", (await session.Client.GetFromJsonAsync<UserDto>("/api/auth/me", ApiSession.Json, Ct))!.Name);
    }

    [Theory]
    [InlineData(81)]
    [InlineData(0)]
    public async Task FR587_acceptance_a_name_of_81_characters_or_only_spaces_is_400_VALIDATION(int length)
    {
        using var session = await ApiSession.RegisterAsync(factory, name: "Kept");
        var name = length == 0 ? "     " : new string('a', length);

        var response = await ProjectApi.PatchAsync(session.Client, "/api/auth/me", new { name });

        var body = await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.Validation);
        Assert.True(body.GetProperty("errors").TryGetProperty("name", out _));
        Assert.Equal("Kept", (await session.Client.GetFromJsonAsync<UserDto>("/api/auth/me", ApiSession.Json, Ct))!.Name);
    }

    [Fact]
    public async Task FR587_commit_credit_is_changed_alone_and_an_empty_patch_is_400()
    {
        using var session = await ApiSession.RegisterAsync(factory, name: "Credit");

        var changed = await ProjectApi.ReadAsync<UserDto>(await ProjectApi.PatchAsync(session.Client, "/api/auth/me", new { commitCreditOptOut = true }));
        var empty = await ProjectApi.PatchAsync(session.Client, "/api/auth/me", new { });

        Assert.Equal(("Credit", true), (changed.Name, changed.CommitCreditOptOut));
        await Problems.AssertAsync(empty, HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR587_the_name_needs_a_browser_session_and_its_antiforgery_header()
    {
        using var anonymous = new ApiSession(factory);
        using var session = await ApiSession.RegisterAsync(factory);
        session.SendXsrfHeader = false;

        await Problems.AssertAsync(await ProjectApi.PatchAsync(anonymous.Client, "/api/auth/me", new { name = "X" }), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        await Problems.AssertAsync(await ProjectApi.PatchAsync(session.Client, "/api/auth/me", new { name = "X" }), HttpStatusCode.Forbidden, ErrorCodes.Antiforgery);
    }

    // ---- FR-589: profile picture ----

    [Fact]
    public async Task FR589_an_upload_is_stored_as_a_256_px_WebP_and_served_by_its_hash()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        var user = await ProjectApi.ReadAsync<UserDto>(await UploadAsync(session.Client, Jpeg(600, 400), "me.jpg", "image/jpeg"));

        Assert.True(user.AvatarUploaded);
        Assert.StartsWith("/api/avatars/", user.AvatarUrl, StringComparison.Ordinal);
        var hash = user.AvatarUrl!["/api/avatars/".Length..];
        Assert.True(AvatarRules.IsContentHash(hash));
        Assert.Equal(user.AvatarUrl, (await session.Client.GetFromJsonAsync<UserDto>("/api/auth/me", ApiSession.Json, Ct))!.AvatarUrl);

        using var served = await session.Client.GetAsync(new Uri(user.AvatarUrl, UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal("image/webp", served.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", Assert.Single(served.Headers.GetValues("X-Content-Type-Options")));
        var cache = served.Headers.CacheControl!;
        Assert.True(cache.Private);
        Assert.Equal(TimeSpan.FromDays(365), cache.MaxAge);
        Assert.Contains(cache.Extensions, e => e.Name == "immutable");
        Assert.False(cache.Public);
        var bytes = await served.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal(hash, AvatarRules.ContentHash(bytes));
        using var codec = SKCodec.Create(SKData.CreateCopy(bytes));
        Assert.Equal((256, 256), (codec.Info.Width, codec.Info.Height));
    }

    [Fact]
    public async Task FR589_acceptance_a_JPEG_with_GPS_data_is_served_with_no_metadata()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        const string marker = "GPS-MARKER-51.5074N";
        var jpeg = WithAppSegment(Jpeg(300, 300), "Exif\0\0MM\0*\0\0\0\b" + marker);

        var user = await ProjectApi.ReadAsync<UserDto>(await UploadAsync(session.Client, jpeg, "holiday.jpg", "image/jpeg"));
        var served = await session.Client.GetByteArrayAsync(new Uri(user.AvatarUrl!, UriKind.Relative), Ct);

        Assert.DoesNotContain(marker, Encoding.Latin1.GetString(served), StringComparison.Ordinal);
        Assert.DoesNotContain("Exif", Encoding.Latin1.GetString(served), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR589_acceptance_an_SVG_named_me_png_is_AVATAR_INVALID_and_nothing_is_stored()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        var svg = Encoding.UTF8.GetBytes("""<svg xmlns="http://www.w3.org/2000/svg" onload="alert(1)"/>""");

        var response = await UploadAsync(session.Client, svg, "me.png", "image/png");

        var body = await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.AvatarInvalid);
        Assert.Equal("unsupported_type", body.GetProperty("reason").GetString());
        Assert.False(await HasAvatarAsync(session.User!.Id));
    }

    [Fact]
    public async Task FR589_acceptance_a_5000_px_picture_is_AVATAR_INVALID_and_nothing_is_stored()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        var response = await UploadAsync(session.Client, Png(5000, 4), "wide.png", "image/png");

        var body = await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.AvatarInvalid);
        Assert.Equal("too_many_pixels", body.GetProperty("reason").GetString());
        Assert.False(await HasAvatarAsync(session.User!.Id));
    }

    [Fact]
    public async Task FR589_more_than_2_MB_or_no_file_is_AVATAR_INVALID()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        var large = new byte[AvatarRules.MaxBytes + 10];
        large[0] = 0xFF;
        large[1] = 0xD8;
        large[2] = 0xFF;

        var tooLarge = await Problems.AssertAsync(await UploadAsync(session.Client, large, "big.jpg", "image/jpeg"), HttpStatusCode.BadRequest, ErrorCodes.AvatarInvalid);
        using var noFile = new MultipartFormDataContent { { new StringContent("x"), "other" } };
        var empty = await Problems.AssertAsync(await session.Client.PutAsync("/api/me/avatar", noFile, Ct), HttpStatusCode.BadRequest, ErrorCodes.AvatarInvalid);

        Assert.Equal(("too_large", "empty"), (tooLarge.GetProperty("reason").GetString(), empty.GetProperty("reason").GetString()));
        Assert.False(await HasAvatarAsync(session.User!.Id));
    }

    [Fact]
    public async Task FR589_a_request_that_isnt_multipart_is_AVATAR_INVALID()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        using var raw = new ByteArrayContent(Jpeg(64, 64));
        raw.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");

        var json = await Problems.AssertAsync(await session.Client.PutAsJsonAsync("/api/me/avatar", new { file = "x" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.AvatarInvalid);
        var bytes = await Problems.AssertAsync(await session.Client.PutAsync("/api/me/avatar", raw, Ct), HttpStatusCode.BadRequest, ErrorCodes.AvatarInvalid);

        Assert.Equal(("empty", "empty"), (json.GetProperty("reason").GetString(), bytes.GetProperty("reason").GetString()));
        Assert.False(await HasAvatarAsync(session.User!.Id));
    }

    [Fact]
    public async Task FR589_uploads_are_limited_to_10_per_10_minutes_per_user()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        using var other = await ApiSession.RegisterAsync(factory);
        var svg = Encoding.UTF8.GetBytes("<svg/>");
        for (var i = 0; i < 10; i++)
        {
            // Refused uploads count too.
            await Problems.AssertAsync(await UploadAsync(session.Client, svg, "me.svg", "image/svg+xml"), HttpStatusCode.BadRequest, ErrorCodes.AvatarInvalid);
        }

        var limited = await UploadAsync(session.Client, Jpeg(64, 64), "me.jpg", "image/jpeg");

        await Problems.AssertAsync(limited, HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        Assert.True(limited.Headers.RetryAfter is not null);
        Assert.False(await HasAvatarAsync(session.User!.Id));
        // The limit is per user: another account still uploads.
        Assert.True((await ProjectApi.ReadAsync<UserDto>(await UploadAsync(other.Client, Jpeg(64, 64), "me.jpg", "image/jpeg"))).AvatarUploaded);
    }

    [Fact]
    public async Task FR589_a_new_upload_replaces_the_old_and_delete_removes_it()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        var first = await ProjectApi.ReadAsync<UserDto>(await UploadAsync(session.Client, Jpeg(300, 300), "a.jpg", "image/jpeg"));
        var second = await ProjectApi.ReadAsync<UserDto>(await UploadAsync(session.Client, Png(320, 200), "b.png", "image/png"));

        Assert.NotEqual(first.AvatarUrl, second.AvatarUrl);
        await Problems.AssertAsync(await session.Client.GetAsync(new Uri(first.AvatarUrl!, UriKind.Relative), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);

        var removed = await ProjectApi.ReadAsync<UserDto>(await session.Client.DeleteAsync(new Uri("/api/me/avatar", UriKind.Relative), Ct));
        var again = await ProjectApi.ReadAsync<UserDto>(await session.Client.DeleteAsync(new Uri("/api/me/avatar", UriKind.Relative), Ct));

        Assert.Equal((null, false, null), (removed.AvatarUrl, removed.AvatarUploaded, again.AvatarUrl));
        Assert.False(await HasAvatarAsync(session.User!.Id));
        await Problems.AssertAsync(await session.Client.GetAsync(new Uri(second.AvatarUrl!, UriKind.Relative), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR589_another_signed_in_user_sees_the_picture_and_an_anonymous_one_gets_401()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        using var other = await ApiSession.RegisterAsync(factory);
        using var anonymous = new ApiSession(factory);
        var user = await ProjectApi.ReadAsync<UserDto>(await UploadAsync(owner.Client, Jpeg(256, 256), "me.jpg", "image/jpeg"));

        Assert.Equal(HttpStatusCode.OK, (await other.Client.GetAsync(new Uri(user.AvatarUrl!, UriKind.Relative), Ct)).StatusCode);
        await Problems.AssertAsync(await anonymous.Client.GetAsync(new Uri(user.AvatarUrl!, UriKind.Relative), Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        await Problems.AssertAsync(await other.Client.GetAsync(new Uri("/api/avatars/not-a-hash", UriKind.Relative), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await other.Client.GetAsync(new Uri("/api/avatars/" + new string('0', 64), UriKind.Relative), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task FR589_uploads_need_a_browser_session_and_the_antiforgery_header()
    {
        using var anonymous = new ApiSession(factory);
        using var session = await ApiSession.RegisterAsync(factory);
        session.SendXsrfHeader = false;

        await Problems.AssertAsync(await UploadAsync(anonymous.Client, Jpeg(64, 64), "a.jpg", "image/jpeg"), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        await Problems.AssertAsync(await UploadAsync(session.Client, Jpeg(64, 64), "a.jpg", "image/jpeg"), HttpStatusCode.Forbidden, ErrorCodes.Antiforgery);
        Assert.False(await HasAvatarAsync(session.User!.Id));
    }

    [Fact]
    public async Task FR589_an_api_token_cant_change_the_picture_or_preferences()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        var token = await CreateTokenAsync(session);
        using var bearer = ApiSession.BearerClient(factory, token);

        await Problems.AssertAsync(await UploadAsync(bearer, Jpeg(64, 64), "a.jpg", "image/jpeg"), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await bearer.GetAsync(new Uri("/api/me/preferences", UriKind.Relative), Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
    }

    // ---- FR-590: preferences ----

    [Fact]
    public async Task FR590_preferences_start_at_the_defaults()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        var preferences = await session.Client.GetFromJsonAsync<UserPreferencesDto>("/api/me/preferences", ApiSession.Json, Ct);

        Assert.Equal(new UserPreferencesDto(ThemePreference.System, TimelineVerbosity.Detailed, null, null), preferences);
    }

    [Fact]
    public async Task FR590_updatedAt_is_null_until_the_first_save_and_then_set()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        using var before = JsonDocument.Parse(await session.Client.GetStringAsync(new Uri("/api/me/preferences", UriKind.Relative), Ct));
        Assert.Equal(JsonValueKind.Null, before.RootElement.GetProperty("updatedAt").ValueKind);

        var saved = await ProjectApi.ReadAsync<UserPreferencesDto>(await session.Client.PutAsJsonAsync(
            "/api/me/preferences", new { theme = "system", timelineVerbosity = "detailed" }, Ct));
        var after = await session.Client.GetFromJsonAsync<UserPreferencesDto>("/api/me/preferences", ApiSession.Json, Ct);

        Assert.NotNull(saved.UpdatedAt);
        Assert.Equal(saved, after); // saved as the default, and now told apart from never saved
    }

    [Fact]
    public async Task FR590_acceptance_dark_chosen_in_one_browser_opens_dark_in_another()
    {
        using var first = await ApiSession.RegisterAsync(factory);
        using var second = await ApiSession.LoginAsync(factory, first.User!.Email);

        var saved = await ProjectApi.ReadAsync<UserPreferencesDto>(await first.Client.PutAsJsonAsync(
            "/api/me/preferences", new { theme = "dark", timelineVerbosity = "summary", timeZone = "Europe/London" }, Ct));
        var elsewhere = await second.Client.GetFromJsonAsync<UserPreferencesDto>("/api/me/preferences", ApiSession.Json, Ct);

        var expected = new UserPreferencesDto(ThemePreference.Dark, TimelineVerbosity.Summary, "Europe/London", saved.UpdatedAt);
        Assert.NotNull(saved.UpdatedAt);
        Assert.Equal(expected, saved);
        Assert.Equal(expected, elsewhere);
        using var raw = JsonDocument.Parse(await second.Client.GetStringAsync(new Uri("/api/me/preferences", UriKind.Relative), Ct));
        Assert.Equal(("dark", "summary"), (raw.RootElement.GetProperty("theme").GetString(), raw.RootElement.GetProperty("timelineVerbosity").GetString()));
    }

    [Fact]
    public async Task FR590_a_second_put_replaces_and_an_empty_time_zone_clears()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        await ProjectApi.ReadAsync<UserPreferencesDto>(await session.Client.PutAsJsonAsync(
            "/api/me/preferences", new { theme = "light", timelineVerbosity = "summary", timeZone = "Asia/Tokyo" }, Ct));

        var replaced = await ProjectApi.ReadAsync<UserPreferencesDto>(await session.Client.PutAsJsonAsync(
            "/api/me/preferences", new { theme = "system", timelineVerbosity = "detailed", timeZone = "" }, Ct));

        Assert.Equal(new UserPreferencesDto(ThemePreference.System, TimelineVerbosity.Detailed, null, replaced.UpdatedAt), replaced);
        Assert.NotNull(replaced.UpdatedAt);
        Assert.Equal(1, await ProjectApi.WithDbAsync(factory, db => db.UserPreferences.CountAsync(p => p.UserId == session.User!.Id, Ct)));
    }

    [Fact]
    public async Task FR590_an_unknown_time_zone_or_a_missing_theme_is_400_VALIDATION()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        var zone = await Problems.AssertAsync(await session.Client.PutAsJsonAsync(
            "/api/me/preferences", new { theme = "dark", timelineVerbosity = "summary", timeZone = "Mars/Olympus" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        var missing = await Problems.AssertAsync(await session.Client.PutAsJsonAsync(
            "/api/me/preferences", new { timelineVerbosity = "summary" }, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        Assert.True(zone.GetProperty("errors").TryGetProperty("timeZone", out _));
        Assert.True(missing.GetProperty("errors").TryGetProperty("theme", out _));
        Assert.Equal(new UserPreferencesDto(ThemePreference.System, TimelineVerbosity.Detailed, null, null),
            await session.Client.GetFromJsonAsync<UserPreferencesDto>("/api/me/preferences", ApiSession.Json, Ct));
    }

    [Fact]
    public async Task FR590_an_unknown_theme_value_is_400()
    {
        using var session = await ApiSession.RegisterAsync(factory);

        var response = await session.Client.PutAsJsonAsync("/api/me/preferences", new { theme = "sepia", timelineVerbosity = "summary" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task FR590_preferences_need_a_browser_session_and_the_antiforgery_header()
    {
        using var anonymous = new ApiSession(factory);
        using var session = await ApiSession.RegisterAsync(factory);
        session.SendXsrfHeader = false;
        var body = new { theme = "dark", timelineVerbosity = "summary" };

        await Problems.AssertAsync(await anonymous.Client.GetAsync(new Uri("/api/me/preferences", UriKind.Relative), Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        await Problems.AssertAsync(await session.Client.PutAsJsonAsync("/api/me/preferences", body, Ct), HttpStatusCode.Forbidden, ErrorCodes.Antiforgery);
    }

    [Fact]
    public async Task FR589_FR590_the_picture_and_preferences_go_with_the_user()
    {
        using var session = await ApiSession.RegisterAsync(factory);
        await ProjectApi.ReadAsync<UserDto>(await UploadAsync(session.Client, Jpeg(64, 64), "a.jpg", "image/jpeg"));
        await ProjectApi.ReadAsync<UserPreferencesDto>(await session.Client.PutAsJsonAsync("/api/me/preferences", new { theme = "dark", timelineVerbosity = "summary" }, Ct));
        var userId = session.User!.Id;

        await ProjectApi.WithDbAsync(factory, db => db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(Ct));

        Assert.False(await HasAvatarAsync(userId));
        Assert.False(await ProjectApi.WithDbAsync(factory, db => db.UserPreferences.AnyAsync(p => p.UserId == userId, Ct)));
    }

    // ---- FR-588: where Security links ----

    [Fact]
    public async Task FR588_providers_give_the_auth_hosts_password_page()
    {
        using var session = new ApiSession(factory);

        var providers = await session.Client.GetFromJsonAsync<AuthProvidersDto>("/api/auth/providers", ApiSession.Json, Ct);

        Assert.EndsWith("/account/password", providers!.PasswordUrl, StringComparison.Ordinal);
        Assert.StartsWith("http", providers.PasswordUrl, StringComparison.Ordinal);
    }

    private static async Task<HttpResponseMessage> UploadAsync(HttpClient client, byte[] bytes, string fileName, string contentType)
    {
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(content, "file", fileName);
        return await client.PutAsync("/api/me/avatar", form, Ct);
    }

    private Task<bool> HasAvatarAsync(Guid userId) =>
        ProjectApi.WithDbAsync(factory, db => db.UserAvatars.AnyAsync(a => a.UserId == userId, Ct));

    private static async Task<string> CreateTokenAsync(ApiSession session)
    {
        var response = await session.Client.PostAsJsonAsync("/api/me/tokens", new { name = "cli" }, Ct);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.True(response.IsSuccessStatusCode, body.RootElement.ToString());
        return body.RootElement.GetProperty("token").GetString()!;
    }

    private static byte[] Jpeg(int width, int height) => Encode(width, height, SKEncodedImageFormat.Jpeg);

    private static byte[] Png(int width, int height) => Encode(width, height, SKEncodedImageFormat.Png);

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor((byte)(width % 256), 120, (byte)(height % 256)));
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary><paramref name="jpeg"/> with an APP1 segment holding <paramref name="text"/> right after its SOI.</summary>
    private static byte[] WithAppSegment(byte[] jpeg, string text)
    {
        var payload = Encoding.Latin1.GetBytes(text);
        var length = payload.Length + 2;
        return [.. jpeg[..2], 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload, .. jpeg[2..]];
    }
}
