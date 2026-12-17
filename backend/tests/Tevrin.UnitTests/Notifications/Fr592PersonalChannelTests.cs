using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Notifications;
using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Entities;

namespace Tevrin.UnitTests.Notifications;

/// <summary>
/// FR-592 (1.1.0, M123), §4.142: personal channels (the limit, address and event checks) and the "no doubles" rule:
/// one event never reaches the same address twice, even when a project channel also has it.
/// </summary>
public sealed class Fr592PersonalChannelTests
{
    private static readonly Guid Sam = Guid.Parse("0199a000-0000-7000-8000-00000000005a");
    private static readonly Guid Ana = Guid.Parse("0199a000-0000-7000-8000-0000000000a0");
    private static readonly Guid ProjectSlackId = Guid.Parse("0199a000-0000-7000-8000-000000000051");
    private static readonly Guid PersonalSlackId = Guid.Parse("0199a000-0000-7000-8000-000000000052");
    private const string SlackUrl = "https://hooks.slack.com/services/T0/B0/abc";
    private const string SamEmail = "sam@example.test";

    private static PlannedRecipient Recipient(Guid id, string? email, NotificationType type = NotificationType.GateRequired) =>
        new(id, UserNotificationRules.Effective(type, null), email);

    private static PlannedChannel ProjectSlack(string url = SlackUrl) =>
        new($"slack:{ProjectSlackId:D}", DeliveryAddress.Of(NotificationChannelType.Slack, url));

    private static PlannedChannel PersonalSlack(Guid owner, string url = SlackUrl, Guid? id = null) =>
        new(NotificationDeliveryPlanner.PersonalChannel(id ?? PersonalSlackId), DeliveryAddress.Of(NotificationChannelType.Slack, url), owner);

    // ---- §4.142's worked example 2 ----

    [Fact]
    public void FR592_Example_2_Gate_opens_personal_and_project_Slack_with_the_same_address_send_one_Slack_message()
    {
        var plan = NotificationDeliveryPlanner.Plan([Recipient(Sam, SamEmail)], [ProjectSlack()], [PersonalSlack(Sam)], actorUserId: null);

        Assert.Equal([Sam], plan.InApp);
        Assert.Equal(2, plan.Deliveries.Count);
        Assert.Single(plan.Deliveries, d => d.Address.Type == NotificationChannelType.Email);
        var slack = Assert.Single(plan.Deliveries, d => d.Address.Type == NotificationChannelType.Slack);
        Assert.Equal($"slack:{ProjectSlackId:D}", slack.Name);
    }

    [Fact]
    public void FR592_Addresses_are_compared_without_case_or_spaces()
    {
        var plan = NotificationDeliveryPlanner.Plan(
            [Recipient(Sam, "Sam@Example.test")],
            [new PlannedChannel("email:1", DeliveryAddress.Of(NotificationChannelType.Email, " sam@example.TEST "))],
            [PersonalSlack(Sam, "https://HOOKS.slack.com/services/T0/B0/abc"), PersonalSlack(Sam, SlackUrl, Guid.Parse("0199a000-0000-7000-8000-000000000053"))],
            actorUserId: null);

        Assert.Equal(["email:1", NotificationDeliveryPlanner.PersonalChannel(PersonalSlackId)], plan.Deliveries.Select(d => d.Name));
    }

    [Fact]
    public void FR592_The_same_address_on_another_channel_type_is_another_message()
    {
        var plan = NotificationDeliveryPlanner.Plan(
            [Recipient(Sam, null)],
            [new PlannedChannel("webhook:1", DeliveryAddress.Of(NotificationChannelType.Webhook, SlackUrl))],
            [PersonalSlack(Sam)],
            actorUserId: null);

        Assert.Equal(2, plan.Deliveries.Count);
    }

    [Fact]
    public void FR592_Two_users_with_personal_channels_to_one_address_send_one_message()
    {
        var plan = NotificationDeliveryPlanner.Plan(
            [Recipient(Sam, null), Recipient(Ana, null)],
            [],
            [PersonalSlack(Sam), PersonalSlack(Ana, SlackUrl, Guid.Parse("0199a000-0000-7000-8000-000000000054"))],
            actorUserId: null);

        Assert.Single(plan.Deliveries);
    }

    [Fact]
    public void FR592_A_personal_channel_reaches_only_its_owner_when_they_are_a_recipient()
    {
        var plan = NotificationDeliveryPlanner.Plan([Recipient(Ana, null)], [], [PersonalSlack(Sam)], actorUserId: null);

        Assert.Empty(plan.Deliveries);
    }

    [Fact]
    public void FR592_The_actor_gets_nothing_on_their_personal_channels_either()
    {
        var plan = NotificationDeliveryPlanner.Plan([Recipient(Sam, SamEmail)], [ProjectSlack("https://hooks.slack.com/services/T0/B0/project")], [PersonalSlack(Sam)], actorUserId: Sam);

        Assert.Empty(plan.InApp);
        Assert.Equal([$"slack:{ProjectSlackId:D}"], plan.Deliveries.Select(d => d.Name));
    }

    [Fact]
    public void FR592_A_personal_channel_hears_non_actionable_events_from_every_project_its_owner_belongs_to()
    {
        // A run failure goes to Owners in app; a Viewer's personal channel still gets it.
        var audience = NotificationDeliveryPlanner.PersonalAudience(NotificationType.RunFailed, [Sam], [Sam, Ana]);

        var plan = NotificationDeliveryPlanner.Plan([Recipient(Sam, null, NotificationType.RunFailed)], [], [PersonalSlack(Ana)], actorUserId: null, audience);

        Assert.Equal([Sam], plan.InApp);
        Assert.Equal([Ana], plan.Deliveries.Select(d => d.OwnerId!.Value));
    }

    [Fact]
    public void FR592_Actionable_events_reach_only_personal_channels_of_users_who_can_act()
    {
        var audience = NotificationDeliveryPlanner.PersonalAudience(NotificationType.GateRequired, [Sam], [Sam, Ana]);

        var plan = NotificationDeliveryPlanner.Plan([Recipient(Sam, null)], [], [PersonalSlack(Ana)], actorUserId: null, audience);

        Assert.Equal([Sam], audience);
        Assert.Empty(plan.Deliveries);
    }

    [Fact]
    public void FR592_A_personal_notification_reaches_only_its_user()
    {
        var audience = NotificationDeliveryPlanner.PersonalAudience(NotificationType.ConnectionInvalid, [Sam], [Sam, Ana]);

        Assert.Equal([Sam], audience);
    }

    [Theory]
    [InlineData(NotificationType.RunFailed, ProjectRole.Viewer, true)]
    [InlineData(NotificationType.GateRequired, ProjectRole.Owner, true)]
    [InlineData(NotificationType.GateRequired, ProjectRole.Contributor, false)]
    [InlineData(NotificationType.ReleaseAwaitingMerge, ProjectRole.Viewer, false)]
    [InlineData(NotificationType.RunFailed, null, false)]
    public void FR592_At_send_time_the_user_must_still_be_a_member_and_able_to_act(NotificationType type, ProjectRole? role, bool sends) =>
        Assert.Equal(sends, NotificationDeliveryPlanner.MayStillReceive(type, role));

    [Theory]
    [InlineData("https://Hooks.Example.TEST:443/a/b/", "https://hooks.example.test/a/b")]
    [InlineData("HTTPS://hooks.example.test/a?x=1", "https://hooks.example.test/a?x=1")]
    [InlineData("https://hooks.example.test:8443/a/", "https://hooks.example.test:8443/a")]
    [InlineData("  https://hooks.example.test/  ", "https://hooks.example.test")]
    public void FR592_URLs_are_compared_in_canonical_form(string given, string normalised) =>
        Assert.Equal(normalised, DeliveryAddress.NormaliseUrl(given));

    [Fact]
    public void FR592_Emails_are_compared_trimmed_and_in_lower_case() =>
        Assert.Equal(DeliveryAddress.Of(NotificationChannelType.Email, "sam@example.test"), DeliveryAddress.Of(NotificationChannelType.Email, "  Sam@Example.TEST "));

    [Fact]
    public void FR592_Webhooks_to_one_URL_with_different_secrets_each_get_their_message()
    {
        const string url = "https://hooks.example.test/tevrin";
        var project = new PlannedChannel("webhook:1", DeliveryAddress.Of(NotificationChannelType.Webhook, url, "project-secret"));
        var mine = new PlannedChannel(NotificationDeliveryPlanner.PersonalChannel(PersonalSlackId), DeliveryAddress.Of(NotificationChannelType.Webhook, url + "/", "my-secret"), Sam);
        var same = new PlannedChannel(NotificationDeliveryPlanner.PersonalChannel(Guid.Parse("0199a000-0000-7000-8000-000000000055")), DeliveryAddress.Of(NotificationChannelType.Webhook, url, "project-secret"), Sam);

        var plan = NotificationDeliveryPlanner.Plan([Recipient(Sam, null)], [project], [mine, same], actorUserId: null);

        Assert.Equal(["webhook:1", mine.Name], plan.Deliveries.Select(d => d.Name));
        Assert.DoesNotContain("secret", project.Address.Address, StringComparison.Ordinal);
    }

    [Fact]
    public void FR592_A_personal_channel_receives_only_the_events_it_picked()
    {
        Assert.True(NotificationDeliveryPlanner.PersonalChannelReceives(NotificationType.GateRequired, ["gate_required", "run_failed"]));
        Assert.False(NotificationDeliveryPlanner.PersonalChannelReceives(NotificationType.GateReminder, ["gate_required"]));
        Assert.False(NotificationDeliveryPlanner.PersonalChannelReceives(NotificationType.RunFailed, []));
    }

    // ---- the channel checks ----

    [Theory]
    [InlineData(0, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public void FR592_Up_to_5_personal_channels_the_sixth_is_LIMIT_EXCEEDED(int existing, bool allowed)
    {
        var result = PersonalChannelRules.CanAdd(existing);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(ErrorCodes.LimitExceeded, result.Error!.Code);
        }
    }

    [Theory]
    [InlineData(NotificationChannelType.Email, "sam@example.test", null, true)]
    [InlineData(NotificationChannelType.Email, "not-an-address", null, false)]
    [InlineData(NotificationChannelType.Webhook, "https://hooks.example.test/tevrin", "signing-secret", true)]
    [InlineData(NotificationChannelType.Webhook, "http://hooks.example.test/tevrin", "signing-secret", false)]
    [InlineData(NotificationChannelType.Webhook, "https://hooks.example.test/tevrin", null, false)]
    [InlineData(NotificationChannelType.Slack, null, SlackUrl, true)]
    [InlineData(NotificationChannelType.Teams, null, "http://outlook.office.com/webhook/x", false)]
    [InlineData(NotificationChannelType.Slack, null, null, false)]
    public void FR592_Addresses_follow_the_project_channel_checks(NotificationChannelType type, string? target, string? secret, bool valid)
    {
        var result = PersonalChannelRules.ValidateAddress(new ChannelCandidate(type, target, secret));

        Assert.Equal(valid, result.IsSuccess);
        if (!valid)
        {
            Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
            Assert.All(result.Error.Details, d => Assert.DoesNotContain("channels[", d, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void FR592_A_Slack_URL_is_stored_as_a_secret_with_a_masked_target()
    {
        var plan = ProjectSettingsRules.PlanChannel(new ChannelCandidate(NotificationChannelType.Slack, null, SlackUrl));

        Assert.Equal(("hooks.slack.com/…", ChannelSecretChange.Set, SlackUrl), (plan.StoredTarget, plan.Secret, plan.NewSecret));
    }

    [Fact]
    public void FR592_Events_are_stored_once_in_table_order_and_a_repeat_is_VALIDATION()
    {
        var stored = PersonalChannelRules.CheckEvents([NotificationRuleEvent.RunFailed, NotificationRuleEvent.GateRequired]);
        Assert.True(stored.IsSuccess);
        Assert.Equal(["gate_required", "run_failed"], stored.Value);

        var repeated = PersonalChannelRules.CheckEvents([NotificationRuleEvent.RunFailed, NotificationRuleEvent.RunFailed]);
        Assert.True(repeated.IsFailure);
        Assert.Equal(ErrorCodes.Validation, repeated.Error!.Code);
    }

    [Fact]
    public void FR592_A_new_channel_picks_no_events_by_default()
    {
        var none = PersonalChannelRules.CheckEvents(null);

        Assert.True(none.IsSuccess);
        Assert.Empty(none.Value);
        Assert.Equal([NotificationRuleEvent.GateRequired], PersonalChannelRules.Events(["gate_required", "from_a_later_version"]));
    }
}
