using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tevrin.Api.Errors;
using Tevrin.Api.Logging;
using Tevrin.Hosting;

namespace Tevrin.UnitTests.Hosting;

/// <summary>FR-431: the shared hosting library's rules, as Tevrin.Api uses them.</summary>
public class TevrinHostingTests
{
    [Theory]
    [InlineData("/api/approvals/abc123", "/api/approvals/[redacted]")]
    [InlineData("/api/approvals/abc123/approve", "/api/approvals/[redacted]/approve")]
    [InlineData("/API/Approvals/abc123", "/API/Approvals/[redacted]")]
    [InlineData("/api/approvals", "/api/approvals")]
    [InlineData("/api/approvals/", "/api/approvals/")]
    [InlineData("/api/projects/abc123", "/api/projects/abc123")]
    [InlineData("/api/approvalsx/abc123", "/api/approvalsx/abc123")]
    public void FR431_sensitive_paths_redact_the_credential_segment_as_before(string path, string expected)
    {
        var paths = new SensitivePaths(LogPaths.Prefixes);

        Assert.Equal(expected, paths.Redact(new PathString(path)));
        Assert.Equal(expected, LogPaths.Redact(new PathString(path)));
        Assert.Equal(expected != path, paths.IsSensitive(new PathString(path)));
    }

    [Fact]
    public void FR431_a_host_without_sensitive_prefixes_redacts_nothing()
    {
        var paths = new SensitivePaths([]);

        Assert.Equal("/api/approvals/abc123", paths.Redact(new PathString("/api/approvals/abc123")));
        Assert.False(paths.IsSensitive(new PathString("/api/approvals/abc123")));
    }

    [Fact]
    public void FR431_validation_error_keys_are_camel_cased_per_segment_and_merged()
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Git.RepoUrl"] = ["a"],
            ["git.repoUrl"] = ["b"],
            ["Channels[0].Target"] = ["c"],
            ["name"] = ["d"],
        };

        ProblemDetailsSetup.CamelCaseErrorKeys(errors);

        Assert.Equal(["b", "a"], errors["git.repoUrl"]);
        Assert.Equal(["c"], errors["channels[0].target"]);
        Assert.Equal(["d"], errors["name"]);
        Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void FR431_the_api_problem_keys_are_the_hosting_keys()
    {
        Assert.Equal("errorCode", ApiProblems.ErrorCodeKey);
        Assert.Equal("traceId", ApiProblems.TraceIdKey);
        Assert.Equal(ProblemKeys.ErrorCode, ApiProblems.ErrorCodeKey);
        Assert.Equal(ProblemKeys.TraceId, ApiProblems.TraceIdKey);
    }

    [Fact]
    public void FR431_forwarded_headers_settings_bind_validate_and_apply()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(Config(("ForwardedHeaders:ForwardLimit", "2"), ("ForwardedHeaders:KnownNetworks:0", "10.0.0.0/8")));
        services.AddTevrinForwardedHeaders();
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost, options.ForwardedHeaders);
        Assert.Equal(2, options.ForwardLimit);
        Assert.Single(options.KnownIPNetworks);
        Assert.Empty(options.KnownProxies);
    }

    [Theory]
    [InlineData("ForwardedHeaders:ForwardLimit", "9")]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "not-a-cidr")]
    public void FR431_invalid_forwarded_headers_settings_fail_validation(string key, string value)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(Config((key, value)));
        services.AddTevrinForwardedHeaders();
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ForwardedHeadersSettings>>().Value);
    }

    [Fact]
    public void FR431_add_tevrin_hosting_registers_problem_details_forwarded_headers_and_the_redactor()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.AddTevrinHosting(new TevrinHostingOptions
        {
            ServiceName = "tevrin-test",
            SensitivePathPrefixes = LogPaths.Prefixes,
            DefaultErrorCodeFor = ApiProblems.DefaultCodeFor,
        });

        Assert.Contains(builder.Services, d => d.ServiceType == typeof(IProblemDetailsService));
        Assert.Contains(builder.Services, d => d.ServiceType == typeof(SensitivePaths));
        Assert.Contains(builder.Services, d => d.ServiceType == typeof(TevrinHostingOptions));
        Assert.Contains(builder.Services, d => d.ServiceType == typeof(IConfigureOptions<ForwardedHeadersSettings>));
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();
}
