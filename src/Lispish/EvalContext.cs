namespace Lispish;

/// <summary>Runs a special form, which is given as it is written, its head included.</summary>
internal delegate Step FormEvaluation(EvalContext context, List form);

/// <summary>
/// What a special form's evaluation comes to: its value, or an expression to be evaluated in its place. The expression
/// is in tail position if the form was, so a form loops without recursing. An <see cref="EvalContext"/> makes the latter.
/// </summary>
internal readonly struct Step
{
    internal Step(SExprBase expression, Environment? scope) => (Expression, Scope) = (expression, scope);

    internal SExprBase Expression { get; }

    /// <summary>Where to evaluate the expression; null if it is the value.</summary>
    internal Environment? Scope { get; }

    public static Step Value(SExprBase value) => new(value, null);
}

/// <summary>
/// All that a special form may do: evaluate, carry on with an expression, work in a scope of its own, and raise an
/// error. It gives no way to the evaluator or its scopes, so that what a form relies on can be kept as they change.
/// </summary>
internal readonly struct EvalContext
{
    private readonly Evaluator _evaluator;
    private readonly Environment _scope;

    internal EvalContext(Evaluator evaluator, Environment scope) => (_evaluator, _scope) = (evaluator, scope);

    public SExprBase Eval(SExprBase expression) => _evaluator.Eval(expression, _scope);

    /// <summary>Has an expression evaluated in this scope, in place of the form.</summary>
    public Step Tail(SExprBase expression) => new(expression, _scope);

    /// <summary>Evaluates a body, the last of it in place of the form. An empty one gives nil.</summary>
    public Step TailBody(List body) => Tail(_evaluator.EvalAllButLast(body, _scope));

    /// <summary>A new scope inside this one.</summary>
    public EvalContext Child() => new(_evaluator, new Environment(_scope));

    /// <summary>Binds a name in this scope.</summary>
    public void Bind(Symbol name, SExprBase value)
    {
        Evaluator.RequireBindable(name);
        _scope.Define(name.Name, value);
    }

    /// <summary>The error for a form that is not written as it should be. The wrong part, if given, is underlined.</summary>
    public EvalException Misshapen(string message, List form) => Evaluator.Misshapen(message, form);

    /// <summary>A sequence that is produced when it is first read, counting towards the call depth.</summary>
    public SExprBase Defer(Func<ISequence> produce, SourcePosition at) => _evaluator.Defer(produce, at);

    // For the language's own forms, until how a form is written is described well enough to check it from that.
    internal void CheckIf(List form) => Evaluator.CheckIf(form, _scope);
}
