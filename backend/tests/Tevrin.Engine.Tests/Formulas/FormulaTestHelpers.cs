using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Tests.Formulas;

/// <summary>Evaluates formulas with JSON inputs for the FR-510, FR-511 and FR-521 tests.</summary>
internal static class FormulaTestHelpers
{
    public static FormulaResult Eval(string formula, params (string Name, string Json)[] inputs) =>
        Formula.Evaluate(
            formula,
            inputs.ToDictionary(i => i.Name, i => FormulaValue.FromJson(i.Json), StringComparer.Ordinal),
            TestContext.Current.CancellationToken);

    /// <summary>The value as compact JSON; fails the test with the error when there is one.</summary>
    public static string Json(string formula, params (string Name, string Json)[] inputs)
    {
        var result = Eval(formula, inputs);
        Assert.True(result.IsSuccess, $"{formula}: {result.Error}");
        return result.Value!.ToJsonString();
    }

    /// <summary>The error code; fails the test when the formula has a value.</summary>
    public static string ErrorCode(string formula, params (string Name, string Json)[] inputs)
    {
        var result = Eval(formula, inputs);
        Assert.False(result.IsSuccess, $"{formula} gave {result.Value}");
        return result.Error!.Code;
    }
}
