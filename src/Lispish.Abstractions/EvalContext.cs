namespace Lispish;

/// <summary>
/// What a form may do with the program that runs it: evaluate, carry on with an expression, bind names and work in a
/// scope of its own. A form given by .NET code has no more than that, so that what it relies on can be kept as the
/// evaluator changes; only the language's kernel forms reach further. It is good only while the form is run, or what
/// the form made to be run later.
/// </summary>
public readonly struct EvalContext
{
    // Two references and no more: a third has every form given a copy of its context in memory, which is felt.
    internal readonly LispishHost Owner;

    // An Environment, which Abstractions has no type for.
    internal readonly object Scope;

    internal EvalContext(LispishHost owner, object scope) => (Owner, Scope) = (owner, scope);

    /// <summary>A new scope inside this one, which sees its names. What is bound in it is not seen outside.</summary>
    public EvalContext Child() => new(Owner, Owner.ChildScope(Scope));

    /// <summary>The value of a part: what a value came to, or else what the code of the part gives in this scope.</summary>
    public SExprBase Eval(FormArgument argument) =>
        argument.IsValue ? argument.Value : Owner.EvaluateIn(Runnable(argument), Scope);

    /// <summary>The same, with code evaluated in place of the form.</summary>
    public Step Tail(FormArgument argument) =>
        argument.IsValue ? Step.Value(argument.Value) : new Step(Runnable(argument), Scope);

    /// <summary>Evaluates parts in order, and gives the value of the last. None give nil.</summary>
    public SExprBase EvalBody(IReadOnlyList<FormArgument> body)
    {
        // A form that goes round counts for something each time, whatever its body does.
        Owner.CountFormStep();
        SExprBase value = NilValue.Instance;
        for (var i = 0; i < body.Count; i++) value = Eval(body[i]);
        return value;
    }

    /// <summary>Evaluates parts in order, the last of them in place of the form. None give nil.</summary>
    public Step TailBody(IReadOnlyList<FormArgument> body)
    {
        for (var i = 0; i < body.Count - 1; i++) Eval(body[i]);
        return body.Count == 0 ? Step.Value(NilValue.Instance) : Tail(body[^1]);
    }

    /// <summary>Binds what was written for a <see cref="PartRole.Binds"/> part, in this scope.</summary>
    public void Bind(FormArgument name, SExprBase value)
    {
        FormFaults.Require(name.Role == PartRole.Binds, "only a part that binds a name can be bound");
        Owner.BindIn((Symbol)name.Code, value, Scope);
    }

    /// <summary>Calls a function, such as one that was given to the form as a value, and gives what it returns.</summary>
    public SExprBase Call(SExprBase function, params SExprBase[] arguments) => Owner.CallInForm(function, arguments);

    private static SExprBase Runnable(FormArgument argument)
    {
        FormFaults.Require(argument.Role == PartRole.Code,
            "only a part of code is evaluated: data and names are not code");
        return argument.Code;
    }
}
