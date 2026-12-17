using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Notifications;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Notifications;

/// <summary>
/// FR-592 (1.1.0, M123), §4.142, §6 <c>/api/me/notification-channels</c>: personal channels (limit, address checks, secret
/// storage, browser session, ownership, the test message and its rate limit) and their deliveries, with no doubles.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class PersonalChannelTests(TevrinApiFactory factory)
{
    private const string Channels = "/api/me/notification-channels";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private NotificationTestApp Test => NotificationTestApp.For(factory);

    private static string SlackUrl() => $"https://hooks.slack.com/services/T0/B0/{Guid.NewGuid():N}";

    private static async Task<PersonalNotificationChannelDto> CreateAsync(ApiSession user, object body) =>
        await ProjectApi.ReadAsync<PersonalNotificationChannelDto>(await user.Client.PostAsJsonAsync(Channels, body, ApiSession.Json, Ct), HttpStatusCode.Created);

    [Fact]
    public async Task FR592_A_Slack_channel_is_stored_with_its_URL_encrypted_and_never_returned()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);
        var url = SlackUrl();

        var created = await CreateAsync(user, new { type = "slack", secret = url, events = NotificationScenario.Ev("gate_required", "run_failed") });

        Assert.Equal((NotificationChannelType.Slack, "hooks.slack.com/…", true), (created.Type, created.Target, created.HasSecret));
        Assert.Equal([NotificationRuleEvent.GateRequired, NotificationRuleEvent.RunFailed], created.Events);
        var listed = await ProjectApi.ReadAsync<PersonalNotificationChannelsDto>(await user.Client.GetAsync(Channels, Ct));
        Assert.Equal((5, created.Id), (listed.MaxChannels, Assert.Single(listed.Channels).Id));
        Assert.DoesNotContain(url, await (await user.Client.GetAsync(Channels, Ct)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var row = await ProjectApi.WithDbAsync(Test.Factory, db => db.UserNotificationChannels.AsNoTracking().SingleAsync(c => c.Id == created.Id, Ct));
        Assert.NotNull(row.SecretEncrypted);
        Assert.DoesNotContain(url, row.SecretEncrypted, StringComparison.Ordinal);
        Assert.DoesNotContain(url, row.Target, StringComparison.Ordinal);
        var audit = await ProjectApi.WithDbAsync(Test.Factory, db => db.Events.AsNoTracking()
            .Where(e => e.ProjectId == null && e.Type == EventTypes.NotificationChannelChanged && e.Actor == user.User!.Id.ToString())
            .ToListAsync(Ct));
        var record = Assert.Single(audit);
        Assert.Contains(created.Id.ToString(), record.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain(url, record.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR592_Addresses_follow_the_project_channel_checks()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);

        await Problems.AssertAsync(await user.Client.PostAsJsonAsync(Channels, new { type = "email", target = "nope", events = Array.Empty<string>() }, ApiSession.Json, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await user.Client.PostAsJsonAsync(Channels, new { type = "webhook", target = "http://example.test/hook", secret = "s", events = Array.Empty<string>() }, ApiSession.Json, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await user.Client.PostAsJsonAsync(Channels, new { type = "webhook", target = "https://example.test/hook", events = Array.Empty<string>() }, ApiSession.Json, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await user.Client.PostAsJsonAsync(Channels, new { type = "teams", events = Array.Empty<string>() }, ApiSession.Json, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await user.Client.PostAsJsonAsync(Channels, new { type = "email", target = "a@example.test", events = NotificationScenario.Ev("run_failed", "run_failed") }, ApiSession.Json, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await user.Client.PostAsJsonAsync(Channels, new { type = "email", target = "a@example.test", events = NotificationScenario.Ev("nope") }, ApiSession.Json, Ct), HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR592_The_sixth_channel_is_LIMIT_EXCEEDED()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);
        for (var i = 0; i < 5; i++)
        {
            await CreateAsync(user, new { type = "email", target = $"ops{i}@example.test", events = Array.Empty<string>() });
        }

        await Problems.AssertAsync(
            await user.Client.PostAsJsonAsync(Channels, new { type = "email", target = "ops6@example.test", events = Array.Empty<string>() }, ApiSession.Json, Ct),
            HttpStatusCode.Conflict, ErrorCodes.LimitExceeded);
        Assert.Equal(5, (await ProjectApi.ReadAsync<PersonalNotificationChannelsDto>(await user.Client.GetAsync(Channels, Ct))).Channels.Count);
    }

    [Fact]
    public async Task FR592_A_channel_can_change_its_events_and_address_and_be_removed()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);
        var created = await CreateAsync(user, new { type = "webhook", target = "https://hooks.example.test/a", secret = "signing-secret", events = NotificationScenario.Ev("gate_required") });

        var updated = await ProjectApi.ReadAsync<PersonalNotificationChannelDto>(await ProjectApi.PatchAsync(user.Client, $"{Channels}/{created.Id}", new { target = "https://hooks.example.test/b", events = NotificationScenario.Ev("release_failed") }));
        Assert.Equal(("https://hooks.example.test/b", true), (updated.Target, updated.HasSecret));
        Assert.Equal([NotificationRuleEvent.ReleaseFailed], updated.Events);

        await Problems.AssertAsync(await ProjectApi.PatchAsync(user.Client, $"{Channels}/{created.Id}", new { clearSecret = true }), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        Assert.Equal(HttpStatusCode.NoContent, (await user.Client.DeleteAsync(new Uri($"{Channels}/{created.Id}", UriKind.Relative), Ct)).StatusCode);
        Assert.Empty((await ProjectApi.ReadAsync<PersonalNotificationChannelsDto>(await user.Client.GetAsync(Channels, Ct))).Channels);
    }

    [Fact]
    public async Task FR592_Another_users_channel_is_not_found()
    {
        using var owner = await ApiSession.RegisterAsync(Test.Factory);
        using var other = await ApiSession.RegisterAsync(Test.Factory);
        var created = await CreateAsync(owner, new { type = "email", target = "ops@example.test", events = Array.Empty<string>() });

        await Problems.AssertAsync(await ProjectApi.PatchAsync(other.Client, $"{Channels}/{created.Id}", new { events = Array.Empty<string>() }), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await other.Client.DeleteAsync(new Uri($"{Channels}/{created.Id}", UriKind.Relative), Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await other.Client.PostAsync(new Uri($"{Channels}/{created.Id}/test", UriKind.Relative), null, Ct), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        Assert.Empty((await ProjectApi.ReadAsync<PersonalNotificationChannelsDto>(await other.Client.GetAsync(Channels, Ct))).Channels);
    }

    [Fact]
    public async Task FR592_Channels_need_a_browser_session()
    {
        using var anonymous = Test.Factory.CreateClient();
        await Problems.AssertAsync(await anonymous.GetAsync(Channels, Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);

        using var user = await ApiSession.RegisterAsync(Test.Factory);
        using var pat = ApiSession.BearerClient(Test.Factory, await Apps.AppAccessApi.PatAsync(user));
        await Problems.AssertAsync(await pat.GetAsync(Channels, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(
            await pat.PostAsJsonAsync(Channels, new { type = "email", target = "ops@example.test", events = Array.Empty<string>() }, ApiSession.Json, Ct),
            HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task FR592_The_test_button_sends_one_message_and_is_rate_limited()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);
        var url = SlackUrl();
        var created = await CreateAsync(user, new { type = "slack", secret = url, events = Array.Empty<string>() });

        var result = await ProjectApi.ReadAsync<PersonalNotificationChannelTestDto>(await user.Client.PostAsync(new Uri($"{Channels}/{created.Id}/test", UriKind.Relative), null, Ct));

        Assert.Equal((true, (string?)null), (result.Sent, result.Error));
        Assert.Single(Test.Http.To(url));
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await user.Client.PostAsync(new Uri($"{Channels}/{created.Id}/test", UriKind.Relative), null, Ct)).StatusCode);
        }

        await Problems.AssertAsync(await user.Client.PostAsync(new Uri($"{Channels}/{created.Id}/test", UriKind.Relative), null, Ct), HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        Assert.Equal(5, Test.Http.To(url).Count);
    }

    // ---- deliveries (§4.142's example 2) ----

    [Fact]
    public async Task FR592_Example_2_A_personal_and_a_project_Slack_channel_with_the_same_address_send_one_message()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var id = fixture.Project.Id;
        var owner = fixture.Owner.User!;
        await ProjectApi.WithDbAsync(app, db => db.Users.Where(u => u.Id == owner.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, true), Ct));
        var slack = SlackUrl();
        await NotificationScenario.ConfigureChannelsAsync(fixture.Owner.Client, id, new { type = "slack", secret = slack, events = NotificationScenario.Ev("gate_required") });
        await CreateAsync(fixture.Owner, new { type = "slack", secret = slack, events = NotificationScenario.Ev("gate_required", "gate_reminder", "gate_overdue", "artifact_ready") });

        await NotificationScenario.PendingSpecGateAsync(app, fixture);
        await NotificationJobs.RunQueuedAsync(app, id);

        Assert.Single(await NotificationJobs.InAppAsync(app, id), n => n.UserId == owner.Id);
        Assert.Single(Test.Email.Sent, m => m.To == owner.Email);
        Assert.Single(Test.Http.To(slack));
        var deliveries = await NotificationJobs.DeliveriesAsync(app, id);
        Assert.Equal(2, deliveries.Count);
        Assert.Single(deliveries, d => d.Channel.StartsWith("slack:", StringComparison.Ordinal));
        Assert.DoesNotContain(deliveries, d => d.Channel.StartsWith("personal:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR592_A_personal_channel_receives_its_events_from_every_project_and_nothing_else()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var id = fixture.Project.Id;
        var gates = SlackUrl();
        var releases = SlackUrl();
        var personal = await CreateAsync(fixture.Owner, new { type = "slack", secret = gates, events = NotificationScenario.Ev("gate_required") });
        await CreateAsync(fixture.Viewer, new { type = "slack", secret = releases, events = NotificationScenario.Ev("gate_required") });

        await NotificationScenario.PendingSpecGateAsync(app, fixture);
        await NotificationJobs.RunQueuedAsync(app, id);

        Assert.Single(Test.Http.To(gates));
        Assert.Empty(Test.Http.To(releases)); // a Viewer isn't asked to decide gates
        var delivery = Assert.Single(await NotificationJobs.DeliveriesAsync(app, id));
        Assert.Equal(($"personal:{personal.Id:D}", NotificationDeliveryStatus.Sent), (delivery.Channel, delivery.Status));
    }

    [Fact]
    public async Task FR592_A_removed_personal_channel_skips_its_waiting_delivery()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var id = fixture.Project.Id;
        var slack = SlackUrl();
        Test.Http.Script(slack, HttpStatusCode.ServiceUnavailable);
        var personal = await CreateAsync(fixture.Owner, new { type = "slack", secret = slack, events = NotificationScenario.Ev("gate_required") });

        await NotificationScenario.PendingSpecGateAsync(app, fixture);
        await NotificationJobs.RunQueuedAsync(app, id);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Owner.Client.DeleteAsync(new Uri($"{Channels}/{personal.Id}", UriKind.Relative), Ct)).StatusCode);
        await NotificationJobs.MakeDueAsync(app, id);
        await NotificationJobs.RetryDueDeliveriesAsync(app);

        Assert.Equal(NotificationDeliveryStatus.Skipped, Assert.Single(await NotificationJobs.DeliveriesAsync(app, id)).Status);
        Assert.Single(Test.Http.To(slack));
    }

    [Fact]
    public async Task FR592_A_masked_Slack_target_sent_back_keeps_the_saved_URL()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);
        var url = SlackUrl();
        var created = await CreateAsync(user, new { type = "slack", secret = url, events = Array.Empty<string>() });

        var updated = await ProjectApi.ReadAsync<PersonalNotificationChannelDto>(await ProjectApi.PatchAsync(user.Client, $"{Channels}/{created.Id}", new { target = created.Target, events = NotificationScenario.Ev("run_failed") }));
        Assert.Equal(("hooks.slack.com/…", true), (updated.Target, updated.HasSecret));

        var result = await ProjectApi.ReadAsync<PersonalNotificationChannelTestDto>(await user.Client.PostAsync(new Uri($"{Channels}/{created.Id}/test", UriKind.Relative), null, Ct));
        Assert.True(result.Sent);
        Assert.Single(Test.Http.To(url));
    }

    private sealed class ThrowingTeamsSender : INotificationChannelSender
    {
        public NotificationChannelType Type => NotificationChannelType.Teams;

        public Task<ChannelSendResult> SendAsync(NotificationChannelConfig channel, ChannelMessage message, CancellationToken cancellationToken) =>
            throw new HttpRequestException("POST https://outlook.office.com/webhook/secret-path failed");
    }

    [Fact]
    public async Task FR592_A_test_whose_sender_throws_answers_not_sent_with_a_safe_reason()
    {
        var app = Test.Factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            foreach (var teams in services.Where(d => d.ImplementationType == typeof(TeamsChannelSender)).ToList())
            {
                services.Remove(teams);
            }

            services.AddScoped<INotificationChannelSender, ThrowingTeamsSender>();
        }));
        using var user = await ApiSession.RegisterAsync(app);
        var created = await CreateAsync(user, new { type = "teams", secret = "https://outlook.office.com/webhook/secret-path", events = Array.Empty<string>() });

        var result = await ProjectApi.ReadAsync<PersonalNotificationChannelTestDto>(await user.Client.PostAsync(new Uri($"{Channels}/{created.Id}/test", UriKind.Relative), null, Ct));

        Assert.False(result.Sent);
        Assert.Equal("Unexpected HttpRequestException.", result.Error);
    }

    [Fact]
    public async Task FR592_A_Viewers_personal_channel_hears_non_actionable_events_of_the_project()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var id = fixture.Project.Id;
        var slack = SlackUrl();
        var personal = await CreateAsync(fixture.Viewer, new { type = "slack", secret = slack, events = NotificationScenario.Ev("run_failed") });

        await ProjectApi.WithDbAsync(app, async db =>
        {
            db.AddEvent(EventTypes.RunFailed, id, new { agent = "spec_generator", errorCode = "PROVIDER_ERROR" }, SystemActor.Name, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(Ct);
        });
        await NotificationJobs.RunQueuedAsync(app, id);

        Assert.Single(Test.Http.To(slack));
        Assert.DoesNotContain(await NotificationJobs.InAppAsync(app, id), n => n.UserId == fixture.Viewer.User!.Id); // in app stays with the Owners
        Assert.Equal($"personal:{personal.Id:D}", Assert.Single(await NotificationJobs.DeliveriesAsync(app, id)).Channel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FR592_A_retry_is_skipped_once_the_user_left_the_project_or_can_no_longer_act(bool demoted)
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var id = fixture.Project.Id;
        var owner = fixture.Owner.User!.Id;
        var slack = SlackUrl();
        Test.Http.Script(slack, HttpStatusCode.ServiceUnavailable);
        await CreateAsync(fixture.Owner, new { type = "slack", secret = slack, events = NotificationScenario.Ev("gate_required") });

        await NotificationScenario.PendingSpecGateAsync(app, fixture);
        await NotificationJobs.RunQueuedAsync(app, id);
        Assert.Single(Test.Http.To(slack));
        await ProjectApi.WithDbAsync(app, db => demoted
            ? db.ProjectMembers.Where(m => m.ProjectId == id && m.UserId == owner).ExecuteUpdateAsync(u => u.SetProperty(m => m.Role, ProjectRole.Contributor), Ct)
            : db.ProjectMembers.Where(m => m.ProjectId == id && m.UserId == owner).ExecuteDeleteAsync(Ct));
        await NotificationJobs.MakeDueAsync(app, id);
        await NotificationJobs.RetryDueDeliveriesAsync(app);

        var delivery = Assert.Single(await NotificationJobs.DeliveriesAsync(app, id));
        Assert.Equal(NotificationDeliveryStatus.Skipped, delivery.Status);
        Assert.Single(Test.Http.To(slack)); // nothing more sent, so no approve or reject link after the change
    }
}
