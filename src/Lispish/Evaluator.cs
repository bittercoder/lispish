using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lispish;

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
    // The language's own names are in _core, and a program's are in _global, inside it. So a program that defines a
    // name the language has sees its own, while the core library goes on calling the language's.
    private readonly Environment _core = new();
    private readonly Environment _global;
    [ThreadStatic] private static int _depth; // calls nest on a thread, and .NET may call from any

    // How many evaluations nested since a function was last entered are of a macro's expansion. Recursion starts this
    // again at every call, so when it is large it is the expanding that does not end.
    [ThreadStatic] private static int _nestedExpansions;
    private const int RunawayExpansions = 100;
    private ProtocolValue _sequenceProtocol = null!;
    private readonly FormRegistry _forms;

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
    internal Evaluator(IReadOnlyList<SExprBase> core, FormRegistry? forms = null)
    {
        _forms = forms ?? CoreForms;
        _global = new Environment(_core) { IsProgramTop = true };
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
        DefineSyntaxErrors();
        DefineProtocols();
        DefineReflection();
        DefineNamespaces();
        DefineNames();
        DefineGensym();
        DefineUnionValue();
        DefineRecordFields();
        DefineForgetRecord();
        DefineRecordOf();
        DefineCallingModule();
        DefineUnionMissing();
        DefineProcesses();
        DefineChannels();
        DefineChannelInterop();
        DefineChannelProcesses();
        DefineFlowMetrics();
        DefineFlowDebug();
        DefineUnseenFailures();
        DefineFlowProblems();
        DefineDisplaySink();
        DefineFormLoc();
        DefineInstanceOf();
        DefineSymbol();
        DefineFormatting();
        DefineArguments([]);
        DefineFiles();
        DefinePackages();
        DefineVersion();
        _loadingCore = true;
        foreach (var definition in core) EvalIn(definition, _core);
        _loadingCore = false;
        _coreMacros = [.. _core.Bindings().Select(b => b.Value).OfType<MacroValue>().Where(m => !AddsWaits(m))];
    }

    // The signature is the parameters as written in a call, without the name: "f coll & colls". The doc says what it does.
    private void DefineBuiltin(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body,
        Func<SExprBase, SExprBase, SExprBase>? binary = null, string? signature = null, string? doc = null) =>
        _core.Define(name, Builtin(name, body, binary, signature, doc));

    private static BuiltinFunction Builtin(string name, Func<IReadOnlyList<SExprBase>, SExprBase> body,
        Func<SExprBase, SExprBase, SExprBase>? binary = null, string? signature = null, string? doc = null) =>
        new(name, (args, _) => body(args)) { Binary = binary, Signature = signature, Doc = doc };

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
                // A form inside a form is evaluated by recursing, and running out of stack would end the process. Inside
                // a function, EnterCall sees to that. A call by name is left to what follows, which can tell a macro
                // that never stops from deep nesting.
                if (_depth == 0 && (head is List || head is Symbol named && _forms.Contains(named.Name)))
                    CheckNesting(expanded, list.Position);
                if (head is Symbol { Package: null } special)
                {
                    if (_forms.Find(special.Name) is { Evaluate: { } evaluate })
                    {
                        var step = evaluate(new EvalContext(this, env), list);
                        if (step.Scope is null) return Result(step.Expression);
                        (expr, env) = (step.Expression, step.Scope);
                        continue;
                    }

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
                        throw EndlessExpansion(macro.Name, list.Position);
                    }

                    expr = Expand(macro, list, env);
                    expanded ??= (macro.Name, list.Position);
                    continue;
                }

                if (!IsFunction(callee))
                    throw NotAFunction(list, callee);
                if (_depth == 0) CheckNesting(expanded, list.Position);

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
                        // Too few arguments for apply itself, which only the call that was written can show.
                        if (error.IsMisuse && callee is BuiltinFunction applied)
                            throw error.Placed(list.Position, ExplainShape(call, list.Position, applied));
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

                if (callee is BuiltinFunction builtin)
                {
                    if (builtin.KnowsSite) NoteSite(call, list.Position, env);
                    if (builtin.KnowsCaller) NoteCaller(env);
                    return Result(CallBuiltin(builtin, args, list.Position, call));
                }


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
        catch (EvalException e) when (expanded is { } m && e.Position == m.At && !e.InExpansion && !IsCoreMacro(m.Name))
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

    private static SExprBase EvalQuote(List list) => list.Count == 2
        ? list[1]
        : throw Misshapen("quote takes exactly one argument", list);

    // (if test then [else]) evaluates the test and returns the branch to take. A missing else gives nil.
    private SExprBase SelectBranch(List list, Environment env)
    {
        CheckIf(list, env);
        return Branch(list, Eval(list[1], env));
    }

    internal static void CheckIf(List list, Environment env)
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
            var name = LetName(rest, form);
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
        : throw BadForm("let expects (let (name value...) body...)", form, env,
            form.Count >= 2 ? form[1] : null, form.Count >= 2 ? "this is not a list of names and values" : null);

    // The name at the front of what is left of a let's bindings, which has a value after it.
    private static Symbol LetName(List rest, List? form = null)
    {
        if (rest.First is not Symbol { Package: null } name)
        {
            var message = $"let: expected a name to bind, got {rest.First.ToSyntax()}";
            throw new EvalException(message, rest.First.Position)
            {
                Explain = form is null ? null : _ => ExplainLetPairs(form) ?? new Diagnostic(message)
            };
        }

        if (rest.Rest.IsEmpty) throw new EvalException($"let: {name.Name} has no value", name.Position);

        RequireBindable(name);
        return name;
    }

    // (let ((x 1) (y 2)) ...), with each name and its value in a list, as Scheme and Common Lisp write them.
    private static Diagnostic? ExplainLetPairs(List form)
    {
        if (form.Rest.First is not List bindings
            || !bindings.All(item => item is List { Count: 2 } pair && pair.First is Symbol { Package: null }))
            return null;

        var flat = new List([.. bindings.SelectMany(pair => (List)pair)]);
        var corrected = new List([.. form.Select((item, i) => i == 1 ? flat : item)]);
        return Corrected(
            new Diagnostic("let takes names and values in one list")
            {
                Primary = new Label(default, "this name and value are in a list of their own")
            },
            form.Position, form, corrected, Confidence.Certain, "Take the parentheses from around each name and value",
            "Write the names and values one after another. Did you mean:");
    }

    // Evaluates all but the last of a body, and returns the last, to be evaluated in tail position. An empty body
    // gives nil.
    internal SExprBase EvalAllButLast(List body, Environment env)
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
                throw Misshapen($"define: expected a function name, got {signature.First.ToSyntax()}", list,
                    signature.First, "this is not a name");
            RequireBindable(functionName);
            env.Define(functionName.Name,
                MakeClosure(functionName.Name, signature.Rest, list.Rest.Rest, env, list.Position)
                    with { DefinedAt = signature.Position });
            return functionName;
        }

        if (list.Count != 3)
            throw BadForm("define expects (define name expression) or (define (name parameter...) body...)", list, env);
        if (list[1] is not Symbol { Package: null } name)
            throw Misshapen($"define: expected a symbol to define, got {list[1].ToSyntax()}", list, list[1],
                "this is not a name");

        RequireBindable(name);
        env.Define(name.Name, Named(Eval(list[2], env), name.Name));
        return name;
    }
}
