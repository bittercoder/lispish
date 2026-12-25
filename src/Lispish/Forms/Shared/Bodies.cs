namespace Lispish;

/// <summary>
/// The body of a form such as do or let, in an async function: each expression is waited for but the last, which is carried
/// on with in place of the form. While it waits, the form's state is what is left, from the expression waited for.
/// </summary>
internal static class Bodies
{
    public static Wait Start(List body, Environment env, ref Progress progress)
    {
        if (body.IsEmpty) return Wait.Tail(NilValue.Instance, env);
        if (body.Rest.IsEmpty) return Wait.Tail(body.First, env);
        progress.State = body;
        return Wait.For(body.First, env);
    }

    /// <summary>What comes after the expression that was waited for.</summary>
    public static Wait Next(Environment env, ref Progress progress) =>
        Start(((List)progress.State!).Rest, env, ref progress);
}
