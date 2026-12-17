using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Notifications;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Notifications;
using Tevrin.Infrastructure.Persistence;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Notifications;

/// <summary>
/// FR-591 (1.1.0, M123), §4.142, §6 <c>/api/me/notification-rules</c>: the notification table, its storage, the old
/// preferences route mapped onto it, the deliveries of §4.142's examples, and the daily digest.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class NotificationRuleTests(TevrinApiFactory factory)
{
    private const string Rules = "/api/me/notification-rules";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private NotificationTestApp Test => NotificationTestApp.For(factory);

    private static Task<int> VerifyEmailAsync(WebApplicationFactory<Program> app, Guid userId) =>
        ProjectApi.WithDbAsync(app, db => db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, true), Ct));

    private static NotificationRuleDto Rule(NotificationRulesDto table, NotificationRuleEvent ruleEvent) =>
        table.Groups.SelectMany(g => g.Events).Single(e => e.Event == ruleEvent);

    [Fact]
    public async Task FR591_The_table_lists_every_event_by_group_with_the_defaults()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);

        var table = await ProjectApi.ReadAsync<NotificationRulesDto>(await user.Client.GetAsync(Rules, Ct));

        Assert.Equal(Enum.GetValues<NotificationRuleGroup>(), table.Groups.Select(g => g.Group));
        Assert.Equal(Enum.GetValues<NotificationRuleEvent>().Length, table.Groups.Sum(g => g.Events.Count));
        Assert.Equal((true, EmailDelivery.Now, false), (Rule(table, NotificationRuleEvent.GateRequired).InApp, Rule(table, NotificationRuleEvent.GateRequired).Email, Rule(table, NotificationRuleEvent.GateRequired).Locked));
        Assert.Equal(EmailDelivery.Digest, Rule(table, NotificationRuleEvent.RunFinished).Email);
        Assert.True(Rule(table, NotificationRuleEvent.PasswordChanged).Locked);
        Assert.Equal((NotificationEmailStatus.AddressNotVerified, 8, 5), (table.EmailStatus, table.DigestHour, table.MaxPersonalChannels));

        await VerifyEmailAsync(Test.Factory, user.User!.Id);
        Assert.Equal(NotificationEmailStatus.Ready, (await ProjectApi.ReadAsync<NotificationRulesDto>(await user.Client.GetAsync(Rules, Ct))).EmailStatus);
    }

    [Fact]
    public async Task FR591_Without_SMTP_the_email_column_says_so()
    {
        var withoutSmtp = NotificationTestApp.For(factory, smtpConfigured: false);
        using var user = await ApiSession.RegisterAsync(withoutSmtp.Factory);

        var table = await ProjectApi.ReadAsync<NotificationRulesDto>(await user.Client.GetAsync(Rules, Ct));

        Assert.Equal(NotificationEmailStatus.SmtpNotConfigured, table.EmailStatus);
    }

    [Fact]
    public async Task FR591_Only_choices_that_differ_from_the_default_are_stored_and_a_new_table_replaces_them()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);
        var userId = user.User!.Id;

        var saved = await ProjectApi.ReadAsync<NotificationRulesDto>(await user.Client.PutAsJsonAsync(Rules, new
        {
            rules = new object[]
            {
                new { @event = "gate_required", inApp = true, email = "now" },
                new { @event = "run_finished", inApp = true, email = "now" },
                new { @event = "preview_ready", inApp = false, email = "off" },
            },
        }, ApiSession.Json, Ct));

        Assert.Equal(EmailDelivery.Now, Rule(saved, NotificationRuleEvent.RunFinished).Email);
        Assert.False(Rule(saved, NotificationRuleEvent.PreviewReady).InApp);
        var stored = await ProjectApi.WithDbAsync(Test.Factory, db => db.UserNotificationRules.AsNoTracking().Where(r => r.UserId == userId).ToListAsync(Ct));
        Assert.Equal([NotificationRuleEvent.PreviewReady, NotificationRuleEvent.RunFinished], stored.Select(r => r.Event).Order()); // the database orders by the stored text

        var read = await ProjectApi.ReadAsync<NotificationRulesDto>(await user.Client.GetAsync(Rules, Ct));
        Assert.Equal(EmailDelivery.Now, Rule(read, NotificationRuleEvent.RunFinished).Email);

        var reset = await ProjectApi.ReadAsync<NotificationRulesDto>(await user.Client.PutAsJsonAsync(Rules, new { rules = Array.Empty<object>() }, ApiSession.Json, Ct));
        Assert.Equal(EmailDelivery.Digest, Rule(reset, NotificationRuleEvent.RunFinished).Email);
        Assert.False(await ProjectApi.WithDbAsync(Test.Factory, db => db.UserNotificationRules.AnyAsync(r => r.UserId == userId, Ct)));
    }

    [Fact]
    public async Task FR591_A_changed_Security_event_a_repeated_event_or_an_unknown_value_is_VALIDATION()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);

        await Problems.AssertAsync(
            await user.Client.PutAsJsonAsync(Rules, new { rules = new[] { new { @event = "password_changed", inApp = false, email = "off" } } }, ApiSession.Json, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await user.Client.PutAsJsonAsync(Rules, new { rules = new[] { new { @event = "run_failed", inApp = true, email = "now" }, new { @event = "run_failed", inApp = false, email = "off" } } }, ApiSession.Json, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await user.Client.PutAsJsonAsync(Rules, new { rules = new[] { new { @event = "run_failed", inApp = true, email = "weekly" } } }, ApiSession.Json, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(
            await user.Client.PutAsJsonAsync(Rules, new { rules = new[] { new { @event = "run_finished", inApp = false, email = "digest" } } }, ApiSession.Json, Ct),
            HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }

    [Fact]
    public async Task FR591_Reading_the_table_takes_an_API_token_and_changing_it_needs_a_browser_session()
    {
        using var anonymous = Test.Factory.CreateClient();
        await Problems.AssertAsync(await anonymous.GetAsync(Rules, Ct), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);

        using var user = await ApiSession.RegisterAsync(Test.Factory);
        using var pat = ApiSession.BearerClient(Test.Factory, await Apps.AppAccessApi.PatAsync(user));
        Assert.Equal(HttpStatusCode.OK, (await pat.GetAsync(Rules, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pat.GetAsync("/api/me/notification-preferences", Ct)).StatusCode);

        await Problems.AssertAsync(
            await pat.PutAsJsonAsync(Rules, new { rules = Array.Empty<object>() }, ApiSession.Json, Ct), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(
            await pat.PutAsJsonAsync("/api/me/notification-preferences", new { mutedTypes = NotificationScenario.Ev("gate_required") }, ApiSession.Json, Ct),
            HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        Assert.False(await ProjectApi.WithDbAsync(Test.Factory, db => db.UserNotificationRules.AnyAsync(r => r.UserId == user.User!.Id, Ct)));
    }

    [Fact]
    public async Task FR591_The_old_preferences_route_is_mapped_onto_the_rules()
    {
        using var user = await ApiSession.RegisterAsync(Test.Factory);

        var muted = await ProjectApi.ReadAsync<NotificationPreferencesDto>(await user.Client.PutAsJsonAsync(
            "/api/me/notification-preferences", new { mutedTypes = NotificationScenario.Ev("gate_required") }, ApiSession.Json, Ct));
        Assert.Equal([NotificationType.GateRequired], muted.MutedTypes);

        var table = await ProjectApi.ReadAsync<NotificationRulesDto>(await user.Client.GetAsync(Rules, Ct));
        Assert.Equal((false, EmailDelivery.Off), (Rule(table, NotificationRuleEvent.GateRequired).InApp, Rule(table, NotificationRuleEvent.GateRequired).Email));

        await user.Client.PutAsJsonAsync(Rules, new { rules = new[] { new { @event = "rollback", inApp = false, email = "now" } } }, ApiSession.Json, Ct);
        var read = await ProjectApi.ReadAsync<NotificationPreferencesDto>(await user.Client.GetAsync(new Uri("/api/me/notification-preferences", UriKind.Relative), Ct));
        Assert.Equal([NotificationType.Rollback], read.MutedTypes);
    }

    // ---- §4.142's examples ----

    [Fact]
    public async Task FR591_Example_1_Gate_opens_an_Owner_with_defaults_gets_it_in_app_and_by_email()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var owner = fixture.Owner.User!;
        await VerifyEmailAsync(app, owner.Id);

        var gate = await NotificationScenario.PendingSpecGateAsync(app, fixture);
        await NotificationJobs.RunQueuedAsync(app, fixture.Project.Id);

        Assert.Single(await NotificationJobs.InAppAsync(app, fixture.Project.Id), n => n.UserId == owner.Id && n.Type == "gate_required");
        var delivery = Assert.Single(await NotificationJobs.DeliveriesAsync(app, fixture.Project.Id));
        Assert.Equal(($"account_email:{owner.Id:D}", $"gate_required:{gate.Id}", NotificationDeliveryStatus.Sent), (delivery.Channel, delivery.NotificationKey, delivery.Status));
        var sent = Assert.Single(Test.Email.Sent, m => m.To == owner.Email);
        Assert.StartsWith("[Tevrin] ", sent.Subject, StringComparison.Ordinal);
        Assert.Contains($"Open in Tevrin: http://localhost:8080/build/{fixture.Project.Id}", sent.TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR591_An_unverified_address_gets_no_email_and_the_in_app_notice_still_arrives()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);

        await NotificationScenario.PendingSpecGateAsync(app, fixture);
        await NotificationJobs.RunQueuedAsync(app, fixture.Project.Id);

        Assert.Single(await NotificationJobs.InAppAsync(app, fixture.Project.Id));
        Assert.Empty(await NotificationJobs.DeliveriesAsync(app, fixture.Project.Id));
        Assert.DoesNotContain(Test.Email.Sent, m => m.To == fixture.Owner.User!.Email);
    }

    [Fact]
    public async Task FR591_Example_3_Run_finishes_defaults_no_email_now_only_the_digest()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var owner = fixture.Owner.User!;
        await VerifyEmailAsync(app, owner.Id);

        // review_completed has the "Runs" default of a finished run: in app, email in the digest.
        await ProjectApi.WithDbAsync(app, async db =>
        {
            db.AddEvent(EventTypes.ReviewCompleted, fixture.Project.Id, new { cycle = 1, overallScore = 0.92m, decision = "pass" }, SystemActor.Name, DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(Ct);
        });
        await NotificationJobs.RunQueuedAsync(app, fixture.Project.Id);

        Assert.Contains(await NotificationJobs.InAppAsync(app, fixture.Project.Id), n => n.UserId == owner.Id && n.Type == "review_completed");
        Assert.Empty(await NotificationJobs.DeliveriesAsync(app, fixture.Project.Id));
        Assert.DoesNotContain(Test.Email.Sent, m => m.To == owner.Email);
    }

    [Fact]
    public async Task FR591_Example_4_Users_are_not_told_about_their_own_actions()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var owner = fixture.Owner.User!.Id;

        await ProjectApi.WithDbAsync(app, async db =>
        {
            db.AddEvent(EventTypes.RollbackCompleted, fixture.Project.Id, new { fromVersion = 5, targetVersion = 3, reason = "Plan was wrong" }, owner.ToString(), DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(Ct);
        });
        await NotificationJobs.RunQueuedAsync(app, fixture.Project.Id);

        var told = (await NotificationJobs.InAppAsync(app, fixture.Project.Id)).Select(n => n.UserId).Order();
        Assert.Equal(new[] { fixture.Contributor.User!.Id, fixture.Viewer.User!.Id }.Order(), told);
    }

    [Fact]
    public async Task FR591_A_muted_event_reaches_neither_the_notification_centre_nor_email()
    {
        var app = Test.Factory;
        using var fixture = await ProjectApi.FixtureAsync(app);
        var owner = fixture.Owner.User!;
        await VerifyEmailAsync(app, owner.Id);
        await fixture.Owner.Client.PutAsJsonAsync("/api/me/notification-preferences", new { mutedTypes = NotificationScenario.Ev("gate_required") }, ApiSession.Json, Ct);

        await NotificationScenario.PendingSpecGateAsync(app, fixture);
        await NotificationJobs.RunQueuedAsync(app, fixture.Project.Id);

        Assert.Empty(await NotificationJobs.InAppAsync(app, fixture.Project.Id));
        Assert.Empty(await NotificationJobs.DeliveriesAsync(app, fixture.Project.Id));
    }

    // ---- the digest ----

    /// <summary>A fixed-offset zone whose local time is now between 08:00 and 08:59, so the digest is due.</summary>
    private static string ZoneWhereTheDigestIsDue()
    {
        var hour = DateTimeOffset.UtcNow.Hour;
        var offset = ((NotificationDigestRules.SendHour - hour + 36) % 24) - 12;
        return offset switch
        {
            0 => "UTC",
            > 0 => $"Etc/GMT-{offset}",
            _ => $"Etc/GMT+{-offset}",
        };
    }

    [Fact]
    public async Task FR591_The_digest_lists_unread_digest_items_once_a_day()
    {
        var app = Test.Factory;
        using var user = await ApiSession.RegisterAsync(app);
        var userId = user.User!.Id;
        await VerifyEmailAsync(app, userId);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            db.UserPreferences.Add(new UserPreferences { UserId = userId, TimeZone = ZoneWhereTheDigestIsDue(), UpdatedAt = DateTimeOffset.UtcNow });
            db.Notifications.AddRange(
                new Notification { UserId = userId, Type = "review_completed", Title = "Review finished", Body = "b", Link = "/", CreatedAt = DateTimeOffset.UtcNow.AddHours(-2) },
                new Notification { UserId = userId, Type = "gate_required", Title = "Gate waiting", Body = "b", Link = "/", CreatedAt = DateTimeOffset.UtcNow.AddHours(-1) },
                new Notification { UserId = userId, Type = "preview_ready", Title = "Already read", Body = "b", Link = "/", CreatedAt = DateTimeOffset.UtcNow.AddHours(-1), ReadAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        });
        var sweeper = app.Services.GetRequiredService<NotificationSweeper>();

        await sweeper.RunDigestSweepAsync(Ct);
        await sweeper.RunDigestSweepAsync(Ct);

        var digest = Assert.Single(Test.Email.Sent, m => m.To == user.User!.Email);
        Assert.Contains("digest", digest.Subject, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Review finished", digest.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Gate waiting", digest.TextBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Already read", digest.TextBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR591_No_digest_without_unread_items()
    {
        var app = Test.Factory;
        using var user = await ApiSession.RegisterAsync(app);
        var userId = user.User!.Id;
        await VerifyEmailAsync(app, userId);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            db.UserPreferences.Add(new UserPreferences { UserId = userId, TimeZone = ZoneWhereTheDigestIsDue(), UpdatedAt = DateTimeOffset.UtcNow });
            db.Notifications.Add(new Notification { UserId = userId, Type = "review_completed", Title = "Read", Body = "b", Link = "/", CreatedAt = DateTimeOffset.UtcNow.AddHours(-1), ReadAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        });

        await app.Services.GetRequiredService<NotificationSweeper>().RunDigestSweepAsync(Ct);

        Assert.DoesNotContain(Test.Email.Sent, m => m.To == user.User!.Email);
    }
}
