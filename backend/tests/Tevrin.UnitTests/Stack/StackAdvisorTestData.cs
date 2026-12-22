using System.Text.Json;
using System.Text.Json.Nodes;
using Tevrin.Domain.Stack;

namespace Tevrin.UnitTests.Stack;

/// <summary>FR-642: Stack Advisor answers for the rule tests, as JSON the test can change.</summary>
internal static class StackAdvisorTestData
{
    public static readonly StackVcsPick OnGitHub = new(StackPinning.GitHubVcs);

    /// <summary>Next.js full-stack with Prisma on <paramref name="host"/> and Supabase.</summary>
    public static JsonObject NextJs(string host = "deploy-vercel", string databaseHost = "supabase") =>
        Reply("fe-nextjs", "none", "data-prisma", host, "none", databaseHost);

    /// <summary>An ASP.NET Core API without a UI on <paramref name="host"/>.</summary>
    public static JsonObject AspNetApi(string host = "deploy-render", string databaseHost = "none") =>
        Reply("none", "be-aspnet", databaseHost == "none" ? "none" : "data-efcore-postgres", "none", host, databaseHost);

    public static JsonObject Reply(string frontend, string backend, string data, string frontendHost, string backendHost, string databaseHost) => new()
    {
        ["fits"] = true,
        ["summary"] = "It suits the brief.",
        ["layers"] = new JsonObject
        {
            ["frontend"] = Layer(frontend),
            ["backend"] = Layer(backend),
            ["data"] = Layer(data),
            ["frontendHost"] = Layer(frontendHost),
            ["backendHost"] = Layer(backendHost),
            ["databaseHost"] = Layer(databaseHost),
        },
        ["originModel"] = null,
        ["uncovered"] = new JsonArray(),
        ["differentStack"] = null,
    };

    public static JsonObject Layer(string option, params string[] alternatives) => new()
    {
        ["option"] = option,
        ["reason"] = $"Reason for {option}.",
        ["alternatives"] = new JsonArray([.. alternatives.Select(a => (JsonNode)new JsonObject { ["option"] = a, ["reason"] = $"Reason for {a}." })]),
    };

    public static JsonObject With(this JsonObject reply, string layer, string option, params string[] alternatives)
    {
        reply["layers"]![layer] = Layer(option, alternatives);
        return reply;
    }

    public static StackAdvice Advice(JsonObject reply, StackVcsPick? vcs = null)
    {
        var result = StackAdvisor.CheckReply(reply.ToJsonString(), StackTestCatalog.Catalog, vcs ?? OnGitHub);
        Assert.True(result.IsSuccess, result.Error?.Message);
        return result.Value;
    }

    public static StackSettlement Settle(JsonObject reply, params string[] connected) =>
        StackAdvisor.Settle(Advice(reply), StackTestCatalog.Catalog, OnGitHub, connected.ToHashSet(StringComparer.Ordinal));

    public static StackRecommendedChoice Of(this StackSettlement settlement, string choice) => settlement.Choices.Single(c => c.Choice == choice);

    public static string Json(object value) => JsonSerializer.Serialize(value);
}
