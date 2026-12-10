using System.Text;
using Tevrin.Domain.Common;
using Tevrin.Platform.Domain.Runs;

namespace Tevrin.UnitTests.Runs;

/// <summary>FR-492, FR-494, §4.112, §4.113 (1.0.0, M103): subjects, idempotency, quotas, pipeline ids and decision labels.</summary>
public sealed class AppRunRulesTests
{
    private static readonly DateTimeOffset TenAm = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    private static readonly AppRunLimits Limits = new(ActiveRuns: 10, DailyRuns: 1_000, WorkspacesPerPack: 10_000);

    [Theory]
    [InlineData("u-17")]
    [InlineData("tenant:42@acme.test")]
    [InlineData("A.b_c-D")]
    public void FR492_S4_112_a_subject_of_letters_digits_and_dot_underscore_colon_at_hyphen_is_accepted(string subject) =>
        Assert.Equal(subject, AppRunRules.Subject(subject).Value);

    [Fact]
    public void FR492_S4_112_an_omitted_subject_is_default() =>
        Assert.Equal("default", AppRunRules.Subject(null).Value);

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("slash/no")]
    [InlineData("trailing\n")]
    [InlineData("é")]
    public void FR492_S4_112_any_other_subject_is_a_validation_error_on_subject(string subject)
    {
        var result = AppRunRules.Subject(subject);
        Assert.True(result.IsFailure);
        Assert.Equal((ErrorCodes.Validation, "subject"), (result.Error!.Code, result.Error.Field));
    }

    [Fact]
    public void FR492_S4_112_a_subject_is_at_most_128_characters()
    {
        Assert.True(AppRunRules.Subject(new string('a', 128)).IsSuccess);
        Assert.True(AppRunRules.Subject(new string('a', 129)).IsFailure);
    }

    [Theory]
    [InlineData("k1", true)]
    [InlineData("!~", true)]
    [InlineData("", false)]
    [InlineData("has space", false)]
    [InlineData("tab\t", false)]
    [InlineData("ü", false)]
    public void FR492_S4_113_an_idempotency_key_is_1_to_128_visible_ascii_characters(string key, bool valid) =>
        Assert.Equal(valid, AppRunRules.CheckIdempotencyKey(key) is null);

    [Fact]
    public void FR492_S4_113_a_key_over_128_characters_is_refused()
    {
        Assert.Null(AppRunRules.CheckIdempotencyKey(new string('k', 128)));
        Assert.Equal(ErrorCodes.Validation, AppRunRules.CheckIdempotencyKey(new string('k', 129))!.Code);
    }

    [Fact]
    public void FR492_S4_113_bodies_compare_by_the_sha256_of_their_raw_bytes()
    {
        var body = Encoding.UTF8.GetBytes("""{"pipeline":"acme.lookup"}""");
        Assert.Equal(64, AppRunRules.RequestHash(body).Length);
        Assert.Equal(AppRunRules.RequestHash(body), AppRunRules.RequestHash(body.ToArray()));
        Assert.NotEqual(AppRunRules.RequestHash(body), AppRunRules.RequestHash(Encoding.UTF8.GetBytes("""{ "pipeline":"acme.lookup"}""")));
    }

    [Fact]
    public void FR492_S4_113_worked_example_replay_conflict_and_a_new_run_after_24_hours()
    {
        var b = AppRunRules.RequestHash("B"u8);
        var bPrime = AppRunRules.RequestHash("B'"u8);

        // k1 with B at 10:00 started r1. k1, B at 10:05: replayed. k1, B': conflict. k1, B 25 hours later: a new run.
        Assert.True(AppRunRules.Replay(b, TenAm, b, TenAm.AddMinutes(5)));
        Assert.False(AppRunRules.Replay(b, TenAm, bPrime, TenAm.AddMinutes(5)));
        Assert.Null(AppRunRules.Replay(b, TenAm, b, TenAm.AddHours(25)));
        Assert.Null(AppRunRules.Replay(b, TenAm, b, TenAm.AddHours(24)));
        Assert.Equal(ErrorCodes.IdempotencyConflict, AppRunRules.IdempotencyConflict().Code);
    }

    [Fact]
    public void FR492_S4_113_the_eleventh_active_run_is_quota_exceeded_naming_active_runs()
    {
        Assert.Null(AppRunRules.CheckQuota(new AppRunCounts(9, 9, 1, NewWorkspace: false), Limits, TenAm));
        var error = AppRunRules.CheckQuota(new AppRunCounts(10, 10, 1, NewWorkspace: false), Limits, TenAm);
        Assert.Equal((ErrorCodes.QuotaExceeded, "activeRuns"), (error!.Code, error.Reason));
        Assert.Equal(AppRunRules.ActiveRunsRetryAfter, error.RetryAfter);
    }

    [Fact]
    public void FR492_S4_113_the_daily_quota_retries_after_utc_midnight()
    {
        var error = AppRunRules.CheckQuota(new AppRunCounts(0, 1_000, 1, NewWorkspace: false), Limits, TenAm);
        Assert.Equal((ErrorCodes.QuotaExceeded, "dailyRuns"), (error!.Code, error.Reason));
        Assert.Equal(TimeSpan.FromHours(14), error.RetryAfter);
        Assert.Contains("dailyRuns", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR492_S4_112_a_new_subject_past_10000_workspaces_is_quota_exceeded_and_an_existing_one_is_not()
    {
        Assert.Equal("workspaces", AppRunRules.CheckQuota(new AppRunCounts(0, 0, 10_000, NewWorkspace: true), Limits, TenAm)!.Reason);
        Assert.Null(AppRunRules.CheckQuota(new AppRunCounts(0, 0, 10_000, NewWorkspace: false), Limits, TenAm));
        Assert.Null(AppRunRules.CheckQuota(new AppRunCounts(0, 0, 9_999, NewWorkspace: true), Limits, TenAm));
    }

    [Fact]
    public void FR492_S4_113_the_day_starts_at_utc_midnight_whatever_the_offset() =>
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 0, 0, 0, TimeSpan.Zero), AppRunRules.StartOfUtcDay(new DateTimeOffset(2026, 12, 9, 1, 0, 0, TimeSpan.FromHours(-5))));

    [Fact]
    public void FR492_D_1_0_0_60_a_user_packs_public_pipeline_id_is_slug_dot_key_and_an_official_one_its_id()
    {
        Assert.Equal("lookup", AppRunRules.PipelineKey("acme", official: false, "acme.lookup"));
        Assert.Equal("lookup", AppRunRules.PipelineKey("acme", official: false, "ACME.lookup"));
        Assert.Null(AppRunRules.PipelineKey("acme", official: false, "lookup"));
        Assert.Null(AppRunRules.PipelineKey("acme", official: false, "other.lookup"));
        Assert.Null(AppRunRules.PipelineKey("acme", official: false, "acme."));
        Assert.Equal("impulse-coach", AppRunRules.PipelineKey("coach", official: true, "impulse-coach"));
        Assert.Equal("acme.lookup", AppRunRules.PublicPipelineId("acme", official: false, "lookup"));
        Assert.Equal("impulse-coach", AppRunRules.PublicPipelineId("coach", official: true, "impulse-coach"));
    }

    [Fact]
    public void FR492_S4_112_the_workspace_is_named_app_slug_subject() =>
        Assert.Equal("Fit app / coach / u-17", AppRunRules.WorkspaceName("Fit app", "coach", "u-17"));

    [Fact]
    public void FR494_the_actor_of_an_apps_decision_is_app_client_id() =>
        Assert.Equal("app:tvn_app_c1", AppRunRules.Actor("tvn_app_c1"));

    [Fact]
    public void FR494_decided_by_is_optional_trimmed_and_at_most_200_characters()
    {
        Assert.Null(AppRunRules.DecidedBy(null).Value);
        Assert.Null(AppRunRules.DecidedBy("  ").Value);
        Assert.Equal("sam@acme.test", AppRunRules.DecidedBy(" sam@acme.test ").Value);
        Assert.True(AppRunRules.DecidedBy(new string('a', 200)).IsSuccess);
        Assert.Equal("decidedBy", AppRunRules.DecidedBy(new string('a', 201)).Error!.Field);
        Assert.True(AppRunRules.DecidedBy("sam\u0007").IsFailure);
    }
}
