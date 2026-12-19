using Microsoft.Extensions.Diagnostics.HealthChecks;
using Tevrin.Api.Health;

namespace Tevrin.UnitTests.Hosting;

/// <summary>FR-615: readiness names the Build projects the start-up check found with no pipeline run, without failing.</summary>
public class BuildRunsHealthCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FR615_before_the_check_runs_readiness_is_healthy()
    {
        var result = await new BuildRunsHealthCheck(new BuildRunsReport()).CheckHealthAsync(new HealthCheckContext(), Ct);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task FR615_with_every_Build_project_on_a_run_readiness_is_healthy()
    {
        var report = new BuildRunsReport();
        report.Record(0, []);

        var result = await new BuildRunsHealthCheck(report).CheckHealthAsync(new HealthCheckContext(), Ct);

        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact]
    public async Task FR615_a_Build_project_without_a_run_makes_readiness_degraded_with_a_count_and_no_id()
    {
        var id = Guid.CreateVersion7();
        var report = new BuildRunsReport();
        report.Record(1, [id]);

        var result = await new BuildRunsHealthCheck(report).CheckHealthAsync(new HealthCheckContext(), Ct);

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.StartsWith("1 Build project(s)", result.Description, StringComparison.Ordinal);
        Assert.DoesNotContain(id.ToString(), result.Description, StringComparison.Ordinal);
    }
}
