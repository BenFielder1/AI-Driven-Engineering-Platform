using Tevrin.Domain.Execution;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-630, FR-632: a stored run isn't evidence that a step without changes did its work.</summary>
public class StepWorkRulesTests
{
    [Theory]
    [InlineData(true, false, false, false, true, true)]
    [InlineData(true, false, false, true, true, true)]
    [InlineData(true, false, false, false, false, false)] // every edit was refused, or none was made: nothing to lose
    [InlineData(true, false, true, false, false, false)]
    [InlineData(true, false, true, true, true, false)] // its edits are in the checkpoint
    [InlineData(true, false, true, false, true, true)] // only the edits of its first turns are: the last save failed
    [InlineData(true, true, false, false, true, false)] // whole files are written again
    [InlineData(false, false, false, false, true, false)] // it ran now
    [InlineData(false, false, true, false, true, false)]
    public void FR632_Only_a_stored_run_whose_edits_are_gone_or_incomplete_is_done_again(
        bool reused, bool wholeFiles, bool hasChanges, bool savedAtEnd, bool editsRecorded, bool expected) =>
        Assert.Equal(expected, StepWorkRules.MustRedo(reused, wholeFiles, hasChanges, savedAtEnd, editsRecorded));

    [Theory]
    [InlineData(true, false, 1, true)]
    [InlineData(true, false, 0, false)]
    [InlineData(false, false, 1, false)]
    [InlineData(true, true, 1, false)]
    public void FR630_Nothing_was_left_to_do_only_after_an_edit_made_in_this_delivery(bool finished, bool hasChanges, int liveEdits, bool expected) =>
        Assert.Equal(expected, StepWorkRules.NothingLeftToDo(finished, hasChanges, liveEdits));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void FR632_The_current_redo_is_the_highest_with_a_run(int stored) =>
        Assert.Equal(stored, StepWorkRules.CurrentRedo(redo => redo <= stored));
}
