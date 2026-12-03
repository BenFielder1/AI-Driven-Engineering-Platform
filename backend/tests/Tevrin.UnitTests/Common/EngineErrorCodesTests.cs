using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.UnitTests.Common;

/// <summary>
/// FR-262: the engine's error codes are the same wire values as the host's error table. FR-434 (1.0.0): ErrorCodes.cs
/// re-exports the engine's constants instead of spelling them again (<see cref="Fr434ErrorCodeTableTests"/>).
/// </summary>
public class EngineErrorCodesTests
{
    [Fact]
    public void FR262_engine_error_codes_equal_the_host_error_table()
    {
        Assert.Equal(ErrorCodes.Validation, EngineErrorCodes.Validation);
        Assert.Equal(ErrorCodes.Conflict, EngineErrorCodes.Conflict);
    }

    [Fact]
    public void FR374_OUTCOME_TARGET_MISSING_is_in_the_host_error_table_as_409()
    {
        Assert.Equal("OUTCOME_TARGET_MISSING", EngineErrorCodes.OutcomeTargetMissing);
        Assert.Equal(ErrorCodes.OutcomeTargetMissing, EngineErrorCodes.OutcomeTargetMissing);
        Assert.Equal(409, ErrorCodes.StatusCodeFor(ErrorCodes.OutcomeTargetMissing));
    }
}
