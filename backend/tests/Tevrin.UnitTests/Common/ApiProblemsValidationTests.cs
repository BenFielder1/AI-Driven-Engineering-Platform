using Tevrin.Api.Errors;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.UnitTests.Common;

/// <summary>§6 (1.0.0 M89): a VALIDATION error names its field in <c>errors</c>, from details or from its field.</summary>
public sealed class ApiProblemsValidationTests
{
    [Fact]
    public void FR452_an_error_with_a_field_lists_its_message_under_that_field()
    {
        var problem = ApiProblems.Validation(new DomainError(ErrorCodes.Validation, "Bad schema.") { Field = "schema" });

        Assert.Equal(["Bad schema."], problem.ProblemDetails.Errors["schema"]);
    }

    [Fact]
    public void FR441_details_still_map_field_by_field()
    {
        var problem = ApiProblems.Validation(new DomainError(ErrorCodes.Validation, "Invalid.") { Details = ["name: Required.", "source.type: Unknown."] });

        Assert.Equal(["Required."], problem.ProblemDetails.Errors["name"]);
        Assert.Equal(["Unknown."], problem.ProblemDetails.Errors["source.type"]);
    }

    /// <summary>The editor's schema chain (valid JSON Schema, then storable JSON) for the two inputs of the integration test.</summary>
    [Theory]
    [InlineData("""{"type":"object","maximum":1e3}""")]
    [InlineData("""{"type":"object","type":"array"}""")]
    public void FR464_schemas_jsonb_would_change_are_VALIDATION_on_schema(string schema)
    {
        var error = (UserPackCompiler.SchemaProblem(schema) is { } problem
                ? new DomainError(ErrorCodes.Validation, problem) { Field = "schema" }
                : null)
            ?? UserPackEdits.CheckStoredJson("schema", schema);

        Assert.NotNull(error);
        Assert.True(ApiProblems.Validation(error).ProblemDetails.Errors.ContainsKey("schema"));
    }
}
