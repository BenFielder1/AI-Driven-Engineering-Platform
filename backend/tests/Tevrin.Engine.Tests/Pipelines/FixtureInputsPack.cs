using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-509 (M93b): the test pack <c>fixture-inputs</c> (<c>Fixtures/fixture-inputs.pipeline.yaml</c>), whose guards and
/// handlers read only their declared inputs (<see cref="DeclaredInputsFact"/>), never a store.
/// </summary>
public sealed class FixtureInputsPack : IPipelinePack
{
    public const string PipelineId = "fixture-inputs";
    public const string DefinitionName = "fixture-inputs.pipeline.yaml";
    public const string PostingTitledGuard = "fixture-inputs.posting-titled";
    public const string ProfileVetoGuard = "fixture-inputs.profile-veto";
    public const string ScreenHandler = "fixture-inputs.screen";
    public const string SummariseHandler = "fixture-inputs.summarise";

    public string Id => PipelineId;

    public static PackCatalog Catalog { get; } = new()
    {
        Guards = [PostingTitledGuard, ProfileVetoGuard],
        Handlers = [ScreenHandler, SummariseHandler],
    };

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(DefinitionName, Fixtures.Read(DefinitionName));
        registry.AddGuard(PostingTitledGuard);
        registry.AddGuard(ProfileVetoGuard);
        registry.AddStageHandler(ScreenHandler);
        registry.AddStageHandler(SummariseHandler);
    }
}

/// <summary>The <c>requires</c> guard: the declared <c>posting</c> has a non-empty <c>title</c>.</summary>
public sealed class PostingTitledGuard : IGuard
{
    public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var posting = context.Facts.Get<DeclaredInputsFact>()!["posting"];
        return Task.FromResult(FixtureInputs.Text(posting, "title") is { Length: > 0 } ? GuardResult.Pass : GuardResult.Fail("the posting has no title"));
    }
}

/// <summary>The veto: the screened title is one the pinned profile excludes (no profile pinned: nothing is excluded).</summary>
public sealed class ProfileVetoGuard : IGuard
{
    public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()!;
        var title = FixtureInputs.Text(inputs["screening"], "title");
        var excluded = inputs["profile"] is { ValueKind: JsonValueKind.Object } profile && profile.TryGetProperty("excluded", out var list)
            ? list.EnumerateArray().Select(e => e.GetString()).ToList()
            : [];
        return Task.FromResult(excluded.Contains(title) ? GuardResult.Fail($"'{title}' is excluded by the profile") : GuardResult.Pass);
    }
}

/// <summary>The screen handler: a JSON screening built only from its declared inputs.</summary>
public sealed class ScreenHandler : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()!;
        var output = JsonSerializer.Serialize(new
        {
            title = FixtureInputs.Text(inputs["posting"], "title"),
            profile = inputs["profile"].ValueKind == JsonValueKind.Null ? null : FixtureInputs.Text(inputs["profile"], "name"),
            earlier = inputs["earlier"].GetArrayLength(),
            scores = inputs["scores"].GetArrayLength(),
            run = inputs["run"].GetProperty("id").GetString(),
            at = inputs["now"].GetString(),
        });
        return Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Completed) { Output = output });
    }
}

/// <summary>The summarise handler: how many screening versions there are, and the validator warnings on the current one.</summary>
public sealed class SummariseHandler : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()!;
        var output = string.Create(
            CultureInfo.InvariantCulture,
            $"{inputs["screenings"].GetArrayLength()} screenings, {inputs["warnings"].GetArrayLength()} warnings");
        return Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Completed) { Output = output });
    }
}

internal static class FixtureInputs
{
    public static string? Text(JsonElement value, string property) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()
            : null;
}
