namespace Lispish;

/// <summary>Runs a special form, which is given as it is written, its head included.</summary>
internal delegate Step FormEvaluation(EvalContext context, List form);

/// <summary>Raises the error for how a special form is written, without evaluating anything.</summary>
internal delegate void FormCheck(EvalContext context, List form);

/// <summary>
/// Raises the error for how a form is written that only running it would otherwise find, for an editor, which does not
/// run it. The scope has the names the program defines. It is not made when the form is run.
/// </summary>
internal delegate void FormStaticCheck(List form, Environment scope);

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
    ByModuleMacro,

    /// <summary>
    /// For a form given by .NET code, which whoever wrote the code that is run may never have heard of: anything bound
    /// to the name, and the language's own code never means the form.
    /// </summary>
    ByProgram
}

/// <summary>
/// How a special form is run in an async function when there is something to wait for. Most are given no way of their
/// own: what their parts say is a value is waited for first, and the form is then run as it is anywhere else.
///
/// It is a name the descriptor gives rather than a delegate it carries, so that the forms are part of the one async
/// method that evaluates them. A method of their own, as a delegate has, is another state machine kept by every process
/// that waits inside the form, await first among them: some 800 bytes more each when it was tried.
/// </summary>
internal enum Waiting
{
    ForValues,
    Await,
    Define,
    If,
    Cond,
    And,
    Or,
    Do,
    Let,
    Try,
    Using,
    CheckOnError,
    Require,
    Dictionary,
    HashSet,
    Reify
}

/// <summary>
/// What a form's evaluation comes to: its value, or an expression to be evaluated in its place. The expression is in
/// tail position if the form was, so a form that carries on with one loops without recursing. An
/// <see cref="EvalContext"/> makes the latter, with <c>Tail</c> and <c>TailBody</c>.
/// </summary>
public readonly struct Step
{
    internal Step(SExprBase expression, Environment? scope) => (Expression, Scope) = (expression, scope);

    internal SExprBase Expression { get; }

    /// <summary>Where to evaluate the expression; null if it is the value.</summary>
    internal Environment? Scope { get; }

    /// <summary>The form comes to this value.</summary>
    public static Step Value(SExprBase value) => new(value, null);
}

/// <summary>
/// What a form may do with the program that runs it: evaluate, carry on with an expression, bind names and work in a
/// scope of its own. A form given by .NET code has no more than that, so that what it relies on can be kept as the
/// evaluator changes; only the language's kernel forms reach further. It is good only while the form is run, or what
/// the form made to be run later.
/// </summary>
public readonly partial struct EvalContext
{
    private readonly Evaluator _evaluator;
    private readonly Environment _scope;

    // Two references and no more: a third has every form given a copy of its context in memory, which is felt.
    internal EvalContext(Evaluator evaluator, Environment scope) => (_evaluator, _scope) = (evaluator, scope);

    // Kernel only: for the descriptors of the kernel forms, which bind in the scope or read what the evaluator keeps.
    // Nothing that could be an extension may use these, which a test holds the source to.
    internal Evaluator KernelEvaluator => _evaluator;

    internal Environment KernelScope => _scope;

    /// <summary>The value of an expression in this scope.</summary>
    internal SExprBase Eval(SExprBase expression) => _evaluator.Eval(expression, _scope);

    /// <summary>Has an expression evaluated in this scope, in place of the form.</summary>
    internal Step Tail(SExprBase expression) => new(expression, _scope);

    /// <summary>Evaluates a body, the last of it in place of the form. An empty one gives nil.</summary>
    internal Step TailBody(List body) => Tail(_evaluator.EvalAllButLast(body, _scope));

    /// <summary>Evaluates a body and gives the value of the last of it. An empty one gives nil.</summary>
    internal SExprBase EvalBody(List body) => Eval(_evaluator.EvalAllButLast(body, _scope));

    /// <summary>A new scope inside this one, which sees its names. What is bound in it is not seen outside.</summary>
    public EvalContext Child() => new(_evaluator, new Environment(_scope));

    /// <summary>
    /// Binds a name in this scope, as define does. For a name that only the form's own parts see, bind it in a
    /// <see cref="Child"/>.
    /// </summary>
    internal void Bind(Symbol name, SExprBase value)
    {
        Evaluator.RequireBindable(name);
        _scope.Define(name.Name, value);
    }

    // Whether a name stands for something where it is written, which for one from a macro's template is the macro's
    // scope: a binding, or a form.
    internal bool Means(Symbol name) =>
        (name.Home ?? _scope).TryLookup(name, out _) || _evaluator.FormOf(name) is not null;

    /// <summary>The error for a form that is not written as it should be. The wrong part, if given, is underlined, and a hint says what to do.</summary>
    internal EvalException Misshapen(
        string message, List form, SExprBase? wrong = null, string? label = null, string? hint = null) =>
        Evaluator.Misshapen(message, form, wrong, label, hint,
            descriptor: form is { IsEmpty: false, First: Symbol head } ? _evaluator.FormOf(head) : null);

    /// <summary>
    /// Raises the error for a form with more or fewer parts than the descriptor says, or with a part's word written
    /// where its value goes.
    /// </summary>
    internal void CheckParts(List form, Evaluator.SpecialForm descriptor) =>
        Evaluator.CheckParts(form, descriptor, _scope);

    /// <summary>A sequence that is produced when it is first read, counting towards the call depth.</summary>
    internal SExprBase Defer(Func<ISequence> produce, SourcePosition at) => _evaluator.Defer(produce, at);
}
