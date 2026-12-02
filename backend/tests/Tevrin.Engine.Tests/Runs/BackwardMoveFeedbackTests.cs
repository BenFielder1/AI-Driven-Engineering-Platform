using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Tests.Pipelines;

namespace Tevrin.Engine.Tests.Runs;

/// <summary>
/// FR-393, §4.87 (0.9.0, M78): the feedback a stage re-entered by a route or a veto's <c>on_veto: { to }</c> gets: the
/// cause line, then the <c>route_reason</c> or the veto findings one per line; a route without a reason says so.
/// </summary>
public class BackwardMoveFeedbackTests
{
    private static PipelineDefinition Editorial => Fixtures.Load("fixture-editorial.pipeline.yaml");

    private static PipelineDefinition Veto => Fixtures.Load("fixture-veto.pipeline.yaml");

    [Fact]
    public void FR393_the_route_reason_of_the_section_3_5_example_is_read_and_becomes_the_researchers_feedback()
    {
        const string Output = """{ "route": "research", "route_reason": "Source s2 is from 2019; find newer data" }""";

        var reason = BackwardMoveFeedback.ReadRouteReason(Output);

        Assert.Equal("research", RunDriverRules.ReadRoute(Output));
        Assert.Equal("Source s2 is from 2019; find newer data", reason);
        Assert.Equal("Sent back by edit (route)\nSource s2 is from 2019; find newer data", BackwardMoveFeedback.OfRoute("edit", reason));
    }

    [Theory]
    [InlineData("""{ "route": "research" }""")]
    [InlineData("""{ "route": "research", "route_reason": "   " }""")]
    [InlineData("""{ "route": "research", "route_reason": 42 }""")]
    [InlineData("""{ "route": "research", "route_reason": null }""")]
    [InlineData("# Edit\n\nroute: research\n")]
    [InlineData("")]
    [InlineData(null)]
    public void FR393_a_route_without_a_reason_says_so(string? output)
    {
        Assert.Null(BackwardMoveFeedback.ReadRouteReason(output));
        Assert.Equal("Sent back by edit with no reason.", BackwardMoveFeedback.OfRoute("edit", BackwardMoveFeedback.ReadRouteReason(output)));
    }

    [Fact]
    public void FR393_a_route_reason_is_trimmed_and_cut_to_4000_characters()
    {
        var reason = BackwardMoveFeedback.ReadRouteReason($$"""{ "route": "write", "route_reason": "  {{new string('x', 4100)}}  " }""");

        Assert.Equal(BackwardMoveFeedback.MaxRouteReasonLength, reason!.Length);
        Assert.Equal(4000, BackwardMoveFeedback.MaxRouteReasonLength);
    }

    [Fact]
    public void FR393_a_route_reason_cut_keeps_a_surrogate_pair_whole()
    {
        var text = new string('x', 3999) + "\U0001F600" + "tail";

        var reason = BackwardMoveFeedback.ReadRouteReason(System.Text.Json.JsonSerializer.Serialize(new { route = "write", route_reason = text }));

        Assert.Equal(new string('x', 3999), reason);
    }

    [Fact]
    public void FR393_the_veto_findings_of_the_section_3_5_example_are_one_per_line()
    {
        var feedback = BackwardMoveFeedback.OfVeto("size", ["risk-manager: K1: size 8% > 5%", " ", "flow.position-limit: The position is over 2% of equity."]);

        Assert.Equal("Vetoed at size\nrisk-manager: K1: size 8% > 5%\nflow.position-limit: The position is over 2% of equity.", feedback);
        Assert.Contains("K1: size 8% > 5%", feedback, StringComparison.Ordinal);
    }

    [Fact]
    public void FR393_feedback_is_secret_redacted()
    {
        Assert.Equal("Sent back by edit (route)\nUse key [redacted] instead", BackwardMoveFeedback.OfRoute("edit", "Use key sk-ant-api03-AbC_123-xyz instead"));
        Assert.Equal("Vetoed at size\nUse key [redacted] instead", BackwardMoveFeedback.OfVeto("size", ["Use key sk-ant-api03-AbC_123-xyz instead"]));
    }

    [Fact]
    public void FR393_the_stored_findings_are_read_back_from_the_execution()
    {
        Assert.Equal(["risk-manager: K1: size 8% > 5%"], BackwardMoveFeedback.StoredFindings("""["risk-manager: K1: size 8% > 5%"]"""));
        Assert.Empty(BackwardMoveFeedback.StoredFindings(null));
        Assert.Empty(BackwardMoveFeedback.StoredFindings("not json"));
    }

    [Fact]
    public void FR393_the_cause_is_a_route_to_a_declared_target_or_a_veto_to_on_veto_to()
    {
        var edit = Editorial.FindStage("edit")!;
        var size = Veto.FindStage("size")!;

        Assert.Equal(BackwardCause.Route, BackwardMoveFeedback.CauseOf(edit, "research", vetoed: false));
        Assert.Equal(BackwardCause.Route, BackwardMoveFeedback.CauseOf(edit, "write", vetoed: false));
        Assert.Null(BackwardMoveFeedback.CauseOf(edit, "edit", vetoed: false));
        Assert.Equal(BackwardCause.Veto, BackwardMoveFeedback.CauseOf(size, "propose", vetoed: true));
        Assert.Null(BackwardMoveFeedback.CauseOf(size, "order", vetoed: true));
        Assert.Null(BackwardMoveFeedback.CauseOf(size, "propose", vetoed: false));
    }
}
