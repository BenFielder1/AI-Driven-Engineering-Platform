using Tevrin.Domain.Entities;
using Tevrin.Domain.Stack;
using static Tevrin.UnitTests.Stack.StackAdvisorTestData;

namespace Tevrin.UnitTests.Stack;

/// <summary>FR-643, §4.138 rules 3 and 4: the hosts settled by code, and which connections count.</summary>
public class StackAdvisorHostTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    // ---------------------------------------------------------------- the five rows of §4.138's table

    [Fact]
    public void FR643_Row_1_Nextjs_on_Vercel_with_Netlify_connected_is_Netlify()
    {
        var host = Settle(NextJs(), "netlify").Of("frontendHost");

        Assert.Equal(("deploy-netlify", (StackConnectionState?)StackConnectionState.Connected), (host.Option, host.Connection));
        Assert.Contains("already have a Netlify connection", host.Reason, StringComparison.Ordinal);
        Assert.Equal(new StackAdvicePick("deploy-vercel", "Reason for deploy-vercel."), host.Alternatives[0]);
    }

    [Fact]
    public void FR643_Row_2_Nextjs_on_Vercel_with_Vercel_and_Netlify_connected_stays_Vercel()
    {
        var host = Settle(NextJs(), "vercel", "netlify").Of("frontendHost");

        Assert.Equal(("deploy-vercel", (StackConnectionState?)StackConnectionState.Connected, "Reason for deploy-vercel."), (host.Option, host.Connection, host.Reason));
    }

    [Fact]
    public void FR643_Row_3_an_ASPNET_API_on_Render_with_only_Vercel_connected_stays_Render_and_needs_a_connection()
    {
        var host = Settle(AspNetApi(), "vercel").Of("backendHost");

        Assert.Equal(("deploy-render", (StackConnectionState?)StackConnectionState.NeedsConnection), (host.Option, host.Connection));
    }

    [Fact]
    public void FR643_Row_4_an_ASPNET_API_on_Render_with_Railway_connected_is_Railway()
    {
        var host = Settle(AspNetApi(), "railway").Of("backendHost");

        Assert.Equal(("deploy-railway", (StackConnectionState?)StackConnectionState.Connected), (host.Option, host.Connection));
    }

    [Fact]
    public void FR643_Row_5_a_static_site_on_GitHub_Pages_with_an_expired_connection_stays_GitHub_Pages()
    {
        var expired = StackConnections.Counts(PlatformProvider.Netlify, PlatformConnectionStatus.Valid, Now.AddDays(-1), Now);
        string[] connected = expired ? ["netlify"] : [];

        var settled = Settle(Reply("fe-vanilla", "none", "none", "deploy-github-pages", "none", "none"), connected);

        Assert.False(expired);
        Assert.Equal("deploy-github-pages", settled.Option("frontendHost"));
    }

    // ---------------------------------------------------------------- the rule around the table

    [Fact]
    public void FR643_The_advisors_alternatives_rank_before_the_catalogs_order()
    {
        var reply = NextJs().With("frontendHost", "deploy-vercel", "deploy-railway");

        Assert.Equal("deploy-railway", Settle(reply, "netlify", "railway").Option("frontendHost"));
    }

    [Fact]
    public void FR643_A_host_without_a_caveat_ranks_before_one_with_a_caveat() =>
        Assert.Equal("deploy-railway", Settle(NextJs(), "cloudflare", "railway").Option("frontendHost")); // Cloudflare: R6 caveat for Next.js

    [Fact]
    public void FR643_GitHub_Pages_is_never_chosen_only_because_GitHub_is_connected()
    {
        var host = Settle(Reply("fe-vanilla", "none", "none", "deploy-vercel", "none", "none"), "github").Of("frontendHost");

        Assert.Equal(("deploy-vercel", (StackConnectionState?)StackConnectionState.NeedsConnection), (host.Option, host.Connection));
    }

    [Fact]
    public void FR643_A_layer_of_none_stays_none_and_an_external_database_needs_no_connection()
    {
        var settled = Settle(NextJs(databaseHost: "external"), "vercel", "supabase", "render");

        Assert.Equal(("none", (StackConnectionState?)StackConnectionState.NotNeeded), (settled.Of("backendHost").Option, settled.Of("backendHost").Connection));
        Assert.Equal(("external", (StackConnectionState?)StackConnectionState.NotNeeded), (settled.Of("databaseHost").Option, settled.Of("databaseHost").Connection));
    }

    [Fact]
    public void FR643_Only_the_host_layers_have_a_connection_and_the_rest_of_the_stack_never_changes()
    {
        var settled = Settle(AspNetApi(databaseHost: "render-postgres"), "vercel", "supabase");

        Assert.Equal(["none", "be-aspnet", "data-efcore-postgres"], settled.Choices.Take(3).Select(c => c.Option));
        Assert.All(settled.Choices.Take(3), c => Assert.Null(c.Connection));
        Assert.Equal("supabase", settled.Option("databaseHost"));
    }

    [Fact]
    public void FR643_Every_settled_stack_passes_the_resolver()
    {
        string[] providers = ["vercel", "netlify", "cloudflare", "render", "railway", "supabase", "github"];
        System.Text.Json.Nodes.JsonObject[] replies =
        [
            NextJs(), NextJs("deploy-railway", "railway-postgres"), AspNetApi(databaseHost: "render-postgres"), AspNetApi("deploy-railway", "railway-postgres"),
            Reply("fe-react-vite", "be-fastapi", "data-sqlalchemy", "deploy-vercel", "deploy-render", "render-postgres"),
            Reply("fe-vue", "none", "data-supabase", "deploy-github-pages", "none", "supabase"),
        ];
        foreach (var reply in replies)
        {
            for (var mask = 0; mask < 1 << providers.Length; mask++)
            {
                var connected = providers.Where((_, i) => (mask & (1 << i)) != 0).ToHashSet(StringComparer.Ordinal);
                var profile = StackAdvisor.ToProfile(Advice(reply), StackTestCatalog.Catalog, OnGitHub, connected);

                Assert.True(StackProfile.Approve(profile.Document, StackTestCatalog.Catalog, OnGitHub).IsSuccess, $"{reply.ToJsonString()} with {string.Join(", ", connected)}");
            }
        }
    }

    // ---------------------------------------------------------------- rule 4

    [Fact]
    public void FR643_Rule_4_the_advisors_sentence_is_kept_only_while_a_connection_is_missing()
    {
        var reply = AspNetApi();
        reply["differentStack"] = "A Next.js app could run on Vercel.";

        Assert.Equal("A Next.js app could run on Vercel.", Settle(reply, "vercel").DifferentStack);
        Assert.Null(Settle(reply, "render").DifferentStack);
    }

    [Fact]
    public void FR643_Rule_4_when_the_advisor_says_nothing_the_code_names_a_stack_the_connection_can_run()
    {
        var hint = Settle(AspNetApi(), "vercel").DifferentStack;

        Assert.NotNull(hint);
        Assert.Contains("could run on Vercel", hint, StringComparison.Ordinal);
        Assert.DoesNotContain("ASP.NET", hint, StringComparison.Ordinal);
        Assert.Null(Settle(AspNetApi()).DifferentStack); // nothing connected: no stack avoids a connection
        Assert.Null(Settle(NextJs()).DifferentStack);
    }

    // ---------------------------------------------------------------- which connections count

    [Theory]
    [InlineData(PlatformProvider.Vercel, PlatformConnectionStatus.Valid, null, true)]
    [InlineData(PlatformProvider.Supabase, PlatformConnectionStatus.Valid, 1, true)]
    [InlineData(PlatformProvider.Vercel, PlatformConnectionStatus.Valid, 0, false)]
    [InlineData(PlatformProvider.Vercel, PlatformConnectionStatus.Invalid, null, false)]
    [InlineData(PlatformProvider.Vercel, PlatformConnectionStatus.InsufficientScope, null, false)]
    [InlineData(PlatformProvider.Vercel, PlatformConnectionStatus.Unchecked, null, false)]
    [InlineData(PlatformProvider.Jira, PlatformConnectionStatus.Valid, null, false)]
    [InlineData(PlatformProvider.Linear, PlatformConnectionStatus.Valid, null, false)]
    public void FR643_A_platform_connection_counts_when_valid_and_not_expired(PlatformProvider provider, PlatformConnectionStatus status, int? expiresInDays, bool counts) =>
        Assert.Equal(counts, StackConnections.Counts(provider, status, expiresInDays is { } d ? Now.AddDays(d) : null, Now));

    [Fact]
    public void FR643_A_Git_connection_counts_when_valid_and_renewable()
    {
        Assert.True(StackConnections.Counts(GitConnectionStatus.Valid, null, Now.AddHours(-1), canRefresh: true, Now));
        Assert.False(StackConnections.Counts(GitConnectionStatus.Valid, null, Now.AddHours(-1), canRefresh: false, Now));
        Assert.False(StackConnections.Counts(GitConnectionStatus.Valid, Now, null, canRefresh: true, Now));
        Assert.False(StackConnections.Counts(GitConnectionStatus.Invalid, null, null, canRefresh: true, Now));

        Assert.True(StackConnections.Counts(GitHubConnectionStatus.Valid, null, false, null, Now));
        Assert.True(StackConnections.Counts(GitHubConnectionStatus.Valid, Now.AddHours(-1), true, Now.AddDays(1), Now));
        Assert.False(StackConnections.Counts(GitHubConnectionStatus.Valid, Now.AddHours(-1), true, Now.AddHours(-1), Now));
        Assert.False(StackConnections.Counts(GitHubConnectionStatus.Invalid, null, true, null, Now));
    }

    [Fact]
    public void FR643_The_advisor_is_told_provider_names_only()
    {
        Assert.Equal("- Vercel (platform)\n- GitHub (git)", StackConnections.PromptText(new HashSet<string> { "github", "vercel" }));
        Assert.Equal("None.", StackConnections.PromptText(new HashSet<string>()));
    }
}
