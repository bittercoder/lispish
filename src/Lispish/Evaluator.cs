using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>An error raised while evaluating, carrying the source position of the offending expression.</summary>
public class EvalException(string message, SourcePosition position, Exception? cause = null)
    : Exception(position.IsKnown ? $"{message} ({Where(position)})" : message, cause)
{
    public SourcePosition Position { get; } = position;

    private static string Where(SourcePosition at)
    {
        var place = $"line {at.Line}, column {at.Column}";
        return at.File is { } file ? $"{file}, {place}" : place;
    }

    /// <summary>Whether the message already says which macro made the code that failed.</summary>
    internal bool InExpansion { get; init; }

    /// <summary>What more there is to say than the message does, if anything.</summary>
    public Diagnostic? Details { get; init; }

    /// <summary>
    /// Makes <see cref="Details"/> for an error whose parts take some working out, given where the error is.
    /// </summary>
    internal Func<SourcePosition, Diagnostic>? Explain { get; init; }

    private Diagnostic? _explained;

    /// <summary>The error in parts, for showing. It is made only when asked for.</summary>
    public Diagnostic Diagnostic
    {
        get
        {
            if (_explained is not null) return _explained;
            var diagnostic = Details ?? Explain?.Invoke(Position) ?? new Diagnostic(Detail);
            if (diagnostic.Primary is not { At.IsKnown: true } && Position.IsKnown)
                diagnostic = diagnostic with { Primary = new Label(Position, diagnostic.Primary?.Text) };
            if (_trace is not null) diagnostic = diagnostic with { Calls = _trace.Calls(CallAt.IsKnown ? CallAt : Position) };
            return _explained = diagnostic;
        }
    }

    private CallTrace? _trace;

    /// <summary>For an error shown at an argument, the call that was written in, which the trace need not list.</summary>
    internal SourcePosition CallAt { get; init; }

    /// <summary>
    /// For an error that blames a parameter of a function called from the core library, where there is nothing to show: the
    /// function's scope. It is given a position only once it is out of that.
    /// </summary>
    internal Environment? Within { get; init; }

    internal bool IsWithin(Environment env)
    {
        for (var scope = env; Within is not null && scope is not null; scope = scope.Parent)
            if (scope == Within) return true;
        return false;
    }

    // Called from an exception filter as the error leaves a function, so nothing is done until there is an error. It
    // returns false, to catch nothing.
    internal bool LeavingCall(string? function, SourcePosition at)
    {
        if (!at.IsKnown) return false; // a call inside the core library
        (_trace ??= new CallTrace()).Add(function ?? "a function", at);
        _explained = null;
        return false;
    }

    private EvalException? _rethrown; // what this was thrown again from

    /// <summary>
    /// The same error, to be raised anew. The calls gathered from here on are its own: an error that has been caught can
    /// be thrown or awaited again, maybe by several threads, and the first one's calls have nothing to do with it.
    /// </summary>
    internal EvalException Again(SourcePosition at, bool keepCalls = false)
    {
        var again = At(Position.IsKnown ? Position : at);
        again._trace = keepCalls ? _trace?.Copy() : null;
        again._rethrown = this;
        return again;
    }

    // Called from an exception filter as an error leaves a catch clause. One that throws what was caught straight back
    // carries on where it was, so it keeps the calls made up to there. It returns false, to catch nothing.
    internal bool LeavingCatch(Exception caught)
    {
        if (_rethrown is null || _rethrown != caught) return false;
        _trace = _rethrown._trace?.Copy();
        _explained = null;
        return false;
    }

    /// <summary>The message without the position suffix.</summary>
    public string Detail { get; } = message;

    /// <summary>For a built-in's error about an argument, until the call it was in has been found.</summary>
    internal Blame? Blame { get; init; }

    /// <summary>An error about one of a built-in's arguments, for whatever called it to place.</summary>
    internal static EvalException Blaming(string message, Blame blame) => new(message, default) { Blame = blame };

    /// <summary>The same error, about another of the arguments.</summary>
    internal EvalException Reblame(int argument) =>
        new(Detail, default, InnerException) { Blame = Blame! with { Argument = argument }, _trace = _trace };

    /// <summary>The same error, saying which macro made the code that failed.</summary>
    internal EvalException InExpansionOf(string macro)
    {
        var suffix = $" (in expansion of {macro})";
        return new(Detail + suffix, Position, InnerException)
        {
            InExpansion = true,
            Blame = Blame,
            CallAt = CallAt,
            Within = Within,
            _trace = _trace,
            Details = Details is null ? null : Details with { Title = Details.Title + suffix },
            Explain = Explain is not { } explain ? null : at => explain(at) is var made
                ? made with { Title = made.Title + suffix }
                : made
        };
    }

    /// <summary>The same error, at a position. What caused it, if .NET threw something, is kept.</summary>
    internal EvalException At(SourcePosition at) => 
        new(Detail, at, InnerException)
        {
            InExpansion = InExpansion, Details = Details, Explain = Explain, Blame = Blame, CallAt = CallAt,
            Within = Within, _trace = _trace
        };

    /// <summary>The same error, placed at a position, to say more when it is shown.</summary>
    internal EvalException Explaining(SourcePosition at, Func<SourcePosition, Diagnostic> explain) =>
        new(Detail, at, InnerException) { Explain = explain, _trace = _trace };

    /// <summary>The same error, placed at a position and saying more.</summary>
    internal EvalException Placed(SourcePosition at, Diagnostic details) =>
        new(Detail, at, InnerException) { Details = details, _trace = _trace };
}

/// <summary>A function implemented in C#. It receives its already-evaluated arguments.</summary>
public sealed record BuiltinFunction(string Name, Func<IReadOnlyList<SExprBase>, SourcePosition, SExprBase> Body) : AtomBase
{
    /// <summary>
    /// What the function does when given exactly two arguments, if that is worth a route of its own: it saves
    /// allocating an argument array. It must give the same result as <see cref="Body"/> would.
    /// </summary>
    public Func<SExprBase, SExprBase, SExprBase>? Binary { get; init; }

    /// <summary>The parameters as written in a call, such as <c>f coll &amp; colls</c>; null if not given.</summary>
    public string? Signature { get; init; }

    /// <summary>What the function does, whose first line says it in brief; null if not written.</summary>
    public string? Doc { get; init; }

    /// <summary>For a .NET generic method, the function that calls it with these type arguments.</summary>
    internal Func<Type[], BuiltinFunction>? Specialise { get; init; }

    /// <summary>Whether it is a .NET member, which a cast written as an argument tells the argument's type.</summary>
    internal bool TakesTypes { get; init; }

    /// <summary>For an async function, which is called like a built-in, what it runs.</summary>
    internal ClosureValue? Async { get; init; }

    /// <summary>For an async function, how it is started, given the call that was written.</summary>
    internal Func<IReadOnlyList<SExprBase>, SourcePosition, List?, SExprBase>? Start { get; init; }

    public override string ToSyntax() => Async is null ? $"#<builtin {Name}>" : Async.ToSyntax();
}

/// <summary>A user-defined function: its parameters, body, and the environment it was created in.</summary>
public sealed record ClosureValue(
    string? Name, ImmutableArray<string> Parameters, ImmutableArray<SExprBase> Body, Environment Environment) : AtomBase
{
    /// <summary>The leading string of its body, which says what it does; null if it has none.</summary>
    public string? Doc { get; init; }

    /// <summary>Whether the last parameter takes any remaining arguments, as a list.</summary>
    public bool IsVariadic { get; init; }

    /// <summary>How many parameters after the required ones are <c>&amp;optional</c>.</summary>
    public int OptionalCount { get; init; }

    /// <summary>How many parameters, the last ones, are <c>&amp;key</c>.</summary>
    public int KeyCount { get; init; }

    /// <summary>The default expression of each parameter that has one, in step with <see cref="Parameters"/>.</summary>
    public ImmutableArray<SExprBase?> Defaults { get; init; } = [];

    /// <summary>How many arguments must be given.</summary>
    public int Required => Parameters.Length - OptionalCount - KeyCount - (IsVariadic ? 1 : 0);

    /// <summary>Whether any number of arguments beyond the optional ones is accepted.</summary>
    public bool TakesMore => IsVariadic || KeyCount > 0;

    /// <summary>The parameters as they were written, with their markers and defaults.</summary>
    public IEnumerable<string> Written()
    {
        for (var i = 0; i < Parameters.Length; i++)
        {
            if (i == Required && OptionalCount > 0) yield return "&optional";
            if (i == Required + OptionalCount && IsVariadic) yield return "&";
            if (i == Required + OptionalCount && KeyCount > 0) yield return "&key";
            var fallback = Defaults.IsDefaultOrEmpty ? null : Defaults[i];
            yield return fallback is null ? Parameters[i] : $"({Parameters[i]} {fallback.ToSyntax()})";
        }
    }

    /// <summary>Whether it was written as a <c>lambda</c> expression, rather than defined by name.</summary>
    internal bool IsLambda { get; init; }

    /// <summary>Where its name and parameters, or those of a lambda, were written.</summary>
    internal SourcePosition DefinedAt { get; init; }

    public override string ToSyntax() => Name is null ? "#<function>" : $"#<function {Name}>";
}

/// <summary>
/// A deliberately small evaluator: atoms evaluate to themselves, symbols are looked up in the environment, the special
/// forms <c>quote</c>, <c>quasiquote</c>, <c>define</c>, <c>defmacro</c>, <c>defrecord</c>, <c>defgeneric</c>,
/// <c>defmethod</c>, <c>defprotocol</c>, <c>extend</c>, <c>if</c>, <c>lambda</c> and
/// <c>lazy-seq</c>, <c>async-lambda</c>, <c>do</c>, <c>let</c>, <c>cond</c>, <c>and</c>, <c>or</c>, <c>new</c>, <c>cast</c>, <c>as</c>, <c>using</c>, <c>try</c>, <c>throw</c>, <c>set!</c>, <c>add!</c>, <c>remove!</c>, <c>import</c>, <c>reflect</c>, <c>namespaces</c>, <c>types</c> and <c>names</c> are handled here, and any other list is a function
/// call. A qualified symbol such as <c>System.Math:PI</c> is a static member of a .NET type, and a name such
/// as <c>.Length</c> that has no definition is an instance member of its first argument, or an extension method. Calls in tail position don't nest, so a function can loop by calling itself indefinitely.
/// </summary>
public sealed partial class Evaluator
{
    private readonly Environment _global = new();
    [ThreadStatic] private static int _depth; // calls nest on a thread, and .NET may call from any

    // How many evaluations nested since a function was last entered are of a macro's expansion. Recursion starts this
    // again at every call, so when it is large it is the expanding that does not end.
    [ThreadStatic] private static int _nestedExpansions;
    private const int RunawayExpansions = 100;
    private ProtocolValue _sequenceProtocol = null!;

    /// <summary>
    /// How deeply function calls may nest before evaluation fails with an error instead of overflowing the stack.
    /// Tail calls don't nest, so they are not limited by this.
    /// </summary>
    public int MaxCallDepth { get; init; } = 10_000;

    // Set while a debugger is attached. Costs a check of this at each call when it is not.
    internal Debugger? Debugger { get; set; }

    internal SExprBase EvalInScope(SExprBase code, Environment env) => EvalIn(code, env);

    private long _steps;
    private long _stepLimit = long.MaxValue;

    /// <summary>
    /// Limits the steps that code may take from now on, counted as the evaluations of a call. Code that takes more fails
    /// with <see cref="StepLimitExceeded"/>, which it cannot catch. Null takes the limit away. It is how code that may
    /// never end, such as an example that is run as it is typed, is ended without ending what it runs in.
    /// </summary>
    public void LimitSteps(long? steps) => _stepLimit = steps is { } n ? _steps + n : long.MaxValue;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Step()
    {
        if (++_steps > _stepLimit) Exceeded();
    }

    // The limit is taken away as it is passed, so that what cleans up after the code is not stopped as well.
    private void Exceeded()
    {
        _stepLimit = long.MaxValue;
        throw new StepLimitExceeded();
    }

    public Evaluator() : this(Core.Definitions)
    {
    }

    /// <summary>An evaluator that starts with the given definitions in place of the language's own.</summary>
    internal Evaluator(IReadOnlyList<SExprBase> core)
    {
        DefineBuiltin("awaits?", EvalAwaits, signature: "x",
            doc: "Says whether code has an await in it once its macros are expanded. A macro uses it to choose what to expand to.");
        DefineBuiltin("+", args => Fold(args, "+", 0, Add), Add, "& numbers",
            "Adds numbers, giving 0 for none. An integer that overflows becomes a big integer, and the broadest kind of number given decides the kind of the result.");
        DefineBuiltin("*", args => Fold(args, "*", 1, Multiply), Multiply, "& numbers",
            "Multiplies numbers, giving 1 for none. An integer that overflows becomes a big integer, and the broadest kind of number given decides the kind of the result.");
        DefineBuiltin("-", args => FoldWithInverse(args, "-", Subtract, Negate), Subtract, "x & more",
            "Subtracts each of more from x, in order. With one argument, gives its negation.");
        DefineBuiltin("/", args => FoldWithInverse(args, "/", Divide, x => Divide(new IntValue(1), x)), Divide, "x & more",
            "Divides x by each of more, in order. Integers give an exact ratio. With one argument, gives its reciprocal.");

        // Explicit conversions, e.g. (double 1/3) or (decimal 1/4).
        DefineBuiltin("double", args => Convert(args, "double", x => new DoubleValue(ToDouble(x))), signature: "x",
            doc: "Converts a number to a double.");
        DefineBuiltin("float", args => Convert(args, "float", x => new FloatValue(ToFloat(x))), signature: "x",
            doc: "Converts a number to a float.");
        DefineBuiltin("decimal", args => Convert(args, "decimal", x => new DecimalValue(ToDecimal(x))), signature: "x",
            doc: "Converts a number to a decimal.");
        DefineBuiltin("int", args => Convert(args, "int", x => Numbers.Integer(Truncate(x))), signature: "x",
            doc: "Converts a number to an integer, dropping any fraction.");
        DefineBuiltin("byte", args => Convert(args, "byte", x =>
        {
            var n = Truncate(x);
            return n >= 0 && n <= 255 ? new ByteValue((byte)n) : throw new EvalException($"byte: {n} is out of range (0-255)", default);
        }), signature: "x", doc: "Converts a number to a byte, dropping any fraction. It fails outside 0 to 255.");

        DefineComparisons();
        DefineListFunctions();
        DefineProtocols();
        DefineReflection();
        DefineNamespaces();
        DefineNames();
        DefineGensym();
        DefineUnionValue();
        DefineRecordFields();
        DefineForgetRecord();
        DefineUnionMissing();
        DefineProcesses();
        DefineInstanceOf();
        DefineSymbol();
        DefineFormatting();
        DefineArguments([]);
        DefineFiles();
        DefinePackages();
        _loadingCore = true;
        foreach (var definition in core) Eval(definition);
        _loadingCore = false;
        _global.MarkCore();
        _coreMacros = [.. _global.Bindings().Select(b => b.Value).OfType<MacroValue>()];
    }

    // The signature is the parameters as written in a call, without the name: "f coll & colls". The doc says what it does.
    private void DefineBuiltin(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body,
        Func<SExprBase, SExprBase, SExprBase>? binary = null, string? signature = null, string? doc = null) =>
        _global.Define(name, new BuiltinFunction(name, (args, _) => body(args))
            { Binary = binary, Signature = signature, Doc = doc });

    /// <summary>Evaluates in the global environment, where <c>define</c> creates its bindings.</summary>
    public SExprBase Eval(SExprBase expr) => EvalIn(expr, _replScope ?? _global);

    // The evaluator being run is known to .NET code that calls back into it, which is why Current is set.
    private SExprBase EvalIn(SExprBase expr, Environment env)
    {
        ThrowIfDisposed();
        var outer = Current;
        Current = this;
        try
        {
            return EvalOrWait(expr, env);
        }
        finally
        {
            Current = outer;
        }
    }

    // An expression in tail position (an if branch, or the last expression of a function body) is evaluated by going
    // round the loop again with a new expression and environment, instead of recursing. So tail calls use no stack.
    private SExprBase Eval(SExprBase expr, Environment env)
    {
        // The function this evaluation has entered, if any, and so whether it counts towards the depth, and where it
        // was called from.
        ClosureValue? entered = null;
        SourcePosition enteredAt = default;
        SourcePosition enteredFrom = default; // the last call written in the program that entered a function

        Debugger? debugged = null; // the debugger that was told of this function's entry, so that it is told of its exit

        var expansions = 0; // since a function was last called
        int? expandingOutside = null; // what _nestedExpansions was, if this evaluation has changed it

        // The macro whose expansion is being evaluated, if any. Code a template made is placed at the macro's call.
        (string Name, SourcePosition At)? expanded = null;

        // The last call made that has a place in the program, for an error in code that has none, as in lib/core.
        SourcePosition calledAt = default;

        // Set once a user's rest method has been entered. Its result is this evaluation's result, however many tail
        // calls follow, so it can be checked on the way out without nesting.
        SourcePosition? restMethod = null;
        SExprBase Result(SExprBase result) => restMethod is { } method ? CheckRest(result, method) : result;

        try
        {
            while (true)
            {
                switch (expr)
                {
                    case Symbol { Package: not null } s:
                        if (MayBeChain(s) && DotChain(s, env) is { } qualified) return Result(EvalChain(qualified, s.Position, env));
                        return Result(DotNet.ReadStatic(ExpandAliases(s, s.Home ?? env)));
                    case Symbol s:
                        if ((s.Home ?? env).TryLookup(s, out var value)) return Result(value);
                        if (MayBeChain(s) && DotChain(s, env) is { } chain) return Result(EvalChain(chain, s.Position, env));
                        return DotNet.IsMemberName(s.Name)
                            ? Result(DotNet.InstanceMember(
                                ExpandTypeArguments(s.Name, s.Home ?? env), (s.Home ?? env).Imports()))
                            : Result(Specialise(s, s.Home ?? env));
                    case VectorValue or MapValue or SetValue:
                        return Result(EvalLiteral(expr, env));
                    case not List or List { IsEmpty: true }:
                        // numbers, strings, characters, keywords, nil, booleans and () evaluate to themselves
                        return Result(expr);
                }

                Step();
                var list = (List)expr;
                Debugger?.Evaluating(list, env);
                var head = list.First;
                if (head is Symbol { Package: null } special)
                {
                    switch (special.Name)
                    {
                        case "quote": return Result(EvalQuote(list));
                        case "quasiquote": return Result(EvalQuasiquote(list, env));
                        case "unquote":
                            throw new EvalException("unquote (,) can only be used inside a quasiquote (`)", list.Position);
                        case "unquote-splicing":
                            throw new EvalException(
                                "unquote-splicing (,@) can only be used inside a quasiquote (`)", list.Position);
                        case "define": return Result(EvalDefine(list, env));
                        case "defrecord": return Result(EvalDefrecord(list, env));
                        case "defexception": return Result(Reading(list, env, EvalDefexception));
                        case "defclass" when !IsRedefined(special, env): return Result(Reading(list, env, EvalDefclass));
                        case "definterface": return Result(Reading(list, env, EvalDefinterface));
                        case "reify": return Result(Reading(list, env, EvalReify));
                        case "base": return Result(EvalBase(list, env));
                        case "raise-event": return Result(EvalRaiseEvent(list, env));
                        case "defgeneric": return Result(Reading(list, env, EvalDefgeneric));
                        case "defmethod" when !IsRedefined(special, env): return Result(Reading(list, env, EvalDefmethod));
                        case "defprotocol": return Result(Reading(list, env, EvalDefprotocol));
                        case "extend": return Result(Reading(list, env, EvalExtend));
                        case "defmacro": return Result(EvalDefmacro(list, env));
                        case "macroexpand-1":
                        case "macroexpand":
                        case "macroexpand-all":
                            return Result(EvalMacroexpand(list, env, special.Name));
                        case "lambda": return Result(EvalLambda(list, env));
                        case "async-lambda": return Result(EvalAsyncLambda(list, env));
                        case "await": throw AwaitOutsideAsync(list);
                        case "reflect": return Result(EvalReflect(list, env));
                        case "namespaces": return Result(EvalNamespaces(list, env));
                        case "types": return Result(EvalTypes(list, env));
                        case "names": return Result(EvalNames(list, env));
                        case "modules": return Result(EvalModules(list));
                        case "new": return Result(EvalNew(list, env));
                        case "mutable-dict" when !IsRedefined(special, env): return Result(EvalDict(list, env));
                        case "mutable-set" when !IsRedefined(special, env): return Result(EvalHashSet(list, env));
                        case "set!": return Result(EvalSet(list, env));
                        case "add!": return Result(EvalEvent(list, env, add: true));
                        case "remove!": return Result(EvalEvent(list, env, add: false));
                        case "try": return Result(EvalTry(list, env));
                        case "throw": return Result(EvalThrow(list, env));
                        case "raise-error": return Result(EvalRaiseError(list, env));
                        case "check-on-error": return Result(EvalCheckOnError(list, env));
                        case "using": return Result(EvalUsing(list, env));
                        case "import": return Result(EvalImport(list, env));
                        case "require": return Result(EvalRequire(list, env));
                        case "module":
                            throw new EvalException("module must be the first form of a file", list.Position);
                        case "needs":
                            throw new EvalException("needs must be the first form of a file of the core library", list.Position);
                        case "cast":
                        case "as":
                            var typed = EvalCast(list, env);
                            return Result(typed.Value is null ? NilValue.Instance : DotNet.ToLispish(typed.Value));
                        case "typeof": return Result(EvalTypeof(list, env));
                        case "defunion-types": return Result(EvalDefunionTypes(list, env));
                        case "lazy-seq": return Result(EvalLazySeq(list, env));
                        case "if":
                            expr = SelectBranch(list, env);
                            continue;
                        case "cond" when !IsRedefined(special, env):
                            expr = SelectClause(list, env);
                            continue;
                        case "and":
                        case "or":
                            var (deciding, decided) = EvalAndOr(list, env, stopWhen: special.Name == "or");
                            if (decided) return Result(deciding);
                            expr = deciding;
                            continue;
                        case "do":
                            expr = EvalAllButLast(list.Rest, env);
                            continue;
                        case "let" when !IsRedefined(special, env):
                            (expr, env) = EnterLet(list, env);
                            continue;
                    }
                }

                if (list.Position.IsKnown) calledAt = list.Position;

                if (head is Symbol dotted && MayBeChain(dotted)
                    && DotChain(dotted, env) is { Links.Length: > 0 } called)
                    return Result(EvalChainCall(called, list, env));

                var callee = Eval(head, env);
                if (callee is MacroValue macro)
                {
                    if (expansions == 0)
                    {
                        expandingOutside ??= _nestedExpansions;
                        _nestedExpansions++;
                    }

                    // An expansion takes the place of the call, so it is in tail position if the call was. Counting them
                    // catches a macro that never stops expanding, whether it does so in tail position or by nesting.
                    if (++expansions > MaxExpansions || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
                    {
                        // Out of stack inside calls, it is more likely that they are what has used it, unless expansions
                        // have nested a long way since the last one.
                        if (expansions <= MaxExpansions && _depth > 0 && _nestedExpansions <= RunawayExpansions)
                            throw StackFull(list.Position);
                        throw new EvalException($"Macro expansion of {macro.Name} does not end", list.Position);
                    }

                    expr = Expand(macro, list, env);
                    expanded ??= (macro.Name, list.Position);
                    continue;
                }

                if (!IsFunction(callee))
                    throw NotAFunction(list, callee);

                // Two arguments to a built-in that has a route for them need no argument array.
                if (list.Count == 3 && callee is BuiltinFunction { Binary: { } binary })
                {
                    var left = Eval(list[1], env);
                    var right = Eval(list[2], env);
                    return Result(CallBinary(binary, left, right, list));
                }

                var args = new SExprBase[list.Count - 1];
                if (callee is BuiltinFunction { TakesTypes: true })
                {
                    EvalMemberArguments(list, args, env);
                }
                else
                {
                    var count = 0;
                    foreach (var argument in list.Rest) args[count++] = Eval(argument, env);
                }

                // apply is replaced by the call it describes. Its arguments are then not the ones written.
                var call = list;
                while ((object)callee == _apply)
                {
                    try
                    {
                        (callee, args) = Spread(args);
                        call = null;
                    }
                    catch (EvalException error) when (!error.Position.IsKnown)
                    {
                        throw PlaceIn(error, call, list.Position);
                    }
                }

                // A generic function is replaced by the method it chooses, which is then called like any function.
                if (callee is GenericFunction generic)
                {
                    var method = generic.Dispatch(args, list.Position, call);
                    if (IsUserRestMethod(generic, method)) restMethod = method.Position;
                    callee = method.Body;
                }

                if (callee is BuiltinFunction builtin) return Result(CallBuiltin(builtin, args, list.Position, call));

                var closure = (ClosureValue)callee;
                expansions = 0;
                env = Bind(closure, args, list.Position, call);
                if (list.Position.IsKnown) enteredFrom = list.Position;

                // A tail call replaces the function being evaluated, so only the first call adds to the depth.
                if (entered is null)
                {
                    EnterCall(list.Position);
                    (entered, enteredAt) = (closure, list.Position);
                    if (Debugger is { } debugger)
                    {
                        debugger.Enter(closure);
                        debugged = debugger;
                    }
                }
                else debugged?.Replace(closure);

                expandingOutside ??= _nestedExpansions;
                _nestedExpansions = 0;

                // Only now, as a call that fails to be made is part of the expansion it is written in.
                expanded = null;

                for (var i = 0; i < closure.Body.Length - 1; i++) Eval(closure.Body[i], env);
                expr = closure.Body[^1];
            }
        }
        // This one is first, to add to the error before any of those below copies it.
        catch (EvalException e) when (entered is not null && e.LeavingCall(entered.Name, enteredAt))
        {
            throw; // not reached
        }
        catch (EvalException e) when (expanded is { } m && e.Position == m.At && !e.InExpansion)
        {
            throw e.InExpansionOf(m.Name);
        }
        // A function that core tail called has no caller of its own to place a blame on it, so the call that led there
        // is used, as nothing further out may be able to.
        catch (EvalException e) when (!e.Position.IsKnown && enteredFrom.IsKnown && e.IsWithin(env))
        {
            throw e.At(enteredFrom);
        }
        catch (EvalException e) when (!e.Position.IsKnown && calledAt.IsKnown && !e.IsWithin(env))
        {
            throw e.At(calledAt);
        }
        finally
        {
            if (entered is not null) _depth--;
            debugged?.Leave();
            if (expandingOutside is { } nested) _nestedExpansions = nested;
        }
    }

    // The arguments of a .NET member, in which a cast also says which type the member is given. It is apart from Eval so
    // that the try costs other calls nothing.
    private void EvalMemberArguments(List call, SExprBase[] args, Environment env)
    {
        var count = 0;
        try
        {
            foreach (var argument in call.Rest) args[count++] = EvalArgument(argument, env);
        }
        // count has passed the argument that failed, so with more than one, the first has been evaluated.
        catch (EvalException e) when (count > 1 && IsUnboundMethodArgument(call, count, env))
        {
            throw WithTargetType(e, call, count, args[0], env);
        }
    }

    // The stack check covers a host thread too small for the depth limit to be reached, as a browser's is.
    private void EnterCall(SourcePosition at)
    {
        if (_depth >= MaxCallDepth) throw new EvalException($"Call depth exceeded {MaxCallDepth}", at);
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw StackFull(at);
        _depth++;
    }

    private static EvalException StackFull(SourcePosition at) => new(
        $"The stack is full after {_depth} nested calls. Recursion that is not a tail call nests; " +
        "a tail call can go on for ever", at);

    private static bool IsFunction(SExprBase value) => value is BuiltinFunction or ClosureValue or GenericFunction;

    // Places an error that a call raised. One that blames an argument goes where that argument was written, if the call
    // is there to say, and it was written rather than made by a macro; otherwise it goes on the call.
    internal static EvalException PlaceIn(EvalException error, List? call, SourcePosition at) =>
        PlaceOn(error, error.Blame is { } blame && call is not null && blame.Argument + 1 < call.Count
            ? call[blame.Argument + 1]
            : null, at);

    private static EvalException PlaceOn(EvalException error, SExprBase? written, SourcePosition at)
    {
        if (error.Blame is not { } blame) return error.At(at);

        var mapped = written is { Position.IsKnown: true } && written.Position != at;
        return error.Placed(mapped ? written!.Position : at, blame.Explain(mapped));
    }

    private static SExprBase CallBuiltin(
        BuiltinFunction builtin, SExprBase[] args, SourcePosition at, List? call = null)
    {
        try
        {
            return builtin.Start is { } start ? start(args, at, call) : builtin.Body(args, at);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw PlaceIn(e, call, at); // builtins don't know where they were called from
        }
        catch (DivideByZeroException e)
        {
            throw DividedByZero(e, args, call, at);
        }
        catch (OverflowException e)
        {
            throw new EvalException("Numeric overflow", at, e);
        }
    }

    private static SExprBase CallBinary(
        Func<SExprBase, SExprBase, SExprBase> binary, SExprBase left, SExprBase right, List call)
    {
        var at = call.Position;
        try
        {
            return binary(left, right);
        }
        catch (EvalException e) when (!e.Position.IsKnown)
        {
            throw PlaceIn(e, call, at);
        }
        catch (DivideByZeroException e)
        {
            throw DividedByZero(e, [left, right], call, at);
        }
        catch (OverflowException e)
        {
            throw new EvalException("Numeric overflow", at, e);
        }
    }

    private static SExprBase EvalQuote(List list) => list.Count == 2
        ? list[1]
        : throw new EvalException("quote takes exactly one argument", list.Position);

    // (lambda (param...) body...) creates a closure over the current environment.
    private static SExprBase EvalLambda(List list, Environment env)
    {
        if (list.Count < 3 || list[1] is not List parameters)
        {
            var form = ((Symbol)list.First).Name;
            throw BadForm($"{form} expects ({form} (parameter...) body...)", list, env);
        }

        var closure = MakeClosure(null, parameters, list.Rest.Rest, env, list.Position);
        return closure with { IsLambda = true, DefinedAt = parameters.Position };
    }

    private static ClosureValue MakeClosure(
        string? name, List parameters, List body, Environment env, SourcePosition at)
    {
        if (body.IsEmpty) throw new EvalException("A function needs at least one body expression", at);
        var doc = TakeDoc(ref body);

        var names = ImmutableArray.CreateBuilder<string>(parameters.Count);
        var defaults = ImmutableArray.CreateBuilder<SExprBase?>(parameters.Count);
        var (optional, keys, rest) = (0, 0, false);
        var section = Section.Required;
        var index = -1;
        foreach (var parameter in parameters)
        {
            index++;
            if (IsMarker(parameter) && parameter is Symbol marker)
            {
                if (IsRestMarker(parameter))
                {
                    if (section == Section.Key) throw new EvalException("& and &key cannot be combined", marker.Position);
                    if (rest || index != parameters.Count - 2) throw BadRestMarker(parameter.Position);
                    (rest, section) = (true, Section.Rest);
                    continue;
                }

                var next = index + 1 < parameters.Count ? parameters[index + 1] : null;
                section = marker.Name switch
                {
                    "&optional" when section == Section.Optional => throw new EvalException("Duplicate &optional", marker.Position),
                    "&optional" when section != Section.Required => throw new EvalException("&optional must come before & and &key", marker.Position),
                    "&optional" => Section.Optional,
                    "&key" when section == Section.Key => throw new EvalException("Duplicate &key", marker.Position),
                    "&key" => Section.Key,
                    _ => throw new EvalException($"Unknown parameter marker: {marker.Name}", marker.Position)
                };
                if (next is null || IsMarker(next))
                    throw new EvalException($"{marker.Name} must be followed by a parameter", marker.Position);
                continue;
            }

            SExprBase? fallback = null;
            var written = parameter;
            if (section is Section.Optional or Section.Key && parameter is List pair)
            {
                if (pair.Count != 2) throw new EvalException("A parameter with a default must be (name default)", pair.Position);
                (written, fallback) = (pair[0], pair[1]);
            }

            if (written is not Symbol { Package: null } symbol)
                throw new EvalException($"Parameters must be symbols, got {parameter.ToSyntax()}", parameter.Position);
            if (names.Contains(symbol.Name))
                throw DuplicateParameter($"Duplicate parameter: {symbol.Name}", symbol, parameters);
            RequireBindable(symbol);
            names.Add(symbol.Name);
            defaults.Add(fallback);
            if (section == Section.Optional) optional++;
            else if (section == Section.Key) keys++;
        }

        return new ClosureValue(name, names.DrainToImmutable(), [..body], env)
        {
            IsVariadic = rest, OptionalCount = optional, KeyCount = keys, Defaults = defaults.DrainToImmutable(), Doc = doc
        };
    }

    /// <summary>
    /// A string at the start of a body is its doc if more follows it, as in Clojure; a body of the string alone
    /// returns it. The body is left without the doc.
    /// </summary>
    internal static string? TakeDoc(ref List body)
    {
        if (body.Count < 2 || body.First is not StringValue doc) return null;
        body = body.Rest;
        return doc.Value;
    }

    private enum Section { Required, Optional, Key, Rest }

    // (a & more): "&" says that the parameter after it takes any remaining arguments.
    private static bool IsRestMarker(SExprBase parameter) => parameter is Symbol { Package: null, Name: "&" or "&body" };

    // Any word that starts with "&" is a marker, so that a mistaken one is not taken for a parameter name.
    private static bool IsMarker(SExprBase parameter) => parameter is Symbol { Package: null, Name: ['&', ..] };

    private static EvalException UnknownMarker(Symbol marker) =>
        new($"Unknown parameter marker: {marker.Name}", marker.Position);

    private static EvalException BadRestMarker(SourcePosition at) =>
        new("& must be followed by exactly one parameter name", at);

    // A new scope, inside the one the function was created in, with the parameters bound to the arguments.
    private Environment Bind(ClosureValue closure, SExprBase[] args, SourcePosition at, List? call = null)
    {
        var required = closure.Required;
        var positional = required + closure.OptionalCount;
        if (args.Length < required || (!closure.TakesMore && args.Length > positional))
            throw WrongArity(closure, args.Length, at);

        var scope = new Environment(closure.Environment)
        {
            Frame = closure.IsLambda ? Frame.Lambda : Frame.Call, Closure = closure, Call = call, CalledAt = at
        };
        for (var i = 0; i < required; i++) scope.Bind(closure.Parameters[i], args[i]);
        for (var i = required; i < positional; i++)
            scope.Bind(closure.Parameters[i], i < args.Length ? args[i] : DefaultOf(closure, i, scope));
        if (closure.IsVariadic)
            scope.Bind(closure.Parameters[^1], new List(args.Length > positional ? args[positional..] : []));
        if (closure.KeyCount > 0) BindKeys(closure, args.Length > positional ? args[positional..] : [], scope, at);
        return scope;
    }

    private SExprBase DefaultOf(ClosureValue closure, int index, Environment scope) =>
        closure.Defaults[index] is { } expression ? Eval(expression, scope) : NilValue.Instance;

    // The arguments after the positional ones are :name value pairs.
    private void BindKeys(ClosureValue closure, SExprBase[] pairs, Environment scope, SourcePosition at)
    {
        var name = closure.Name ?? "the function";
        var first = closure.Parameters.Length - closure.KeyCount;
        var known = closure.Parameters[first..];
        if (pairs.Length % 2 != 0)
            throw new EvalException($"{name}: keyword arguments must come in :name value pairs", at);

        var given = new Dictionary<string, SExprBase>();
        for (var i = 0; i < pairs.Length; i += 2)
        {
            if (pairs[i] is not KeywordValue keyword)
                throw new EvalException($"{name}: expected a keyword, got {pairs[i].ToSyntax()}", at);
            if (!known.Contains(keyword.Name))
                throw new EvalException(
                    $"{name}: unknown keyword {keyword.ToSyntax()}; it takes {string.Join(", ", known.Select(k => ":" + k))}", at);
            if (!given.TryAdd(keyword.Name, pairs[i + 1]))
                throw new EvalException($"{name}: keyword {keyword.ToSyntax()} given twice", at);
        }

        for (var i = first; i < closure.Parameters.Length; i++)
            scope.Bind(closure.Parameters[i],
                given.TryGetValue(closure.Parameters[i], out var value) ? value : DefaultOf(closure, i, scope));
    }

    // (if test then [else]) evaluates the test and returns the branch to take. A missing else gives nil.
    private SExprBase SelectBranch(List list, Environment env)
    {
        CheckIf(list, env);
        return Branch(list, Eval(list[1], env));
    }

    private static void CheckIf(List list, Environment env)
    {
        // The names of the parts, where the parts should be, are reported even if there are few enough of them.
        if (list.Count is not (3 or 4) || IsPartName(list[2], env) || list.Count == 4 && IsPartName(list[3], env))
            throw BadIf(list, env);
    }

    private static SExprBase Branch(List list, SExprBase test)
    {
        if (IsTruthy(test)) return list[2];
        return list.Count == 4 ? list[3] : NilValue.Instance;
    }

    // (cond test result...) evaluates the tests in turn and returns the result paired with the first true one, to be
    // evaluated in tail position. If none is true the answer is nil.
    private SExprBase SelectClause(List form, Environment env)
    {
        CheckCond(form, env);
        for (var clause = form.Rest; !clause.IsEmpty; clause = clause.Rest.Rest)
            if (IsTruthy(Eval(clause.First, env))) return clause.Rest.First;
        return NilValue.Instance;
    }

    private static void CheckCond(List form, Environment env)
    {
        if (form.Count % 2 == 0) throw BadCond(form, env);
    }

    // (and expr...) and (or expr...) stop at the first value that decides the answer, which is false for "and" and
    // true for "or", and return it. If none before the last does, the last expression is returned unevaluated, to be
    // evaluated in tail position.
    private (SExprBase Result, bool Decided) EvalAndOr(List form, Environment env, bool stopWhen)
    {
        var rest = form.Rest;
        if (rest.IsEmpty) return (stopWhen ? NilValue.Instance : Boolean(true), true);

        for (; !rest.Rest.IsEmpty; rest = rest.Rest)
        {
            var value = Eval(rest.First, env);
            if (IsTruthy(value) == stopWhen) return (value, true);
        }

        return (rest.First, false);
    }

    // (let (name value...) body...) binds the names one after another, then evaluates the body. All but the last body
    // expression are evaluated here; the last is returned, with its scope, to be evaluated in tail position.
    private (SExprBase Last, Environment Scope) EnterLet(List form, Environment env)
    {
        var bindings = LetBindings(form, env);
        var scope = env;
        for (var rest = bindings; !rest.IsEmpty; rest = rest.Rest.Rest)
        {
            var name = LetName(rest);
            // Each name has a scope of its own, so that a function made earlier doesn't see a later binding. The
            // value is evaluated inside it, so that a function can call itself.
            scope = new Environment(scope);
            scope.Bind(name.Name, Named(Eval(rest.Rest.First, scope), name.Name));
        }

        if (bindings.IsEmpty) scope = new Environment(env); // the body's definitions stay inside the let
        return (EvalAllButLast(form.Rest.Rest, scope), scope);
    }

    private static List LetBindings(List form, Environment env) => form.Count >= 2 && form[1] is List bindings
        ? bindings
        : throw BadForm("let expects (let (name value...) body...)", form, env);

    // The name at the front of what is left of a let's bindings, which has a value after it.
    private static Symbol LetName(List rest)
    {
        if (rest.First is not Symbol { Package: null } name)
            throw new EvalException($"let: expected a name to bind, got {rest.First.ToSyntax()}", rest.First.Position);
        if (rest.Rest.IsEmpty) throw new EvalException($"let: {name.Name} has no value", name.Position);

        RequireBindable(name);
        return name;
    }

    // Evaluates all but the last of a body, and returns the last, to be evaluated in tail position. An empty body
    // gives nil.
    private SExprBase EvalAllButLast(List body, Environment env)
    {
        if (body.IsEmpty) return NilValue.Instance;
        for (; !body.Rest.IsEmpty; body = body.Rest) Eval(body.First, env);
        return body.First;
    }

    // A function bound to a name is shown by that name.
    private SExprBase Named(SExprBase value, string name) => value switch
    {
        ClosureValue { Name: null } anonymous => anonymous with { Name = name },
        BuiltinFunction { Async: { Name: null } anonymous } => AsyncFunction(anonymous with { Name = name }),
        _ => value
    };

    /// <summary>Only <c>nil</c> and <c>false</c> are false; everything else, including 0 and "", is true.</summary>
    public static bool IsTruthy(SExprBase value) => value is not (NilValue or BooleanValue { Value: false });

    // (define name expr) and (define (name param...) body...) bind name in the current scope and return the symbol,
    // so the REPL echoes the name. The second form is shorthand for (define name (lambda (param...) body...)).
    private SExprBase EvalDefine(List list, Environment env)
    {
        if (list.Count >= 2 && list[1] is List { IsEmpty: false } signature)
        {
            if (signature.First is not Symbol { Package: null } functionName)
                throw new EvalException($"define: expected a function name, got {signature.First.ToSyntax()}", signature.First.Position);
            RequireBindable(functionName);
            env.Define(functionName.Name,
                MakeClosure(functionName.Name, signature.Rest, list.Rest.Rest, env, list.Position)
                    with { DefinedAt = signature.Position });
            return functionName;
        }

        if (list.Count != 3)
            throw BadForm("define expects (define name expression) or (define (name parameter...) body...)", list, env);
        if (list[1] is not Symbol { Package: null } name)
            throw new EvalException($"define: expected a symbol to define, got {list[1].ToSyntax()}", list[1].Position);

        RequireBindable(name);
        env.Define(name.Name, Named(Eval(list[2], env), name.Name));
        return name;
    }

    // ---- arithmetic
    // Contagion follows the broader representation. From narrowest to broadest:
    //   byte < int < bigint < decimal < ratio < float < double
    // so (+ 1.0 2.1 10b) is the same as (+ 1.0 2.1 10.0). Decimals sit below ratios because every decimal is exactly
    // a ratio, but not the other way round. Integers (including bytes) promote to big integers on overflow, and
    // dividing integers gives an exact ratio. Bytes widen to int when combined with each other, so (+ 200b 100b) is 300.
    //
    // One refinement keeps decimals from being degraded by float/double: when a decimal meets a float or double and the
    // decimal would NOT survive being converted to that type, but the float/double converts to a decimal without
    // changing its value, the result stays a decimal. So (+ 1.1234567890M 1.0f) is 2.1234567890M, not a float.
    // A float or double "converts faithfully" when its shortest round-trip text (what ToSyntax prints) is a decimal
    // that reads back as the identical float/double.

    private enum Rank { Byte, Int, BigInt, Decimal, Ratio, Float, Double }

    private enum Op { Add, Subtract, Multiply, Divide }

    private static Rank RankOf(SExprBase x, string name, int argument = 0, bool every = false) => x switch
    {
        ByteValue => Rank.Byte,
        IntValue => Rank.Int,
        BigIntValue => Rank.BigInt,
        DecimalValue => Rank.Decimal,
        RatioValue => Rank.Ratio,
        FloatValue => Rank.Float,
        DoubleValue => Rank.Double,
        _ => throw EvalException.Blaming($"{name}: not a number: {x.ToSyntax()}",
            new Blame(argument, name, "Number", x) { Every = every })
    };

    private static SExprBase Fold(IReadOnlyList<SExprBase> args, string name, long identity,
        Func<SExprBase, SExprBase, SExprBase> op)
    {
        if (args.Count == 0) return new IntValue(identity);
        var acc = args[0];
        if (acc is not DotNetObject) RankOf(acc, name, every: true);
        return Accumulate(args, op);
    }

    private static SExprBase FoldWithInverse(IReadOnlyList<SExprBase> args, string name,
        Func<SExprBase, SExprBase, SExprBase> op, Func<SExprBase, SExprBase> unary)
    {
        if (args.Count == 0) throw new EvalException($"{name} needs at least one argument", default);
        if (args.Count > 1) return Accumulate(args, op);
        try
        {
            return unary(args[0]);
        }
        catch (EvalException e) when (e.Blame is not null)
        {
            throw e.Reblame(0); // the other operand is the 0 or 1 that was put there
        }
    }

    private static SExprBase Accumulate(IReadOnlyList<SExprBase> args, Func<SExprBase, SExprBase, SExprBase> op)
    {
        var acc = args[0];
        var i = 1;
        try
        {
            for (; i < args.Count; i++) acc = op(acc, args[i]);
        }
        catch (EvalException e) when (e.Blame is { Argument: 1 })
        {
            throw e.Reblame(i);
        }

        return acc;
    }

    private static SExprBase Convert(IReadOnlyList<SExprBase> args, string name, Func<SExprBase, SExprBase> convert)
    {
        if (args.Count != 1) throw new EvalException($"{name} takes exactly one argument", default);
        RankOf(args[0], name);
        return convert(args[0]);
    }

    private static SExprBase Add(SExprBase a, SExprBase b) => Arithmetic(a, b, "+", Op.Add);
    private static SExprBase Subtract(SExprBase a, SExprBase b) => Arithmetic(a, b, "-", Op.Subtract);
    private static SExprBase Multiply(SExprBase a, SExprBase b) => Arithmetic(a, b, "*", Op.Multiply);
    private static SExprBase Divide(SExprBase a, SExprBase b) => Arithmetic(a, b, "/", Op.Divide);
    private static SExprBase Negate(SExprBase a) => a is not DotNetObject ? Subtract(new IntValue(0), a)
        : DotNet.TryOperator("op_UnaryNegation", out var negated, a) ? negated
        : throw new EvalException($"-: cannot use {a.ToSyntax()}", default);

    // Two ints are by far the commonest operands, so they skip the general path, which goes through BigInteger. Anything
    // that doesn't fit in a long, or isn't exact (an inexact division), is left to the general path.
    private static bool TryIntArithmetic(SExprBase a, SExprBase b, Op op, out SExprBase result)
    {
        result = null!;
        if (a is not IntValue { Value: var x } || b is not IntValue { Value: var y }) return false;

        long value;
        switch (op)
        {
            case Op.Add:
                value = unchecked(x + y);
                if (((x ^ value) & (y ^ value)) < 0) return false;
                break;
            case Op.Subtract:
                value = unchecked(x - y);
                if (((x ^ y) & (x ^ value)) < 0) return false;
                break;
            case Op.Multiply:
                var high = Math.BigMul(x, y, out value);
                if (high != value >> 63) return false;
                break;
            default:
                // Only a whole-number quotient stays an int. Zero divisors and long.MinValue / -1 take the general path.
                if (y == 0 || y == -1 || x % y != 0) return false;
                value = x / y;
                break;
        }

        result = Numbers.Int(value);
        return true;
    }

    private static SExprBase Arithmetic(SExprBase a, SExprBase b, string name, Op op)
    {
        if (TryIntArithmetic(a, b, op, out var fast)) return fast;
        if (a is DotNetObject || b is DotNetObject)
        {
            var method = op switch
            {
                Op.Add => "op_Addition",
                Op.Subtract => "op_Subtraction",
                Op.Multiply => "op_Multiply",
                _ => "op_Division"
            };
            return DotNet.TryOperator(method, out var result, a, b) ? result
                : throw new EvalException($"{name}: cannot use {a.ToSyntax()} with {b.ToSyntax()}", default);
        }

        var rank = (Rank)Math.Max((int)RankOf(a, name, 0, every: true), (int)RankOf(b, name, 1, every: true));
        if (rank >= Rank.Float && TryDecimalKeepsFidelity(a, b, op, out var kept)) return kept;
        switch (rank)
        {
            case Rank.Double:
            {
                var (x, y) = (ToDouble(a), ToDouble(b));
                return new DoubleValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
            }
            case Rank.Float:
            {
                var (x, y) = (ToFloat(a), ToFloat(b));
                return new FloatValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
            }
            case Rank.Decimal:
            {
                var (x, y) = (ToDecimal(a), ToDecimal(b));
                return new DecimalValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
            }
            default: // byte, int, bigint and ratio are all exact
            {
                var (an, ad) = ToExact(a);
                var (bn, bd) = ToExact(b);
                var (n, d) = op switch
                {
                    Op.Add => (an * bd + bn * ad, ad * bd),
                    Op.Subtract => (an * bd - bn * ad, ad * bd),
                    Op.Multiply => (an * bn, ad * bd),
                    _ => (an * bd, ad * bn)
                };
                return Numbers.Ratio(n, d); // throws DivideByZeroException for x/0
            }
        }
    }

    private static bool TryDecimalKeepsFidelity(SExprBase a, SExprBase b, Op op, out SExprBase result)
    {
        result = null!;
        var aIsDecimal = a is DecimalValue;
        if (!aIsDecimal && b is not DecimalValue) return false;
        var (decimalOperand, other) = aIsDecimal ? (a, b) : (b, a);
        if (other is not (FloatValue or DoubleValue)) return false;

        var value = ((DecimalValue)decimalOperand).Value;
        // The floating type can hold the decimal faithfully: the normal rule (float/double wins) loses nothing.
        if (other is FloatValue ? SurvivesAsFloat(value) : SurvivesAsDouble(value)) return false;
        if (!TryFloatingToDecimal(other, out var converted)) return false;

        var (x, y) = aIsDecimal ? (value, converted) : (converted, value);
        result = new DecimalValue(op switch { Op.Add => x + y, Op.Subtract => x - y, Op.Multiply => x * y, _ => x / y });
        return true;
    }

    private static bool SurvivesAsFloat(decimal value) =>
        DecimalToFloat(value) is var f && float.IsFinite(f) && TryFloatingToDecimal(new FloatValue(f), out var back) && back == value;

    private static bool SurvivesAsDouble(decimal value) =>
        DecimalToDouble(value) is var d && double.IsFinite(d) && TryFloatingToDecimal(new DoubleValue(d), out var back) && back == value;

    // Uses the shortest text that round-trips (so 0.1 becomes 0.1M, not 0.1000000000000000055...). Fails for NaN,
    // infinities, values outside decimal's range, and values too small for it (which would round to zero).
    private static bool TryFloatingToDecimal(SExprBase x, out decimal result)
    {
        result = 0;
        var (text, roundTrips) = x switch
        {
            FloatValue f => (f.Value.ToString("R", CultureInfo.InvariantCulture),
                (Func<decimal, bool>)(d => DecimalToFloat(d) == f.Value)),
            DoubleValue v => (v.Value.ToString("R", CultureInfo.InvariantCulture),
                (Func<decimal, bool>)(d => DecimalToDouble(d) == v.Value)),
            _ => throw new InvalidOperationException()
        };
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result) && roundTrips(result);
    }

    private static (BigInteger N, BigInteger D) ToExact(SExprBase x) => x switch
    {
        ByteValue b => (b.Value, BigInteger.One),
        IntValue i => (i.Value, BigInteger.One),
        BigIntValue b => (b.Value, BigInteger.One),
        RatioValue r => (r.Numerator, r.Denominator),
        DecimalValue d => DecimalToExact(d.Value),
        _ => throw new InvalidOperationException()
    };

    // A decimal is mantissa / 10^scale, so it converts to a ratio exactly.
    private static (BigInteger N, BigInteger D) DecimalToExact(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        var mantissa = new BigInteger((uint)bits[0]) | ((BigInteger)(uint)bits[1] << 32) | ((BigInteger)(uint)bits[2] << 64);
        return (value < 0 ? -mantissa : mantissa, BigInteger.Pow(10, (bits[3] >> 16) & 0xFF));
    }

    // Rounds toward zero.
    internal static BigInteger Truncate(SExprBase x)
    {
        switch (x)
        {
            case DoubleValue or FloatValue:
                var d = ToDouble(x);
                return double.IsFinite(d) ? new BigInteger(Math.Truncate(d)) : throw new EvalException($"Cannot convert {x.ToSyntax()} to an integer", default);
            case DecimalValue m:
                return new BigInteger(decimal.Truncate(m.Value));
            default:
                var (n, den) = ToExact(x);
                return BigInteger.Divide(n, den);
        }
    }
}
