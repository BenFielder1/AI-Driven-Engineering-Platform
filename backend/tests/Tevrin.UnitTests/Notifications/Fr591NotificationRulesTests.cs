using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.UnitTests.Notifications;

/// <summary>
/// FR-591 (1.1.0, M123), §4.142: the notification table (groups and defaults), stored choices, the mapping of the 1.0.0
/// mute list, §4.142's worked examples, and the daily digest.
/// </summary>
public sealed class Fr591NotificationRulesTests
{
    private static readonly Guid Sam = Guid.Parse("0199a000-0000-7000-8000-00000000005a");
    private static readonly Guid Ana = Guid.Parse("0199a000-0000-7000-8000-0000000000a0");
    private const string SamEmail = "sam@example.test";

    // ---- the table ----

    [Fact]
    public void FR591_Every_event_is_in_the_table_once_in_group_order()
    {
        var events = NotificationRuleCatalog.All.Select(d => d.Event).ToList();
        Assert.Equal(Enum.GetValues<NotificationRuleEvent>().Order(), events.Order());
        Assert.Equal(events.Count, events.Distinct().Count());
        var groups = NotificationRuleCatalog.All.Select(d => d.Group).ToList();
        Assert.Equal(groups.Order(), groups);
        Assert.Equal(Enum.GetValues<NotificationRuleGroup>(), groups.Distinct());
    }

    [Fact]
    public void FR591_Every_notification_type_is_a_rule_event_with_the_same_wire_value()
    {
        foreach (var type in NotificationRules.All)
        {
            var ruleEvent = NotificationRuleCatalog.ForType(type);
            Assert.Equal(type.ToWire(), ruleEvent.ToWire());
            Assert.Equal(type, NotificationRuleCatalog.TypeOf(ruleEvent));
        }

        Assert.Null(NotificationRuleCatalog.TypeOf(NotificationRuleEvent.RunFinished));
    }

    [Fact]
    public void FR591_Rule_event_wire_values_fit_the_column()
    {
        Assert.All(Enum.GetValues<NotificationRuleEvent>(), e => Assert.InRange(e.ToWire().Length, 1, 32));
    }

    [Theory]
    [InlineData(NotificationRuleEvent.GateRequired, NotificationRuleGroup.WaitingForYou, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.GateReminder, NotificationRuleGroup.WaitingForYou, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.GateOverdue, NotificationRuleGroup.WaitingForYou, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.InputRequired, NotificationRuleGroup.WaitingForYou, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.BudgetExceeded, NotificationRuleGroup.WaitingForYou, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.ToolApproval, NotificationRuleGroup.WaitingForYou, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.RunFailed, NotificationRuleGroup.Runs, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.StepBlocked, NotificationRuleGroup.Runs, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.RunFinished, NotificationRuleGroup.Runs, EmailDelivery.Digest)]
    [InlineData(NotificationRuleEvent.RunPausedReminder, NotificationRuleGroup.Runs, EmailDelivery.Digest)]
    [InlineData(NotificationRuleEvent.ReviewCompleted, NotificationRuleGroup.Runs, EmailDelivery.Digest)]
    [InlineData(NotificationRuleEvent.ReleaseCompleted, NotificationRuleGroup.ReleasesAndDeployments, EmailDelivery.Digest)]
    [InlineData(NotificationRuleEvent.ReleaseFailed, NotificationRuleGroup.ReleasesAndDeployments, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.Rollback, NotificationRuleGroup.ReleasesAndDeployments, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.DeploymentFailed, NotificationRuleGroup.ReleasesAndDeployments, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.PreviewReady, NotificationRuleGroup.ReleasesAndDeployments, EmailDelivery.Digest)]
    [InlineData(NotificationRuleEvent.MigrationFailed, NotificationRuleGroup.ReleasesAndDeployments, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.ConnectionInvalid, NotificationRuleGroup.ConnectionsAndAccount, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.ModelRetiring, NotificationRuleGroup.ConnectionsAndAccount, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.ContractVersionPublished, NotificationRuleGroup.ConnectionsAndAccount, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.ReportOutcome, NotificationRuleGroup.ConnectionsAndAccount, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.PasswordChanged, NotificationRuleGroup.Security, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.AppConnected, NotificationRuleGroup.Security, EmailDelivery.Now)]
    [InlineData(NotificationRuleEvent.RegistrationChanged, NotificationRuleGroup.Security, EmailDelivery.Now)]
    public void FR591_The_defaults_of_S4_142(NotificationRuleEvent ruleEvent, NotificationRuleGroup group, EmailDelivery email)
    {
        var definition = NotificationRuleCatalog.For(ruleEvent);

        Assert.Equal(group, definition.Group);
        Assert.Equal(new RuleChoice(true, email), definition.Default);
        Assert.Equal(group == NotificationRuleGroup.Security, definition.Locked);
    }

    [Fact]
    public void FR591_In_app_is_on_by_default_for_every_event() =>
        Assert.All(NotificationRuleCatalog.All, d => Assert.True(d.Default.InApp));

    // ---- choices ----

    [Fact]
    public void FR591_Only_choices_that_differ_from_the_default_are_stored()
    {
        var result = UserNotificationRules.CheckUpdate(
        [
            new(NotificationRuleEvent.GateRequired, true, EmailDelivery.Now),
            new(NotificationRuleEvent.RunFinished, true, EmailDelivery.Now),
            new(NotificationRuleEvent.PreviewReady, false, EmailDelivery.Off),
        ]);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.Count);
        Assert.Equal(new RuleChoice(true, EmailDelivery.Now), result.Value[NotificationRuleEvent.RunFinished]);
        Assert.Equal(new RuleChoice(false, EmailDelivery.Off), result.Value[NotificationRuleEvent.PreviewReady]);
    }

    [Fact]
    public void FR591_An_event_without_a_stored_choice_has_its_default()
    {
        var stored = new Dictionary<NotificationRuleEvent, RuleChoice> { [NotificationRuleEvent.RunFailed] = new(false, EmailDelivery.Now) };

        Assert.Equal(new RuleChoice(false, EmailDelivery.Now), UserNotificationRules.Effective(NotificationType.RunFailed, stored));
        Assert.Equal(new RuleChoice(true, EmailDelivery.Now), UserNotificationRules.Effective(NotificationType.GateRequired, stored));
        Assert.Equal(new RuleChoice(true, EmailDelivery.Digest), UserNotificationRules.Effective(NotificationType.ReviewCompleted, null));
    }

    [Fact]
    public void FR591_Security_notices_can_not_be_turned_off()
    {
        var result = UserNotificationRules.CheckUpdate([new(NotificationRuleEvent.PasswordChanged, false, EmailDelivery.Off)]);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.Contains(result.Error.Details, d => d.StartsWith("rules[0].event:", StringComparison.Ordinal));

        var stored = new Dictionary<NotificationRuleEvent, RuleChoice> { [NotificationRuleEvent.PasswordChanged] = new(false, EmailDelivery.Off) };
        Assert.Equal(new RuleChoice(true, EmailDelivery.Now), UserNotificationRules.Effective(NotificationRuleEvent.PasswordChanged, stored));
    }

    [Fact]
    public void FR591_Security_events_listed_with_their_default_are_accepted() =>
        Assert.True(UserNotificationRules.CheckUpdate([new(NotificationRuleEvent.AppConnected, true, EmailDelivery.Now)]).IsSuccess);

    [Fact]
    public void FR591_An_event_listed_twice_is_VALIDATION()
    {
        var result = UserNotificationRules.CheckUpdate(
        [
            new(NotificationRuleEvent.RunFailed, true, EmailDelivery.Now),
            new(NotificationRuleEvent.RunFailed, false, EmailDelivery.Off),
        ]);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Error!.Details, d => d.StartsWith("rules[1].event:", StringComparison.Ordinal));
    }

    [Fact]
    public void FR591_The_digest_needs_the_in_app_notice_on()
    {
        var result = UserNotificationRules.CheckUpdate([new(NotificationRuleEvent.RunFinished, false, EmailDelivery.Digest)]);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.Contains(result.Error.Details, d => d.StartsWith("rules[0].email:", StringComparison.Ordinal));
        Assert.True(UserNotificationRules.CheckUpdate([new(NotificationRuleEvent.RunFinished, false, EmailDelivery.Now)]).IsSuccess);
    }

    [Fact]
    public void FR591_Events_that_ask_for_a_decision_are_Owners_only()
    {
        NotificationRuleEvent[] actionable =
        [
            NotificationRuleEvent.GateRequired, NotificationRuleEvent.GateReminder, NotificationRuleEvent.GateOverdue,
            NotificationRuleEvent.ReleaseAwaitingMerge, NotificationRuleEvent.InputRequired, NotificationRuleEvent.ToolApproval,
        ];

        Assert.Equal(actionable.Order(), NotificationRuleCatalog.All.Where(d => d.Actionable).Select(d => d.Event).Order());
        Assert.All(NotificationRuleCatalog.All, d => Assert.Equal(d.Actionable ? Tevrin.Domain.Access.ProjectRole.Owner : null, d.RequiredRole));
        Assert.True(NotificationRuleCatalog.IsActionable(NotificationType.GateRequired));
        Assert.False(NotificationRuleCatalog.IsActionable(NotificationType.RunFailed));
    }

    [Fact]
    public void FR591_An_empty_table_puts_every_event_back_to_its_default()
    {
        var result = UserNotificationRules.CheckUpdate([]);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    [Theory]
    [InlineData(true, true, NotificationEmailStatus.Ready)]
    [InlineData(false, true, NotificationEmailStatus.SmtpNotConfigured)]
    [InlineData(false, false, NotificationEmailStatus.SmtpNotConfigured)]
    [InlineData(true, false, NotificationEmailStatus.AddressNotVerified)]
    public void FR591_Email_needs_SMTP_and_a_verified_address(bool smtp, bool verified, NotificationEmailStatus status) =>
        Assert.Equal(status, UserNotificationRules.EmailStatus(smtp, verified));

    // ---- the mute list of 1.0.0 ----

    [Fact]
    public void FR591_A_muted_type_becomes_off_in_every_channel()
    {
        var stored = UserNotificationRules.ApplyMutedTypes(null, [NotificationType.GateRequired, NotificationType.Rollback]);

        Assert.Equal(new RuleChoice(false, EmailDelivery.Off), stored[NotificationRuleEvent.GateRequired]);
        Assert.Equal(new RuleChoice(false, EmailDelivery.Off), stored[NotificationRuleEvent.Rollback]);
        Assert.Equal(2, stored.Count);
        Assert.Equal([NotificationType.GateRequired, NotificationType.Rollback], UserNotificationRules.MutedTypes(stored));
    }

    [Fact]
    public void FR591_The_old_route_unmuting_a_type_turns_its_in_app_notice_back_on_and_keeps_other_choices()
    {
        var stored = new Dictionary<NotificationRuleEvent, RuleChoice>
        {
            [NotificationRuleEvent.GateRequired] = new(false, EmailDelivery.Off),
            [NotificationRuleEvent.RunFailed] = new(false, EmailDelivery.Now),
            [NotificationRuleEvent.RunFinished] = new(true, EmailDelivery.Off),
        };

        var next = UserNotificationRules.ApplyMutedTypes(stored, []);

        Assert.False(next.ContainsKey(NotificationRuleEvent.GateRequired));
        Assert.False(next.ContainsKey(NotificationRuleEvent.RunFailed)); // back to its default: on in app, email at once
        Assert.Equal(new RuleChoice(true, EmailDelivery.Off), next[NotificationRuleEvent.RunFinished]);
        Assert.Empty(UserNotificationRules.MutedTypes(next));
    }

    // ---- §4.142's worked examples ----

    private static PlannedRecipient Owner(Guid id, NotificationType type, string? email = SamEmail, IReadOnlyDictionary<NotificationRuleEvent, RuleChoice>? rules = null) =>
        new(id, UserNotificationRules.Effective(type, rules), email);

    [Fact]
    public void FR591_Example_1_Gate_opens_Sam_Owner_has_defaults_in_app_and_email()
    {
        var plan = NotificationDeliveryPlanner.Plan([Owner(Sam, NotificationType.GateRequired)], [], [], actorUserId: null);

        Assert.Equal([Sam], plan.InApp);
        var email = Assert.Single(plan.Deliveries);
        Assert.Equal((NotificationDeliveryPlanner.AccountEmailChannel(Sam), NotificationChannelType.Email, SamEmail), (email.Name, email.Address.Type, email.Address.Address));
        Assert.Empty(plan.Digest);
    }

    [Fact]
    public void FR591_Example_3_Run_finishes_defaults_in_app_and_in_the_next_digest()
    {
        var recipient = new PlannedRecipient(Sam, UserNotificationRules.Effective(NotificationRuleEvent.RunFinished, null), SamEmail);

        var plan = NotificationDeliveryPlanner.Plan([recipient], [], [], actorUserId: null);

        Assert.Equal([Sam], plan.InApp);
        Assert.Empty(plan.Deliveries);
        Assert.Equal([Sam], plan.Digest);
    }

    [Fact]
    public void FR591_Example_4_Sam_approves_their_own_gate_none_to_Sam()
    {
        var plan = NotificationDeliveryPlanner.Plan([Owner(Sam, NotificationType.GateRequired), Owner(Ana, NotificationType.GateRequired, "ana@example.test")], [], [], actorUserId: Sam);

        Assert.Equal([Ana], plan.InApp);
        Assert.DoesNotContain(plan.Deliveries, d => d.OwnerId == Sam);
        Assert.Single(plan.Deliveries);
    }

    [Fact]
    public void FR591_A_user_who_muted_the_event_gets_nothing()
    {
        var muted = UserNotificationRules.ApplyMutedTypes(null, [NotificationType.GateRequired]);

        var plan = NotificationDeliveryPlanner.Plan([Owner(Sam, NotificationType.GateRequired, rules: muted)], [], [], actorUserId: null);

        Assert.Empty(plan.InApp);
        Assert.Empty(plan.Deliveries);
    }

    [Fact]
    public void FR591_Without_an_address_that_can_get_email_only_the_in_app_notice_is_made()
    {
        var plan = NotificationDeliveryPlanner.Plan([Owner(Sam, NotificationType.GateRequired, email: null)], [], [], actorUserId: null);

        Assert.Equal([Sam], plan.InApp);
        Assert.Empty(plan.Deliveries);
    }

    // ---- the digest ----

    [Theory]
    [InlineData("2026-12-17T07:59:00Z", null, null)]
    [InlineData("2026-12-17T08:00:00Z", null, "2026-12-17")]
    [InlineData("2026-12-17T07:30:00Z", "Europe/Paris", "2026-12-17")]
    [InlineData("2026-12-17T13:00:00Z", "America/New_York", "2026-12-17")]
    [InlineData("2026-12-17T03:00:00Z", "America/New_York", "2026-12-16")]
    [InlineData("2026-12-17T12:59:00Z", "America/New_York", null)]
    [InlineData("2026-12-17T08:30:00Z", "Not/AZone", "2026-12-17")]
    public void FR591_The_digest_goes_out_at_08_00_in_the_users_time_zone(string now, string? zone, string? due)
    {
        // CI and the images run on Linux (the tz database); a Windows machine without ICU has no IANA ids.
        Assert.SkipUnless(
            zone is null or "Not/AZone" || (TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var found) && found.HasIanaId),
            "No IANA time zone data here.");
        var date = NotificationDigestRules.DueDate(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture), zone);

        Assert.Equal(due, date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void FR591_The_digest_is_sent_only_with_unread_items()
    {
        Assert.Null(NotificationDigestRules.Compose([]));

        var now = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
        var text = NotificationDigestRules.Compose(
        [
            new DigestItem("Atlas", "Run finished", now.AddHours(-3)),
            new DigestItem(null, "Preview ready", now.AddHours(-1)),
        ]);

        Assert.NotNull(text);
        Assert.Equal("Your Tevrin digest: 2 unread notifications", text.Value.Title);
        Assert.Equal("- Preview ready\n- Atlas: Run finished", text.Value.Body);
    }

    [Fact]
    public void FR591_A_digest_claim_stuck_pending_is_taken_over_once()
    {
        var now = new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);
        var key = NotificationDigestRules.Key(Sam, new DateOnly(2026, 12, 17));
        var yesterday = new DigestRecord(Guid.NewGuid(), NotificationDigestRules.Key(Sam, new DateOnly(2026, 12, 16)), false, 1, now.AddDays(-1));
        var stale = new DigestRecord(Guid.NewGuid(), key, true, 1, now.AddHours(-2));

        Assert.Equal(new DigestClaim(DigestClaimKind.New, yesterday.CreatedAt, null), NotificationDigestRules.Claim(key, [yesterday], now));
        Assert.Equal(new DigestClaim(DigestClaimKind.Reclaim, yesterday.CreatedAt, stale.Id), NotificationDigestRules.Claim(key, [stale, yesterday], now));
        Assert.Equal(DigestClaimKind.Done, NotificationDigestRules.Claim(key, [stale with { Attempts = 2 }], now).Kind);
        Assert.Equal(DigestClaimKind.Done, NotificationDigestRules.Claim(key, [stale with { CreatedAt = now.AddMinutes(-10) }], now).Kind);
        Assert.Equal(DigestClaimKind.Done, NotificationDigestRules.Claim(key, [stale with { Pending = false }], now).Kind);
    }

    [Fact]
    public void FR591_The_digest_covers_the_time_since_the_previous_one_and_at_most_a_week()
    {
        var now = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);

        Assert.Equal(now.AddDays(-1), NotificationDigestRules.Since(now, null));
        Assert.Equal(now.AddHours(-23), NotificationDigestRules.Since(now, now.AddHours(-23)));
        Assert.Equal(now.AddDays(-7), NotificationDigestRules.Since(now, now.AddDays(-30)));
        Assert.Equal(
            $"digest:{Sam:D}:2026-12-17",
            NotificationDigestRules.Key(Sam, new DateOnly(2026, 12, 17)));
    }
}
