namespace Tevrin.Domain.Execution;

/// <summary>
/// FR-630, FR-632: when an attempt that left no change did its work, and when a redelivered one has to do it again. The log
/// of a stored run says what its agent did then, not what the files hold now, so it is never the evidence.
/// </summary>
public static class StepWorkRules
{
    /// <summary>
    /// Whether the conversations start again: the run was stored by an earlier delivery of the job (<paramref name="reused"/>)
    /// and the checkout has no change, so whatever it edited is gone. A stored answer of whole files
    /// (<paramref name="wholeFiles"/>) is written into the checkout again, so it loses nothing.
    /// </summary>
    public static bool MustRedo(bool reused, bool wholeFiles, bool hasChanges) => reused && !wholeFiles && !hasChanges;

    /// <summary>
    /// Whether the branch already had the step's work: nothing changed, the agent finished, and at least one of its edits
    /// went through in this delivery (<paramref name="liveEdits"/>), against this checkout.
    /// </summary>
    public static bool NothingLeftToDo(bool finished, bool hasChanges, int liveEdits) => finished && !hasChanges && liveEdits > 0;

    /// <summary>The redo an attempt is in (0: none): the highest one whose first conversation has a run, counting from 1.</summary>
    public static int CurrentRedo(Func<int, bool> hasRun)
    {
        ArgumentNullException.ThrowIfNull(hasRun);
        var redo = 0;
        while (hasRun(redo + 1))
        {
            redo++;
        }

        return redo;
    }
}
