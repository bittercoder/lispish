namespace Lispish;

/// <summary>What one evaluation of a form keeps while it waits.</summary>
internal struct Progress
{
    public object? State;
    public Environment? Scope;
}

/// <summary>
/// What a form asks of the async method that is evaluating it: something to wait for, after which the form is resumed
/// with what it came to, or what the form comes to.
/// </summary>
internal readonly struct Wait
{
    internal enum Kind : byte
    {
        // What the form comes to.
        Value,
        Tail,
        Await,
        AwaitCall,

        // What is waited for, the form being resumed afterwards.
        For,
        Argument,
        Values,
        Yield,
        Task
    }

    private Wait(Kind next, object subject, Environment? scope, List? call = null) =>
        (Next, Subject, Scope, Call) = (next, subject, scope, call);

    public Kind Next { get; }

    private object Subject { get; }

    public SExprBase Expression => (SExprBase)Subject;

    public Task Work => (Task)Subject;

    public Environment? Scope { get; }

    /// <summary>For <see cref="Kind.AwaitCall"/>, the list that is the call.</summary>
    public List? Call { get; }

    /// <summary>The form comes to this value.</summary>
    public static Wait Value(SExprBase value) => new(Kind.Value, value, null);

    /// <summary>The expression is evaluated in place of the form.</summary>
    public static Wait Tail(SExprBase expression, Environment scope) => new(Kind.Tail, expression, scope);

    /// <summary>The form comes to what the task that this value holds gives, as await does.</summary>
    public static Wait Await(SExprBase task) => new(Kind.Await, task, null);

    /// <summary>
    /// The form awaits a call, whose function and list these are. The body of an async function is carried on with in
    /// place of the form.
    /// </summary>
    public static Wait AwaitCall(SExprBase function, List call, Environment scope) =>
        new(Kind.AwaitCall, function, scope, call);

    /// <summary>The value of the expression.</summary>
    public static Wait For(SExprBase expression, Environment scope) => new(Kind.For, expression, scope);

    /// <summary>The value of an argument of a .NET member, in which a cast also says which type the member is given.</summary>
    public static Wait Argument(SExprBase expression, Environment scope) => new(Kind.Argument, expression, scope);

    /// <summary>The form with what its parts say is a value evaluated, as most forms are given them.</summary>
    public static Wait Values(List form, Environment scope) => new(Kind.Values, form, scope);

    /// <summary>A turn for the other processes that are waiting to run. The form is resumed with nil.</summary>
    public static Wait Yield() => new(Kind.Yield, NilValue.Instance, null);

    /// <summary>Work that is not an evaluation. The form is resumed with nil, and reads what it gave from the task.</summary>
    public static Wait Until(Task work) => new(Kind.Task, work, null);
}
