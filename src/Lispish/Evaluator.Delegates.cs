namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>The evaluator running on this thread, which a delegate made now will call back into.</summary>
    [ThreadStatic] internal static Evaluator? Current;

    /// <summary>Calls a function for .NET, which may be doing so from any thread, or long after it was given it.</summary>
    internal SExprBase CallFromDotNet(SExprBase function, SExprBase[] args)
    {
        ThrowIfDisposed();
        var outer = Current;
        Current = this;
        EnterCall(default);
        try
        {
            return Invoke(function, args, default);
        }
        finally
        {
            _depth--;
            Current = outer;
        }
    }
}
