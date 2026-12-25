namespace Lispish;

/// <summary>Runs a special form, which is given as it is written, its head included.</summary>
internal delegate Step FormEvaluation(EvalContext context, List form);

/// <summary>Raises the error for how a special form is written, without evaluating anything.</summary>
internal delegate void FormCheck(EvalContext context, List form);

/// <summary>Which of a program's definitions of a form's name are called in its place.</summary>
internal enum Redefinition
{
    /// <summary>None: the name is always the form.</summary>
    Never,

    /// <summary>Anything bound to the name, where the name is written.</summary>
    ByAnyBinding,

    /// <summary>
    /// A macro that a module defines, where the name is written in code of its own, but not where a macro's template
    /// uses it, nor in lib/core, so that all of those go on meaning the form.
    /// </summary>
    ByModuleMacro
}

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

    private readonly Evaluator.SpecialForm _form; // the descriptor of the form that this is the context of

    internal EvalContext(Evaluator evaluator, Environment scope, Evaluator.SpecialForm form) =>
        (_evaluator, _scope, _form) = (evaluator, scope, form);

    public SExprBase Eval(SExprBase expression) => _evaluator.Eval(expression, _scope);

    /// <summary>Has an expression evaluated in this scope, in place of the form.</summary>
    public Step Tail(SExprBase expression) => new(expression, _scope);

    /// <summary>Evaluates a body, the last of it in place of the form. An empty one gives nil.</summary>
    public Step TailBody(List body) => Tail(_evaluator.EvalAllButLast(body, _scope));

    /// <summary>Evaluates a body and gives the value of the last of it. An empty one gives nil.</summary>
    public SExprBase EvalBody(List body) => Eval(_evaluator.EvalAllButLast(body, _scope));

    /// <summary>A new scope inside this one.</summary>
    public EvalContext Child() => new(_evaluator, new Environment(_scope), _form);

    /// <summary>Binds a name in this scope.</summary>
    public void Bind(Symbol name, SExprBase value)
    {
        Evaluator.RequireBindable(name);
        _scope.Define(name.Name, value);
    }

    /// <summary>The error for a form that is not written as it should be, which its signature words.</summary>
    public EvalException Misshapen(List form) => Evaluator.Misshapen(form, _form);

    /// <summary>
    /// Raises the error for a form with more or fewer parts than its descriptor says, or with a part's word written
    /// where its value goes.
    /// </summary>
    public void CheckParts(List form) => Evaluator.CheckParts(form, _form, _scope);

    /// <summary>The error for a form that is not written as it should be. The wrong part, if given, is underlined.</summary>
    public EvalException Misshapen(string message, List form) =>
        Evaluator.Misshapen(message, form, descriptor: _form);

    /// <summary>A sequence that is produced when it is first read, counting towards the call depth.</summary>
    public SExprBase Defer(Func<ISequence> produce, SourcePosition at) => _evaluator.Defer(produce, at);
}
