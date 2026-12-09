using System.Text;
using System.Text.Json;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Triggers;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.UnitTests.Apps;

/// <summary>FR-498, §4.114 (1.0.0, M104): the pure rules of app webhooks.</summary>
public class AppWebhookRulesTests
{
    private static readonly string[] NoDenied = [];

    private static readonly DateTimeOffset Now = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FR498_a_valid_webhook_keeps_its_url_and_orders_its_events_as_S4_114_lists_them()
    {
        var result = AppWebhookRules.Validate(" https://hooks.acme.test/tevrin ", ["gate.pending", "run.completed", "run.completed"], NoDenied);

        Assert.True(result.IsSuccess);
        Assert.Equal("https://hooks.acme.test/tevrin", result.Value.Url);
        Assert.Equal("hooks.acme.test", result.Value.Host);
        Assert.Equal(["run.completed", "gate.pending"], result.Value.Events);
    }

    [Theory]
    [InlineData("http://hooks.acme.test/x")] // not HTTPS (§4.107 row 5)
    [InlineData("https://169.254.169.254/latest/meta-data")] // literal non-public address (row 4)
    [InlineData("https://10.0.0.5/hook")]
    [InlineData("https://localhost/hook")]
    [InlineData("https://hooks.acme.test:8443/hook")] // port 443 only
    [InlineData("https://user:pass@hooks.acme.test/hook")]
    [InlineData("https://hooks.acme.test/{id}")] // no placeholders
    [InlineData("https://hooks.acme.test/x#frag")]
    [InlineData("")]
    [InlineData(null)]
    public void FR498_S4_107_urls_that_break_the_address_rules_are_refused(string? url)
    {
        var result = AppWebhookRules.Validate(url, ["run.completed"], NoDenied);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.Validation, result.Error!.Code);
        Assert.StartsWith("url: ", Assert.Single(result.Error.Details), StringComparison.Ordinal);
    }

    [Fact]
    public void FR498_a_denied_host_and_its_subdomains_are_refused()
    {
        string[] denied = ["acme.test"];

        Assert.True(AppWebhookRules.Validate("https://hooks.acme.test/x", ["run.completed"], denied).IsFailure);
        Assert.True(AppWebhookRules.Validate("https://acme.test/x", ["run.completed"], denied).IsFailure);
        Assert.True(AppWebhookRules.Validate("https://notacme.test/x", ["run.completed"], denied).IsSuccess);
    }

    [Fact]
    public void FR498_no_events_or_an_unknown_event_is_refused_and_every_problem_is_reported_at_once()
    {
        Assert.True(AppWebhookRules.Validate("https://hooks.acme.test/x", [], NoDenied).IsFailure);
        Assert.True(AppWebhookRules.Validate("https://hooks.acme.test/x", null, NoDenied).IsFailure);
        Assert.True(AppWebhookRules.Validate("https://hooks.acme.test/x", ["ping"], NoDenied).IsFailure);

        var both = AppWebhookRules.Validate("http://x.test", ["run.exploded"], NoDenied);
        Assert.Equal(2, both.Error!.Details.Count);
        Assert.Contains(both.Error.Details, d => d.StartsWith("events: ", StringComparison.Ordinal) && d.Contains("run.exploded", StringComparison.Ordinal));
    }

    [Fact]
    public void FR498_an_app_has_at_most_5_webhooks()
    {
        Assert.Null(AppWebhookRules.CheckAdd(4));
        var error = AppWebhookRules.CheckAdd(5);
        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.LimitExceeded, error.Code);
        Assert.Equal(AppWebhookRules.WebhooksLimit, error.Reason);
    }

    [Fact]
    public void FR498_S4_114_retries_after_1_min_5_min_30_min_2_h_and_12_h_then_fails()
    {
        TimeSpan[] expected = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(12)];
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var after = AppWebhookRules.After(delivered: false, attempt, Now);
            Assert.Equal(AppWebhookAttemptState.Pending, after.State);
            Assert.Equal(Now + expected[attempt - 1], after.NextAttemptAt);
        }

        Assert.Equal(new AppWebhookAttemptResult(AppWebhookAttemptState.Failed, null), AppWebhookRules.After(delivered: false, 6, Now));
        Assert.Equal(6, AppWebhookRules.MaxAttempts);
    }

    [Fact]
    public void FR498_S4_114_a_2xx_is_delivered_at_any_attempt_and_nothing_else_is()
    {
        Assert.Equal(new AppWebhookAttemptResult(AppWebhookAttemptState.Delivered, null), AppWebhookRules.After(delivered: true, 3, Now));
        Assert.True(AppWebhookRules.IsSuccess(200));
        Assert.True(AppWebhookRules.IsSuccess(204));
        Assert.True(AppWebhookRules.IsSuccess(299));
        Assert.False(AppWebhookRules.IsSuccess(302)); // a redirect isn't followed, so it isn't a delivery
        Assert.False(AppWebhookRules.IsSuccess(410));
        Assert.False(AppWebhookRules.IsSuccess(500));
        Assert.False(AppWebhookRules.IsSuccess(null)); // timeout, blocked address, no connection
        Assert.Equal(TimeSpan.FromSeconds(10), AppWebhookRules.AttemptTimeout);
    }

    [Fact]
    public void FR498_S4_114_a_webhook_pauses_at_20_failed_deliveries_in_a_row()
    {
        Assert.False(AppWebhookRules.ShouldPause(19));
        Assert.True(AppWebhookRules.ShouldPause(20));
    }

    [Fact]
    public void FR498_S4_114_the_signature_verifies_with_PipelineWebhookSignature_Verify()
    {
        var body = Encoding.UTF8.GetBytes("""{"id":"x"}""");
        var t = Now.ToUnixTimeSeconds();

        var header = AppWebhookRules.Signature(["whsec_current"], t, body);

        Assert.Equal($"t={t},v1={PipelineWebhookSignature.Compute("whsec_current", t, body)}", header);
        Assert.True(PipelineWebhookSignature.Verify(header, body, ["whsec_current"], Now));
        Assert.False(PipelineWebhookSignature.Verify(header, body, ["whsec_other"], Now));
        Assert.False(PipelineWebhookSignature.Verify(header, Encoding.UTF8.GetBytes("""{"id":"y"}"""), ["whsec_current"], Now));
        Assert.False(PipelineWebhookSignature.Verify(header, body, ["whsec_current"], Now.AddSeconds(301)));
    }

    [Fact]
    public void FR498_during_a_rotation_both_secrets_sign_so_a_receiver_on_either_verifies()
    {
        var body = Encoding.UTF8.GetBytes("{}");
        var t = Now.ToUnixTimeSeconds();
        var signing = PipelineWebhookSignature.AcceptedSecrets("whsec_new", "whsec_old", Now.AddHours(1), Now);

        var header = AppWebhookRules.Signature(signing, t, body);

        Assert.Equal(2, header.Split(",v1=").Length - 1);
        Assert.True(PipelineWebhookSignature.Verify(header, body, ["whsec_new"], Now));
        Assert.True(PipelineWebhookSignature.Verify(header, body, ["whsec_old"], Now));

        // After the 24-hour overlap only the new secret signs.
        Assert.Equal(["whsec_new"], PipelineWebhookSignature.AcceptedSecrets("whsec_new", "whsec_old", Now.AddHours(-1), Now));
        Assert.Throws<ArgumentException>(() => AppWebhookRules.Signature([], t, body));
    }

    [Fact]
    public void FR498_S4_114_the_body_has_ids_and_states_in_order_and_no_artefact_content()
    {
        var id = Guid.Parse("0193a000-0000-7000-8000-000000000001");
        var appId = Guid.Parse("0193a000-0000-7000-8000-000000000002");
        var runId = Guid.Parse("0193a000-0000-7000-8000-000000000003");
        var gateId = Guid.Parse("0193a000-0000-7000-8000-000000000004");
        var message = new AppWebhookMessage(
            id, AppWebhookEvents.GatePending, Now, appId, "app_0123",
            new AppWebhookRunRef(runId, "acme-triage", "1.2.0", "acme-triage.triage", "active", "u-17"),
            new AppWebhookGateRef(gateId, "triage_approval", "review"));

        var json = Encoding.UTF8.GetString(AppWebhookRules.Body(message));

        Assert.Equal(
            $$$"""{"id":"{{{id}}}","type":"gate.pending","createdAt":"2026-12-09T10:00:00Z","app":{"id":"{{{appId}}}","clientId":"app_0123"},"workflow":{"slug":"acme-triage","version":"1.2.0"},"run":{"id":"{{{runId}}}","pipeline":"acme-triage.triage","status":"active","subject":"u-17"},"gate":{"id":"{{{gateId}}}","type":"triage_approval","stage":"review"}}""",
            json);
    }

    [Fact]
    public void FR498_a_run_event_has_no_gate_and_a_ping_has_no_workflow_or_run()
    {
        var run = new AppWebhookRunRef(Guid.NewGuid(), "coach", null, "impulse-coach", "completed", "default");
        using var completed = JsonDocument.Parse(AppWebhookRules.Body(new AppWebhookMessage(Guid.NewGuid(), AppWebhookEvents.RunCompleted, Now, Guid.NewGuid(), "app_1", run, null)));
        Assert.False(completed.RootElement.TryGetProperty("gate", out _));
        Assert.Equal(JsonValueKind.Null, completed.RootElement.GetProperty("workflow").GetProperty("version").ValueKind);

        using var ping = JsonDocument.Parse(AppWebhookRules.Body(new AppWebhookMessage(Guid.NewGuid(), AppWebhookEvents.Ping, Now, Guid.NewGuid(), "app_1", null, null)));
        Assert.Equal(["id", "type", "createdAt", "app"], ping.RootElement.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData(true, null, GenericRunStatus.Active, null, "run.started")]
    [InlineData(false, GenericRunStatus.Active, GenericRunStatus.Completed, null, "run.completed")]
    [InlineData(false, GenericRunStatus.Active, GenericRunStatus.Completed, "vetoed", "run.vetoed")]
    [InlineData(false, GenericRunStatus.Active, GenericRunStatus.Failed, null, "run.failed")]
    [InlineData(false, GenericRunStatus.WaitingOnInput, GenericRunStatus.Cancelled, null, "run.cancelled")]
    [InlineData(false, GenericRunStatus.Active, GenericRunStatus.WaitingOnInput, null, "input.required")]
    [InlineData(false, GenericRunStatus.WaitingOnInput, GenericRunStatus.Active, null, null)]
    [InlineData(false, GenericRunStatus.Completed, GenericRunStatus.Completed, null, null)]
    public void FR498_S4_114_run_changes_map_to_events(bool added, GenericRunStatus? before, GenericRunStatus after, string? outcome, string? expected) =>
        Assert.Equal(expected, AppWebhookEvents.ForRun(added, before, after, outcome));

    [Theory]
    [InlineData(true, null, GateStatus.Pending, "gate.pending")]
    [InlineData(false, GateStatus.Pending, GateStatus.Approved, "gate.decided")]
    [InlineData(false, GateStatus.Pending, GateStatus.Rejected, "gate.decided")]
    [InlineData(false, GateStatus.Pending, GateStatus.Cancelled, null)]
    [InlineData(false, GateStatus.Approved, GateStatus.Approved, null)]
    [InlineData(true, null, GateStatus.Approved, null)]
    public void FR498_S4_114_gate_changes_map_to_events(bool added, GateStatus? before, GateStatus after, string? expected) =>
        Assert.Equal(expected, AppWebhookEvents.ForGate(added, before, after));

    [Fact]
    public void FR498_S4_114_lists_eight_events()
    {
        Assert.Equal(
            ["run.started", "run.completed", "run.failed", "run.cancelled", "run.vetoed", "gate.pending", "gate.decided", "input.required"],
            AppWebhookEvents.All);
        Assert.True(AppWebhookEvents.Receives(["run.completed"], "run.completed"));
        Assert.False(AppWebhookEvents.Receives(["run.completed"], "run.failed"));
    }
}
