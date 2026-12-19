using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Infrastructure.Migrations;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Persistence;

/// <summary>
/// FR-606 (M126AgentModels, D-1.1.0-16): the conversion of <c>models_by_agent</c> from <c>{agent: model}</c> to
/// <c>{agent: {provider, model}}</c>. It deletes only a stored Idea Refinement model equal to the old configured default of
/// the project's provider, and keeps every other value with the project's provider. The SQL is the migration's own
/// (<see cref="M126AgentModels.ConvertModelsSql"/>), run on rows written in the 1.0.0 shape.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AgentModelsMigrationTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> ConvertAsync(Guid projectId, string provider, string oldModels) =>
        await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $"UPDATE project_llm_settings SET provider = {provider}, models_by_agent = {oldModels}::jsonb WHERE project_id = {projectId}", Ct);
#pragma warning disable EF1002 // the migration's constant SQL, no user input
            await db.Database.ExecuteSqlRawAsync(Literal(M126AgentModels.ConvertModelsSql), Ct);
#pragma warning restore EF1002
            return await db.Database
                .SqlQuery<string>($"SELECT models_by_agent::text AS \"Value\" FROM project_llm_settings WHERE project_id = {projectId}")
                .SingleAsync(Ct);
        });

    private static Dictionary<string, (string Provider, string Model)> Read(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!
            .ToDictionary(e => e.Key, e => (e.Value.GetProperty("provider").GetString()!, e.Value.GetProperty("model").GetString()!));

    [Fact]
    public async Task FR606_M126_deletes_only_the_old_configured_Anthropic_refinement_model_and_keeps_the_rest()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        var converted = Read(await ConvertAsync(
            fixture.Project.Id,
            "anthropic",
            """{"idea_refinement":"claude-sonnet-5-5","code_review":"claude-sonnet-5-5","plan_generator":"claude-opus-5-5"}"""));

        Assert.Equal(
            new Dictionary<string, (string, string)>
            {
                ["code_review"] = ("anthropic", "claude-sonnet-5-5"),
                ["plan_generator"] = ("anthropic", "claude-opus-5-5"),
            },
            converted);
    }

    [Theory]
    [InlineData("gpt-6.1-sol")]
    [InlineData("gpt-6.2-sol")]
    public async Task FR606_M126_deletes_the_old_configured_OpenAI_refinement_model(string old)
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        var converted = Read(await ConvertAsync(fixture.Project.Id, "openai", $$"""{"idea_refinement":"{{old}}","spec_generator":"gpt-6.3-astra"}"""));

        Assert.Equal(new Dictionary<string, (string, string)> { ["spec_generator"] = ("openai", "gpt-6.3-astra") }, converted);
    }

    [Fact]
    public async Task FR606_M126_keeps_a_refinement_model_that_isnt_the_old_default_of_the_projects_provider()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        // claude-sonnet-5-5 on an OpenRouter project wasn't a configured default (it couldn't have been), and another
        // Anthropic model isn't either.
        var openRouter = Read(await ConvertAsync(fixture.Project.Id, "openrouter", """{"idea_refinement":"claude-sonnet-5-5"}"""));
        var anthropic = Read(await ConvertAsync(fixture.Project.Id, "anthropic", """{"idea_refinement":"claude-haiku-5-5"}"""));

        Assert.Equal(("openrouter", "claude-sonnet-5-5"), openRouter["idea_refinement"]);
        Assert.Equal(("anthropic", "claude-haiku-5-5"), anthropic["idea_refinement"]);
    }

    [Fact]
    public async Task FR606_M126_keeps_choices_already_in_the_new_shape_and_drops_blank_models()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        var converted = Read(await ConvertAsync(
            fixture.Project.Id,
            "anthropic",
            """{"code_review":{"provider":"gemini","model":"gemini-4-carbon"},"spec_generator":"  "}"""));

        Assert.Equal(new Dictionary<string, (string, string)> { ["code_review"] = ("gemini", "gemini-4-carbon") }, converted);
    }

    [Theory]
    [InlineData("anthropic", "claude-opus-5-5")]
    [InlineData("openai", "gpt-6-astra")]
    [InlineData("ollama", "qwen2.5-coder")]
    public async Task FR606_M126_deletes_a_stack_analyst_model_equal_to_the_providers_old_default_model(string provider, string model)
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        var converted = Read(await ConvertAsync(fixture.Project.Id, provider, $$"""{"stack_analyst":"{{model}}","code_review":"{{model}}"}"""));

        Assert.Equal(new Dictionary<string, (string, string)> { ["code_review"] = (provider, model) }, converted);
    }

    [Fact]
    public async Task FR606_M126_Down_keeps_choices_on_the_projects_provider_as_models_and_drops_the_others()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var id = fixture.Project.Id;

        var reverted = await ProjectApi.WithDbAsync(factory, async db =>
        {
            await db.Database.ExecuteSqlAsync(
                $$$"""UPDATE project_llm_settings SET provider = 'anthropic', models_by_agent = '{"code_review":{"provider":"anthropic","model":"claude-sonnet-5-5"},"plan_generator":{"provider":"gemini","model":"gemini-4-carbon"}}'::jsonb WHERE project_id = {{{id}}}""",
                Ct);

            // Down touches every row: run it in a transaction that is rolled back, so other projects keep the current shape.
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
#pragma warning disable EF1002 // the migration's constant SQL, no user input
            await db.Database.ExecuteSqlRawAsync(Literal(M126AgentModels.RevertModelsSql), Ct);
#pragma warning restore EF1002
            var text = await db.Database.SqlQuery<string>($"SELECT models_by_agent::text AS \"Value\" FROM project_llm_settings WHERE project_id = {id}").SingleAsync(Ct);
            await transaction.RollbackAsync(Ct);
            return text;
        });

        Assert.Equal(new Dictionary<string, string> { ["code_review"] = "claude-sonnet-5-5" }, JsonSerializer.Deserialize<Dictionary<string, string>>(reverted));
    }

    // ExecuteSqlRaw formats its text like string.Format; the migration's SQL holds JSON braces, which run as written
    // through migrationBuilder.Sql, so they're escaped here.
    private static string Literal(string sql) => sql.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);
}
