using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Tevrin.Api.Auth;
using Tevrin.Domain.Access;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-514, FR-520 (1.0.0 M94), §6: the rule tester and the rule catalogue. <c>POST …/pack/rules/{key}/test</c>
/// (Contributor+) runs the saved rule, or an unsaved definition in the body, on sample inputs or a saved example, with a
/// trace of every formula; 400 <c>VALIDATION</c> for inputs that aren't an object or an unknown example; 429
/// <c>RATE_LIMITED</c> past the per-user rate. <c>GET /api/rules/catalogue</c> (any signed-in user) is the check kinds, the
/// functions and the list macros, from the engine's own metadata (the same metadata <c>docs/reference/rules.md</c> is
/// generated from). FR-622 (1.1.0): <c>GET /api/packs/built-ins</c> (any signed-in user) is every official pack's built-ins,
/// the parts that stay in C#, which the builder shows as locked parts.
/// </summary>
public static class UserPackRuleEndpoints
{
    /// <summary>
    /// The largest rule create, update or test body: a definition is at most 64 KB, a rule holds at most 20 examples, and a
    /// test carries a sample document; 2 MB allows for those and the JSON framing. Over it, Kestrel refuses the body.
    /// </summary>
    public const long MaxRuleRequestBytes = 2 * 1024 * 1024;

    internal static void MapRuleTest(RouteGroupBuilder group) =>
        UserPackEndpoints.Describe<PackRuleTestResultDto>(
            group.MapPost("/rules/{key}/test", (Guid id, string key, TestPackRuleRequest request, IProjectAccess access, UserPackEditor editor, CancellationToken ct) =>
                    UserPackEndpoints.Run(access, id, ProjectAction.CreateDraft, () => editor.TestRuleAsync(id, key, request, ct), ct))
                .WithMetadata(new RequestSizeLimitAttribute(MaxRuleRequestBytes))
                .RequireRateLimiting(AuthConstants.RuleTestRateLimit)
                .ProducesProblem(StatusCodes.Status429TooManyRequests),
            "TestPackRule",
            "FR-514: runs the rule (or the unsaved definition in the body) on sample inputs or a saved example (Contributor+): findings, the computed output "
            + "(null for a check), each formula's value or error with its position, and whether a bound stopped it. Definition problems come back as "
            + "diagnostics. FR-515, FR-516: a computation returns its output; a data source sends its requests for real (a saved example uses its responses). "
            + "400 VALIDATION (inputs not an object, an unknown example); 400 TOOL_CALL_BLOCKED (a data source's address isn't allowed); 409 SECRET_REQUIRED "
            + "(a secret with no value, or not confirmed for the host); 404 when the rule isn't saved and no definition is sent; 429 RATE_LIMITED (a real "
            + "data source test also counts against the tool tester's rate, and is audited as PACK_RULE_TESTED).");

    public static IEndpointRouteBuilder MapRuleCatalogueEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/rules/catalogue", GetCatalogue)
            .WithTags("User packs")
            .RequireAuthorization()
            .WithName("GetRuleCatalogue")
            .WithSummary("FR-520: every check kind and formula function (and list macro) with its parameters, description and an example, from the engine's own metadata (any signed-in user).")
            .Produces<RuleCatalogueDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        app.MapGet("/api/packs/built-ins", ListBuiltIns)
            .WithTags("User packs")
            .RequireAuthorization()
            .WithName("ListPackBuiltIns")
            .WithSummary("FR-622: every official pack's built-ins (the parts still written in C#), each with its pack, name, kind (guard or handler), title, description and the inputs it reads (any signed-in user). A user pack naming one gets DEF_USER_PACK_CODE.")
            .Produces<IReadOnlyList<PackBuiltInDto>>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);
        return app;
    }

    private static Ok<RuleCatalogueDto> GetCatalogue() => TypedResults.Ok(Catalogue);

    private static Ok<IReadOnlyList<PackBuiltInDto>> ListBuiltIns() => TypedResults.Ok(BuiltIns);

    /// <summary>FR-622: the built-ins, from <see cref="PackBuiltIns"/> (fixed while the process runs).</summary>
    public static IReadOnlyList<PackBuiltInDto> BuiltIns { get; } =
    [
        .. PackBuiltIns.All.Select(b => new PackBuiltInDto(
            b.PackId, b.Name, b.Kind == PackBuiltInKind.Guard ? PackBuiltInKindDto.Guard : PackBuiltInKindDto.Handler, b.Title, b.Description, b.Inputs, b.Providers)),
    ];

    /// <summary>The catalogue: built once, from metadata that can't change while the process runs.</summary>
    public static RuleCatalogueDto Catalogue { get; } = new(
        CheckKinds.CommonKeys,
        [.. CheckKinds.All.Select(k => new CheckKindDto(
            k.Name,
            [.. k.Parameters.Select(p => new CheckParameterDto(p.Name, p.Type.ToWire(), p.Required, p.PerItem, p.Description))],
            k.FindingWhen,
            k.MessageValues,
            k.Example,
            k.ExampleFinding))],
        [.. FormulaCatalogue.Functions.Select(ToDto)],
        [.. FormulaCatalogue.Macros.Select(ToDto)]);

    private static FormulaFunctionDto ToDto(FormulaFunctionInfo f) =>
        new(f.Name, f.Group, f.Signature, [.. f.Parameters.Select(p => new FormulaParameterDto(p.Name, p.Type, p.Description, p.Optional))], f.Returns, f.Description, f.Example, f.ExampleResult);
}
