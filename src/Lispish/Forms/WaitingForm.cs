using System.Runtime.ExceptionServices;

namespace Lispish;

/// <summary>
/// A form that says for itself how it is run in an async function, where there is something in it to wait for. It is not
/// async: it says what it needs, and the one async method that evaluates does the waiting and calls it back, so that a
/// form adds no state machine of its own to a waiting process. What one evaluation is up to is in its
/// <see cref="Progress"/>.
/// </summary>
internal abstract class WaitingForm(string name) : KernelForm(name)
{
    /// <summary>
    /// Whether this is a way of writing the form that it waits in by itself. One that is not is run as most forms are:
    /// what its parts say is a value is waited for first.
    /// </summary>
    public virtual bool Waits(List form) => true;

    /// <summary>
    /// Whether an error that does not say where it was raised is placed at the form, as one in a call is at the call.
    /// </summary>
    public virtual bool PlacesErrors(List form) => false;

    /// <summary>
    /// The first thing the form needs. It may change the scope that the form counts as being in, which errors are placed
    /// by. "tail" says that the form's value is that of the async function it is in.
    /// </summary>
    public abstract Wait Begin(Evaluator evaluator, List form, bool tail, ref Environment env, ref Progress progress);

    /// <summary>The next, given the value of what was asked for.</summary>
    public abstract Wait Resume(
        Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress);

    /// <summary>Whether an error in what was asked for is to be given to <see cref="Caught"/>.</summary>
    public virtual bool Handles(in Progress progress) => false;

    /// <summary>The next, given the error that what was asked for raised.</summary>
    public virtual Wait Caught(
        Evaluator evaluator, List form, Exception error, ref Environment env, ref Progress progress)
    {
        ExceptionDispatchInfo.Throw(error);
        return default; // not reached
    }

    // Counts a reduction of the process, and says whether that used up its turn, so that it should give way.
    private protected static bool UsesUpTurn(bool tail, ref Progress progress)
    {
        if (ProcessSystem.Current is not { } turn) return false;

        turn.CheckDoom();
        if (turn.Reduce())
        {
            progress.State = new Yielded(turn, tail);
            return true;
        }

        turn.CheckDoom();
        return false;
    }

    private protected sealed record Yielded(LispishProcess Turn, bool Tail);
}
