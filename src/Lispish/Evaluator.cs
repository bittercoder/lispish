using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// A deliberately small evaluator: atoms evaluate to themselves, symbols are looked up in the environment, a list that
/// starts with the name of a special form is run by that form, and any other list is a function call. The forms are in
/// a <see cref="FormRegistry"/>, and each is run by the code its descriptor carries. A qualified
/// symbol such as <c>System.Math:PI</c> is a static member of a .NET type, and a name such as <c>.Length</c> that has no
/// definition is an instance member of its first argument, or an extension method. Calls in tail position don't nest,
/// so a function can loop by calling itself indefinitely.
/// </summary>
public sealed partial class Evaluator
{
    // The language's own names are in _core, and a program's are in _global, inside it. So a program that defines a
    // name the language has sees its own, while the core library goes on calling the language's.
    private readonly Environment _core = new();
    private readonly Environment _global;
    [ThreadStatic] private static int _depth; // calls nest on a thread, and .NET may call from any

    // How many evaluations nested since a function was last entered are of a macro's expansion. Recursion starts this
    // again at every call, so when it is large it is the expanding that does not end.
    [ThreadStatic] private static int _nestedExpansions;
    private const int RunawayExpansions = 100;

    // A small stack is full long before that, after a number of expansions that depends on how big the platform's frames
    // are. So the program's macro calls among the first of them are kept too: a call that comes again inside its own
    // expansion does not end. Deep recursion may write such a macro as well, so this is only asked near the top.
    [ThreadStatic] private static (string? Name, SourcePosition At)[]? _expanding;
    private const int ExpansionsKept = 64;
    private const int RecursionDepth = 8;
    // The latest macro call of a long run of expansions, for a stack check that has no call of its own to name. Only its
    // name and position are kept, so the thread does not keep the macro loaded.
    [ThreadStatic] private static string? _lastMacro;
    [ThreadStatic] private static SourcePosition _lastMacroAt;
    private ProtocolValue _sequenceProtocol = null!;
    // Replaced rather than changed by DefineForm, which is called before the code that uses the form is evaluated. It is
    // not volatile, as it is read at every evaluation of a list.
    private FormRegistry _forms;
    private readonly BoundForms _boundForms;

    /// <summary>
    /// How deeply function calls may nest before evaluation fails with an error instead of overflowing the stack.
    /// Tail calls don't nest, so they are not limited by this.
    /// </summary>
    public int MaxCallDepth { get; init; } = 10_000;

    // Set while a debugger is attached. Costs a check of this at each call when it is not.
    internal Debugger? Debugger { get; set; }

    internal SExprBase EvalInScope(SExprBase code, Environment env) => EvalIn(code, env);
    internal Environment GlobalScope => _global;

    private long _steps;
    private long _stepLimit = long.MaxValue;

    /// <summary>
    /// Limits the steps that code may take from now on, counted as the evaluations of a call. Code that takes more fails
    /// with <see cref="StepLimitExceeded"/>, which it cannot catch. Null takes the limit away. It is how code that may
    /// never end, such as an example that is run as it is typed, is ended without ending what it runs in.
    /// </summary>
    public void LimitSteps(long? steps) => _stepLimit = steps is { } n ? _steps + n : long.MaxValue;

    // Does work that has steps of its own to take, and leaves the program's count and limit as they were.
    internal T WithStepsOfItsOwn<T>(long steps, Func<T> work)
    {
        var (taken, limit) = (_steps, _stepLimit);
        LimitSteps(steps);
        try
        {
            return work();
        }
        finally
        {
            (_steps, _stepLimit) = (taken, limit);
        }
    }

    [ThreadStatic] private static EditorLimits? t_limits;
    private readonly Lock _editor = new();
    private int _editorRuns;
    private long _programLimit;

    // Runs what an editor runs while code is typed, which is given up where it takes too long. The limit is this thread's
    // alone: the step limit is only lowered so that each step is looked at.
    private T WithinEditorLimits<T>(Func<T> work)
    {
        var outer = t_limits;
        lock (_editor)
        {
            if (_editorRuns++ == 0) _programLimit = _stepLimit;
            _stepLimit = 0;
        }

        t_limits = new EditorLimits();
        try
        {
            return work();
        }
        finally
        {
            t_limits = outer;
            lock (_editor)
                if (--_editorRuns == 0)
                    _stepLimit = _programLimit;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void CountStep()
    {
        if (++_steps > _stepLimit) Exceeded();
    }

    // The limit is taken away as it is passed, so that what cleans up after the code is not stopped as well.
    private void Exceeded()
    {
        // What an editor runs is looked at after each step, for the time and memory that it has taken. Another thread of
        // the program's is held only to its own limit meanwhile.
        if (t_limits is { } limits ? limits.AllowsAnother() : _editorRuns > 0 && _steps <= _programLimit) return;
        // An editor's limit is put back where it was lowered, once what it ran has ended.
        if (t_limits is null) _stepLimit = long.MaxValue;
        throw new StepLimitExceeded();
    }

    public Evaluator() : this(Core.Definitions)
    {
    }

    /// <summary>An evaluator that starts with the given definitions in place of the language's own.</summary>
    internal Evaluator(IReadOnlyList<SExprBase> core, FormRegistry? forms = null)
    {
        _forms = forms ?? CoreForms;
        _global = new Environment(_core) { IsProgramTop = true };
        _boundForms = _core.BoundForms;
        DefineBuiltin("awaits?", EvalAwaits, signature: ["x"],
            doc: "Says whether code has an await in it once its macros are expanded. A macro uses it to choose what to expand to.");
        DefineBuiltin("%loop-awaits?", EvalLoopAwaits, signature: ["x"]);
        DefineBuiltin("+", args => Fold(args, "+", 0, Add), Add, ["& numbers"],
            "Adds numbers, giving 0 for none. An integer that overflows becomes a big integer, and the broadest kind of number given decides the kind of the result.");
        DefineBuiltin("*", args => Fold(args, "*", 1, Multiply), Multiply, ["& numbers"],
            "Multiplies numbers, giving 1 for none. An integer that overflows becomes a big integer, and the broadest kind of number given decides the kind of the result.");
        DefineBuiltin("-", args => FoldWithInverse(args, "-", Subtract, Negate), Subtract, ["x", "& more"],
            "Subtracts each of more from x, in order. With one argument, gives its negation.");
        DefineBuiltin("/", args => FoldWithInverse(args, "/", Divide, x => Divide(new IntValue(1), x)), Divide, ["x", "& more"],
            "Divides x by each of more, in order. Integers give an exact ratio. With one argument, gives its reciprocal.");

        // Explicit conversions, e.g. (double 1/3) or (decimal 1/4).
        DefineBuiltin("double", args => Convert(args, "double", x => new DoubleValue(ToDouble(x))), signature: ["x"],
            doc: "Converts a number to a double.");
        DefineBuiltin("float", args => Convert(args, "float", x => new FloatValue(ToFloat(x))), signature: ["x"],
            doc: "Converts a number to a float.");
        DefineBuiltin("decimal", args => Convert(args, "decimal", x => new DecimalValue(ToDecimal(x))), signature: ["x"],
            doc: "Converts a number to a decimal.");
        DefineBuiltin("int", args => Convert(args, "int", x => Numbers.Integer(Truncate(x))), signature: ["x"],
            doc: "Converts a number to an integer, dropping any fraction.");
        DefineBuiltin("byte", args => Convert(args, "byte", x =>
        {
            var n = Truncate(x);
            return n >= 0 && n <= 255 ? new ByteValue((byte)n) : throw new EvalException($"byte: {n} is out of range (0-255)", default);
        }), signature: ["x"], doc: "Converts a number to a byte, dropping any fraction. It fails outside 0 to 255.");

        DefineComparisons();
        DefineListFunctions();
        DefineSyntaxErrors();
        DefineProtocols();
        DefineReflection();
        DefineNamespaces();
        DefineNames();
        DefineMetaKeys();
        DefineGensym();
        DefineUnionValue();
        DefineRecordFields();
        DefineForgetRecord();
        DefineRecordOf();
        DefineWith();
        DefineCallingModule();
        DefineUnionMissing();
        DefineMatchCoverage();
        DefinePatternTypes();
        DefinePatternRefusal();
        DefineProcesses();
        DefineQueues();
        DefineChannels();
        DefineChannelInterop();
        DefineChannelProcesses();
        DefineFlowMetrics();
        DefineFlowDebug();
        DefineUnseenFailures();
        DefineFlowProblems();
        DefineDisplaySink();
        DefineFormLoc();
        DefineTypeForms();
        DefineInstanceOf();
        DefineSymbol();
        DefineFormatting();
        DefineArguments([]);
        DefineFiles();
        DefineSignatures();
        DefineEffects();
        DefinePackages();
        DefineVersion();
        DefineDeprecation();
        _loadingCore = true;
        foreach (var definition in core) LoadCore(definition);
        _loadingCore = false;
        _coreMacros = [.. _core.Bindings().Select(b => b.Value).OfType<MacroValue>().Where(m => !AddsWaits(m))];
    }

    // Errors do not show places in the core library, so one that stops it loading is given its file and line here.
    private void LoadCore(SExprBase definition)
    {
        try
        {
            EvalIn(WithoutAssumes(definition), _core);
        }
        catch (EvalException error) when (error.Position.HasLocation)
        {
            throw new InvalidOperationException(
                $"{error.Position.SourceId}:{error.Position.Line}: {error.Message}", error);
        }
    }

    // %assume is for the checker, which reads the files themselves, so what is run does not pay for it. A template keeps
    // those it writes into a program, which is checked once the macro is expanded, but not those in what it unquotes.
    private static SExprBase WithoutAssumes(SExprBase code) => WithoutAssumes(code, templates: 0);

    private static SExprBase WithoutAssumes(SExprBase code, int templates)
    {
        if (code is List { Count: 3, First: Symbol { Name: "%assume" } } assumed && templates == 0)
            return WithoutAssumes(assumed[2], templates);
        if (code is List { IsEmpty: false, First: Symbol { Name: "quote" } } && templates == 0) return code;
        if (code is List { IsEmpty: false, First: Symbol head })
            templates += head.Name switch { "quasiquote" => 1, "unquote" or "unquote-splicing" => -1, _ => 0 };
        return code switch
        {
            List { IsEmpty: false } list => Rewritten(list, [.. list.Select(item => WithoutAssumes(item, templates))]),
            _ when IsLiteral(code) => MapLiteral(code, item => WithoutAssumes(item, templates)),
            _ => code
        };
    }

    // The signature is the parameters as written in a call, without the name: "f coll & colls". The doc says what it does.
    private void DefineBuiltin(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body,
        Func<SExprBase, SExprBase, SExprBase>? binary = null, Parameter[]? signature = null, string? doc = null) =>
        _core.Define(name, Builtin(name, body, binary, signature, doc));

    // One that needs to know where it was called, to place its errors and those of what it calls.
    private void DefineBuiltin(string name, Func<IReadOnlyList<SExprBase>, SourcePosition, SExprBase> body,
        Parameter[]? signature = null, string? doc = null) =>
        _core.Define(name, new BuiltinFunction(name, body) { Signature = Declared(name, signature), Doc = doc });

    private static BuiltinFunction Builtin(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body,
        Func<SExprBase, SExprBase, SExprBase>? binary = null, Parameter[]? signature = null, string? doc = null) =>
        new(name, (args, _) => body(args)) { Binary = binary, Signature = Declared(name, signature), Doc = doc };

    private static CallSignature? Declared(string name, Parameter[]? parameters) =>
        parameters is null ? null : new CallSignature(name, parameters);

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
    internal SExprBase Eval(SExprBase expr, Environment env)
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
        (string Name, SourcePosition At, bool BuiltIn)? expanded = null;

        // The last call made that has a place in the program, for an error in code that has none, as in lib/core.
        SourcePosition calledAt = default;

        // Set once a user's rest method has been entered. Its result is this evaluation's result, however many tail
        // calls follow, so it can be checked on the way out without nesting.
        SourcePosition? restMethod = null;
        SExprBase? returned = null; // the result, for the debugger
        Pending? expected = null;
        SExprBase Result(SExprBase result)
        {
            if (expected is not null) result = CheckResults(expected, result);
            if (restMethod is { } method) result = CheckRest(result, method);
            if (debugged is not null) returned = result;
            return result;
        }

        try
        {
            while (true)
            {
                switch (expr)
                {
                    case Symbol { Package: not null } s:
                        if (MayBeChain(s) && DotChain(s, env) is { } qualified) return Result(EvalChain(qualified, s.Position, env));
                        return Result(DotNet.ReadStatic(ExpandMember(s, env)));
                    case Symbol s:
                        if ((s.Home ?? env).TryLookup(s, out var value)) return Result(value);
                        if (MayBeChain(s) && DotChain(s, env) is { } chain) return Result(EvalChain(chain, s.Position, env));
                        return DotNet.IsMemberName(s.Name)
                            ? Result(DotNet.InstanceMember(
                                ExpandTypeArguments(s, env), ImportsFor(s, env)))
                            : Result(Specialise(s, env));
                    case VectorValue or MapValue or SetValue:
                        return Result(EvalLiteral(expr, env));
                    case not List or List { IsEmpty: true }:
                        // numbers, strings, characters, keywords, nil, booleans and () evaluate to themselves
                        return Result(expr);
                }

                CountStep();
                var list = (List)expr;
                Debugger?.Evaluating(list, env);
                var head = list.First;
                // A form inside a form is evaluated by recursing, and running out of stack would end the process. Inside
                // a function, EnterCall sees to that. A call by name is left to what follows, which can tell a macro
                // that never stops from deep nesting.
                var form = Meaning(head, env, null, out var named);
                if (_depth == 0 && (head is List || named is not null)) CheckNesting(expanded, list.Position);
                if (form is not null)
                {
                    var context = new EvalContext(this, env);
                    form.Check?.Invoke(context, list);
                    var step = form.Evaluate(context, list);
                    if (step.Scope is null) return Result(step.Expression);
                    (expr, env) = (step.Expression, Unsafe.As<Environment>(step.Scope));
                    continue;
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
                        Keep(null, default);
                    }

                    if (!IsBuiltInMacro(macro)) Keep(macro.Name, list.Position);

                    // A macro that a macro's body or the language uses along the way is not the one that does not end.
                    if (_nestedExpansions > RunawayExpansions
                        && (_nestedExpansions == RunawayExpansions + 1 || _expandingIn is null && !IsBuiltInMacro(macro)))
                        (_lastMacro, _lastMacroAt) = (macro.Name, list.Position);

                    // An expansion takes the place of the call, so it is in tail position if the call was. Counting them
                    // catches a macro that never stops expanding, whether it does so in tail position or by nesting.
                    if (++expansions > MaxExpansions || _nestedExpansions > MaxExpansions
                        || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
                    {
                        // Out of stack inside calls, it is more likely that they are what has used it, unless the
                        // expansions since the last one show that they do not end.
                        if (expansions > MaxExpansions) throw Runaway() ?? EndlessExpansion(macro.Name, list.Position);
                        throw Runaway() ?? (_depth > 0 ? StackFull(list.Position) : EndlessExpansion(macro.Name, list.Position));
                    }

                    expr = Expand(macro, list, env);
                    if (macro.Returns is { } returns)
                        Expect(ref expected, macro.Name, returns, macro.Environment, list.Position);
                    expanded ??= (macro.Name, list.Position, IsBuiltInMacro(macro));
                    continue;
                }

                if (!IsCallable(callee))
                    throw NotAFunction(list, callee);
                if (_depth == 0) CheckNesting(expanded, list.Position);

                // Two arguments to a built-in that has a route for them need no argument array.
                if (list.Count == 3 && callee is BuiltinFunction { Binary: { } binary, Held.Value: null } direct)
                {
                    direct.Deprecated.Value?.Invoke(list.Position);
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
                        // Too few arguments for apply itself, which only the call that was written can show.
                        if (error.IsMisuse && callee is BuiltinFunction applied)
                            throw error.Placed(list.Position, ExplainShape(call, list.Position, applied));
                        throw PlaceIn(error, call, list.Position);
                    }
                }

                // A generic function is replaced by the method it chooses, which is then called like any function.
                ProtocolSignature? signature = null;
                string? chosenBy = null;
                if (callee is GenericFunction generic)
                {
                    if (generic.Held.Value is { } kept)
                    {
                        args = AdmitHeld(kept, args, call, list.Position);
                        // Before the method's own, so that it is asked after them.
                        Expect(ref expected, kept, list.Position);
                    }

                    var method = generic.Dispatch(args, list.Position, call);
                    args = CheckArguments(generic, args, call, list.Position);
                    (signature, chosenBy) = (generic.Signature, generic.Name);
                    if (IsUserRestMethod(generic, method)) restMethod = method.Position;
                    callee = method.Body;
                }

                if (callee is BuiltinFunction builtin)
                {
                    if (builtin.KnowsSite) NoteSite(call, list.Position, env);
                    if (builtin.KnowsCaller) NoteCaller(env);
                    return Result(CallBuiltin(builtin, args, list.Position, call));
                }

                if (callee is not ClosureValue closure) return Result(CallLookup(callee, args, list.Position, call));
                expansions = 0;
                env = Bind(closure, args, list.Position, call, givesArguments: true);
                if (list.Position.IsKnown) enteredFrom = list.Position;

                // A tail call replaces the function being evaluated, so only the first call adds to the depth.
                if (entered is null)
                {
                    EnterCall(list.Position);
                    (entered, enteredAt) = (closure, list.Position);
                    if (Debugger is { } debugger)
                    {
                        debugger.Enter(closure, args, call);
                        debugged = debugger;
                    }
                }
                else debugged?.Replace(closure, args);

                // Before the function's own, so that it is asked after it.
                if (closure.Held.Value is { } contract) Expect(ref expected, contract, list.Position);
                // Any refuses nothing, so there is nothing to keep for later.
                if (closure.Returns is { Type: var promises } && !promises.Equals(TypeExpr.Any))
                    Expect(ref expected, closure, env, list.Position);
                // Added after the method's own, so that it is asked first, as the protocol's caller relies on it.
                if (signature is { Returns: { } promised })
                    Expect(ref expected, chosenBy!, promised, signature.Scope, list.Position);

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
        catch (EvalException e) when (expanded is { } m && e.Position == m.At && !e.InExpansion && !m.BuiltIn)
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
            throw e.Located(env, calledAt);
        }
        // A special form that went wrong. What a built-in throws is already a Lispish error.
        catch (Exception e) when (IsFault(e) && expr.Position.IsKnown)
        {
            throw Unexpected(e, null, expr.Position);
        }
        finally
        {
            if (entered is not null) _depth--;
            debugged?.Leave(returned);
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

    // Evaluates all but the last of a body, and returns the last, to be evaluated in tail position. An empty body
    // gives nil.
    internal SExprBase EvalAllButLast(List body, Environment env)
    {
        if (body.IsEmpty) return NilValue.Instance;
        for (; !body.Rest.IsEmpty; body = body.Rest) Eval(body.First, env);
        return body.First;
    }

    internal SExprBase EvalBody(List body, Environment env)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in body) result = Eval(expression, env);
        return result;
    }

    // A function bound to a name is shown by that name, unless gensym made it, as the program did not write it.
    internal SExprBase Named(SExprBase value, string name)
    {
        var generated = IsGensym(name);
        ClosureValue Bound(ClosureValue closure) =>
            closure with { Name = generated ? null : name, IsMacroBound = generated };

        return value switch
        {
            ClosureValue { Name: null } anonymous => Bound(anonymous),
            BuiltinFunction { Async: { Name: null } anonymous } => AsyncFunction(Bound(anonymous)) with { Held = ((BuiltinFunction)value).Held },
            _ => value
        };
    }

    /// <summary>
    /// False for <c>nil</c> and <c>false</c>, and true for everything else. A condition in Lispish has to be a Boolean;
    /// this is for a value that is only asked whether it is there.
    /// </summary>
    public static bool IsTruthy(SExprBase value) => value?.IsTruthy ?? true;
}
