using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using P = Lispish.CoreFormParts;

namespace Lispish;

// (async-lambda (parameter...) body...) makes a function that gives a .NET task when it is called, and in whose body
// (await task) waits for a task without blocking the thread. define-async, in lib/core, names one.
//
// There are two ways to evaluate. Code that has an await or a using in it, once its macros are expanded, is evaluated
// by EvalAsync, which can be suspended. Everything else is evaluated by Eval as anywhere else, so it costs no more here.
public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> AwaitForms => new()
    {
        ["await"] = new("(await task)", "In an async function, waits for a task and gives its result.") { Evaluate = static (_, form) => throw AwaitOutsideAsync(form), Parts = [P.Value("task")], Waiting = Waiting.Await }
    };

    // Whether a list has an await in it, which means expanding its macros to find out, so is remembered. A macro that
    // is defined later may change the answer.
    private int _macroGeneration;

    private sealed record Awaiting(bool Value, int Generation);

    // The await that a form cannot wait for, if it has one, which is remembered for the same reason.
    private sealed record Refusing(SExprBase? Await, int Generation);

    /// <summary>
    /// What is told of an error in an async function given to a delegate that returns nothing, as there is no task for
    /// it to be in. It is written to standard error unless this is set.
    /// </summary>
    public Action<Exception> UnhandledAsyncError { get; set; } =
        error => Console.Error.WriteLine($"Unhandled error in an async function:\n{DiagnosticRenderer.Render(error, DiagnosticRenderer.ColorsStandardError)}");

    private SExprBase EvalAsyncLambda(List list, Environment env) =>
        AsyncFunction((ClosureValue)EvalLambda(list, env));

    // It is a built-in as far as the rest of the evaluator is concerned: calling it starts the closure.
    private BuiltinFunction AsyncFunction(ClosureValue closure, bool awaitsResult = false) =>
        new(closure.Name ?? "function", (args, at) => StartAsync(closure, args, at, null, awaitsResult))
        {
            Async = closure,
            Start = (args, at, call) => StartAsync(closure, args, at, call, awaitsResult)
        };

    // A method that returns a task and has no await may still have to wait, to dispose of something or to load a file.
    // It is then run as an async function that awaits any task its body gives, so that it gives what it did before.
    internal SExprBase AsyncMethod(SExprBase function) =>
        function is ClosureValue closure
        && closure.Body.Any(e => e is List code && MentionsAwaitExpanded(code, closure.Environment, orUsing: true))
            ? AsyncFunction(closure, awaitsResult: true)
            : function;

    // Runs the function as far as its first wait, and gives the task for the rest.
    private DotNetObject StartAsync(
        ClosureValue closure, IReadOnlyList<SExprBase> args, SourcePosition at, List? call, bool awaitsResult)
    {
        var scope = Bind(closure, [..args], at, call);
        var outer = (Current, _evaluatingFile, _loader);
        // Each call is an evaluation of its own, so that two that require a file are not taken for a circle.
        (Current, _loader) = (this, Loading.CalledBy(_loader));
        try
        {
            // The depth is that of the thread's stack, so the call only counts until it first has to wait.
            EnterCall(at);
            // The function has a line of control of its own, which carries on after this call has returned.
            var caller = Debugger?.BeginAsync(closure);
            try
            {
                return new DotNetObject(RunAsync(closure, scope, awaitsResult));
            }
            finally
            {
                Debugger?.ResumeFlow(caller);
                _depth--;
            }
        }
        finally
        {
            (Current, _evaluatingFile, _loader) = outer;
        }
    }

    // .NET code is given what it would be given as an object, and await turns that back.
    private async Task<object?> RunAsync(ClosureValue closure, Environment scope, bool awaitsResult)
    {
        var flow = Debugger.CurrentFlow; // that of this call, which began it
        try
        {
            var last = await Carry(EvalAllButLastAsync(closure.Body, scope));
            var result = await Carry(EvalAsync(last, scope, tail: true));
            if (awaitsResult && TaskOf(result) is { } task)
            {
                try
                {
                    await Resuming(task);
                }
                catch (EvalException e)
                {
                    throw e.Again(default, keepCalls: true);
                }

                result = ResultOf(task);
            }

            // A task that is the result is only passed on, to whatever awaits this one.
            return result is DotNetObject passed ? passed.Value : DotNet.Natural(result);
        }
        finally
        {
            Debugger?.EndFlow(flow);
        }
    }

    // Eval for code that may await. It loops in the same way for what is in tail position. "tail" says that the result
    // is that of an async function, so that awaiting a call of another can carry on with its body, and async tail calls
    // use neither stack nor a chain of tasks.
    private async ValueTask<SExprBase> EvalAsync(SExprBase expr, Environment env, bool tail)
    {
        var expansions = 0; // since a function was last called
        (string Name, SourcePosition At)? expanded = null;
        SourcePosition calledAt = default;

        try
        {
            while (true)
            {
                if (IsLiteral(expr))
                    return MentionsAwaitExpanded(expr, env, orUsing: true)
                        ? await Carry(EvalLiteralAsync(expr, env))
                        : Eval(expr, env);
                if (expr is not List list || !Awaits(list, env)) return Eval(expr, env);

                CountStep();
                Debugger?.Evaluating(list, env);
                var head = list.First;
                if (head is Symbol { Package: null } special && _forms.Find(special) is { } form
                    && !IsRedefined(form, special, env))
                {
                    form.Check?.Invoke(new EvalContext(this, env), list);
                    form.CheckNames?.Invoke(list);
                    if (form.Native is { } native)
                    {
                        RefuseAwaits(list, form, env);
                        return await Carry(RunNativeAsync(native, list, env));
                    }

                    switch (form.Waiting)
                    {
                        case Waiting.Await:
                            if (list.Count != 2) throw Misshapen("await expects (await task)", list);
                            calledAt = list.Position;
                            // Each await is a reduction of a process, and when its turn is used up it gives way.
                            if (ProcessSystem.Current is { } turn)
                            {
                                turn.CheckDoom();
                                if (turn.Reduce()) await Carry(YieldTurn());
                                turn.CheckDoom();
                            }
                            var operand = ForAsync(true, () => ExpandWhole(list[1], env));

                            // A call of an async function needs no task: its body can be run here.
                            if (tail && operand is List { IsEmpty: false } call && !IsSpecialForm(call.First, env))
                            {
                                var function = await Carry(EvalAsync(call.First, env, tail: false));
                                var (callee, args, written) = await Carry(Arguments(function, call, env));
                                if (callee is BuiltinFunction { Async: { } next } deferred)
                                {
                                    deferred.Deprecated.Value?.Invoke(call.Position);
                                    (expr, env) = await Carry(EnterAsync(next, args, call.Position, written));
                                    expanded = null;
                                    expansions = 0;
                                    continue;
                                }

                                return await Carry(AwaitValue(Apply(callee, args, call.Position, written), list));
                            }

                            return await Carry(AwaitValue(await Carry(EvalAsync(operand, env, tail: false)), list));
                        case Waiting.If:
                            expr = ControlForms.Branch(list, await Carry(EvalAsync(list[1], env, tail: false)));
                            continue;
                        case Waiting.Cond:
                            CheckCond(list, env);
                            expr = NilValue.Instance;
                            for (var clause = list.Rest; !clause.IsEmpty; clause = clause.Rest.Rest)
                            {
                                if (!IsTruthy(await Carry(EvalAsync(clause.First, env, tail: false)))) continue;
                                expr = clause.Rest.First;
                                break;
                            }

                            continue;
                        case Waiting.And:
                        case Waiting.Or:
                            var stopWhen = form.Waiting == Waiting.Or;
                            var rest = list.Rest;
                            if (rest.IsEmpty) return stopWhen ? NilValue.Instance : Boolean(true);
                            for (; !rest.Rest.IsEmpty; rest = rest.Rest)
                            {
                                var value = await Carry(EvalAsync(rest.First, env, tail: false));
                                if (IsTruthy(value) == stopWhen) return value;
                            }

                            expr = rest.First;
                            continue;
                        case Waiting.Do:
                            expr = await Carry(EvalAllButLastAsync(list.Rest, env));
                            continue;
                        case Waiting.Let:
                            var bindings = LetBindings(list, env);
                            var scope = env;
                            for (var pair = bindings; !pair.IsEmpty; pair = pair.Rest.Rest)
                            {
                                var name = LetName(pair);
                                scope = new Environment(scope);
                                scope.Bind(name.Name,
                                    Named(await Carry(EvalAsync(pair.Rest.First, scope, tail: false)), name.Name));
                            }

                            env = bindings.IsEmpty ? new Environment(env) : scope;
                            expr = await Carry(EvalAllButLastAsync(list.Rest.Rest, env));
                            continue;
                        case Waiting.Try:
                            return await Carry(EvalTryAsync(list, env));
                        case Waiting.Using:
                            return await Carry(UsingAsync(UsingBindings(list, env), list.Rest.Rest, env));
                        case Waiting.CheckOnError when list.Count == 5:
                            return await Carry(CheckOnErrorAsync(list, env));
                        case Waiting.Dictionary:
                            return Eval(await Carry(ResolveDictAsync(list, env)), env);
                        case Waiting.HashSet:
                            return Eval(await Carry(ResolveHashSetAsync(list, env)), env);
                        case Waiting.Require:
                            return await Carry(RequireAsync((List)await Carry(ResolveValuesAsync(
                                list, PartMatcher.ForForm(form.PartsOf(list)), 1, env, list.Position)), env));
                        case Waiting.Reify:
                            return await Carry(ReifyAsync(list, form, env));
                        case Waiting.Define when list.Count == 3 && list[1] is Symbol { Package: null } defined:
                            RequireBindable(defined);
                            env.Define(defined.Name,
                                Named(await Carry(EvalAsync(list[2], env, tail: false)), defined.Name));
                            return defined;
                        // The simple shapes, which have nothing that an await is refused in.
                        case Waiting.ForValues when form.Shape == ValueShape.One && form.ValuesAt < list.Count:
                            return Eval(await Carry(ResolveOneAsync(list, form.ValuesAt, env)), env);
                        case Waiting.ForValues when form.Shape == ValueShape.FromOn:
                            return Eval(await Carry(
                                ResolveFromAsync(list, form.ValuesAt, form.ValuesAreArguments, env)), env);
                        case Waiting.ForValues when form.Shape == ValueShape.PlaceThenValue && list.Count == 3:
                            return Eval(await Carry(ResolvePlaceAndValueAsync(list, form.Parts![0], env)), env);
                        default:
                            RefuseAwaits(list, form, env);
                            return Eval(await Carry(ResolveValuesAsync(
                                list, PartMatcher.ForForm(form.PartsOf(list)), 1, env, list.Position)), env);
                    }
                }

                if (list.Position.IsKnown) calledAt = list.Position;

                if (head is Symbol dotted && MayBeChain(dotted)
                    && DotChain(dotted, env) is { Links.Length: > 0 } called)
                {
                    expr = ChainCall(called, list, env);
                    continue;
                }

                var evaluated = await Carry(EvalAsync(head, env, tail: false));
                if (evaluated is MacroValue macro)
                {
                    if (++expansions > MaxExpansions)
                        throw new EvalException($"Macro expansion of {macro.Name} does not end", list.Position);
                    expr = ForAsync(true, () => Expand(macro, list, env));
                    expanded ??= (macro.Name, list.Position);
                    continue;
                }

                var (target, arguments, passed) = await Carry(Arguments(evaluated, list, env));
                return (object)target == _load
                    ? await Carry(LoadAsync(arguments, list.Position))
                    : Apply(target, arguments, list.Position, passed);
            }
        }
        catch (EvalException e) when (expanded is { } m && e.Position == m.At && !e.InExpansion && !IsCoreMacro(m.Name))
        {
            throw e.InExpansionOf(m.Name);
        }
        catch (EvalException e) when (!e.Position.IsKnown && calledAt.IsKnown && !e.IsWithin(env))
        {
            throw e.Located(env, calledAt);
        }
        catch (Exception e) when (IsFault(e) && expr.Position.IsKnown)
        {
            throw Unexpected(e, null, expr.Position);
        }
    }

    // Evaluates all but the last of a body, and returns the last, as EvalAllButLast does.
    private async ValueTask<SExprBase> EvalAllButLastAsync(IEnumerable<SExprBase> body, Environment env)
    {
        SExprBase? last = null;
        foreach (var expression in body)
        {
            if (last is not null) await Carry(EvalAsync(last, env, tail: false));
            last = expression;
        }

        return last ?? NilValue.Instance;
    }

    private async ValueTask<SExprBase> EvalBodyAsync(List body, Environment env) =>
        await Carry(EvalAsync(await Carry(EvalAllButLastAsync(body, env)), env, tail: false));

    // EvalTry, for one with an await in it. Nothing in it is in tail position, as the clauses have still to apply.
    private async ValueTask<SExprBase> EvalTryAsync(List form, Environment env)
    {
        var (body, catches, final) = Reading(form, env, ReadTry);
        // Patterns are matched without waiting.
        foreach (var clause in catches)
            if (MentionsAwait(clause.Pattern))
                throw new EvalException("await cannot be used in a catch pattern", clause.Pattern.Position);

        try
        {
            return await Carry(EvalBodyAsync(body, env));
        }
        catch (Exception error) when (MayCatch(catches, error, env))
        {
            var exception = Thrown(error);
            foreach (var clause in catches)
            {
                if (!Matches(clause.Pattern, exception, env)) continue;
                var scope = CatchScope(clause, exception, env);
                if (clause.When is not null && !IsTruthy(await Carry(EvalAsync(clause.When, scope, tail: false)))) continue;
                try
                {
                    return await Carry(EvalBodyAsync(clause.Body, scope));
                }
                catch (EvalException again) when (again.LeavingCatch(exception))
                {
                    throw; // not reached
                }
            }

            ExceptionDispatchInfo.Throw(error);
            throw; // not reached
        }
        finally
        {
            await Carry(EvalBodyAsync(final, env));
        }
    }

    // Refuses an await written where the form would not have it waited for, before anything is evaluated.
    private void RefuseAwaits(List form, SpecialForm descriptor, Environment env)
    {
        if (!descriptor.MayRefuseAwait) return;

        var generation = Volatile.Read(ref _macroGeneration);
        if (!PerEvaluator<List, Refusing>.TryGet(form, this, out var known) || known.Generation != generation)
        {
            var refused = Expanded(form, env, orUsing: false) is List code
                ? PartsAwait(code, 1, PartMatcher.ForForm(descriptor.PartsOf(code)), orUsing: false, exceptValues: true)
                : null;
            known = new Refusing(refused, generation);
            PerEvaluator<List, Refusing>.Set(form, this, known);
        }

        if (known.Await is { } found) throw CannotAwaitThere(form, descriptor, found.Position);
    }

    private static EvalException CannotAwaitThere(List form, SpecialForm descriptor, SourcePosition refused)
    {
        var name = ((Symbol)form.First).Name;
        return new EvalException($"await is not supported inside {name} yet", form.Position)
        {
            // One that a macro made is not underlined, as it is not written here.
            Explain = at => new Diagnostic("Cannot await here")
            {
                Primary = new Label(refused.IsKnown && refused != at && IsWrittenIn(form, refused) ? refused : default,
                    $"{name} cannot wait for this"),
                // What a native form runs itself it may run many times, or not at all.
                Hint = descriptor.Native is not null
                    ? $"{name} decides when this runs, and how often, so it cannot wait here. If the result is the same "
                      + $"each time, await it before the {name} and use its name. If not, write the loop or the choice "
                      + "as a define-async function of your own."
                    : $"Await it before the {name}, and use the name of the result: (let (result (await ...)) ...)."
            }
        };

        static bool IsWrittenIn(List code, SourcePosition at)
        {
            if (code.Position == at) return true;
            foreach (var item in code)
                if (item is List list && IsWrittenIn(list, at))
                    return true;
            return false;
        }
    }

    // The form with one of its items evaluated, so that Eval can do the rest.
    private async ValueTask<SExprBase> ResolveOneAsync(List form, int index, Environment env)
    {
        var items = form.ToArray();
        items[index] = Resolved(await Carry(EvalAsync(items[index], env, tail: false)), items[index]);
        return Rebuild(items, form.Position);
    }

    // The same for every item from the given one on.
    private async ValueTask<SExprBase> ResolveFromAsync(List form, int from, bool arguments, Environment env)
    {
        var items = form.ToArray();
        for (var i = from; i < items.Length; i++)
            items[i] = Resolved(
                await Carry(arguments ? EvalArgumentAsync(items[i], env) : EvalAsync(items[i], env, tail: false)),
                items[i]);
        return Rebuild(items, form.Position);
    }

    // For (set! place value), add! and remove!.
    private async ValueTask<SExprBase> ResolvePlaceAndValueAsync(List form, FormPart place, Environment env)
    {
        var items = form.ToArray();
        if (IsMemberPlace(items[1]))
            items[1] = await Carry(ResolvePlaceAsync((List)items[1], place, form.Position, env));
        items[2] = Resolved(await Carry(EvalAsync(items[2], env, tail: false)), items[2]);
        return Rebuild(items, form.Position);
    }

    // The form with its values evaluated, once each and in the order written, so that Eval can do the rest. It is the
    // same form if nothing was put in place of what was written. What a value needs is chosen outside the loop, with one
    // await for all of them, as this method is felt the larger what it must keep across a wait.
    private async ValueTask<SExprBase> ResolveValuesAsync(
        List form, PartMatcher matcher, int from, Environment env, SourcePosition at)
    {
        var items = form.ToArray();
        var changed = false;
        for (var i = from; i < items.Length; i++)
        {
            var part = matcher.Next(items[i]);
            if (!MayBeResolved(items[i], part)) continue;
            // A group and a place come back as code. A value is what it came to, so is quoted here.
            var isValue = part.Parts is null && part.Special != PartSpecial.Place;
            var resolved = await Carry(ResolveAsync(items[i], part, at, env));
            if (isValue) resolved = Resolved(resolved, items[i]);
            changed |= !ReferenceEquals(resolved, items[i]);
            items[i] = resolved;
        }

        return changed ? Rebuild(items, form.Position) : form;
    }

    // A native form's values are waited for here and handed to it, rather than written into the form, where one that is
    // a keyword would be read as an option's.
    private async ValueTask<SExprBase> RunNativeAsync(NativeRunner native, List form, Environment env)
    {
        var writing = native.Match(form);
        var values = new SExprBase[writing.Values.Count];
        for (var i = 0; i < values.Length; i++)
            values[i] = await Carry(EvalAsync(writing.Values[i].Code, env, tail: false));
        var step = native.Run(new EvalContext(this, env), form, writing, values);
        return step.Scope is null ? step.Expression : Eval(step.Expression, step.Scope);
    }

    // What evaluates to itself is left, as a keyword that says what follows it must be.
    private static bool MayBeResolved(SExprBase item, FormPart part) =>
        (item is Symbol or List || IsLiteral(item))
        && (part.Parts is not null && item is List { IsEmpty: false }
            || part.Special switch
            {
                PartSpecial.NameOrValue => item is List,
                PartSpecial.Place => IsMemberPlace(item),
                _ => part.Role == PartRole.Value
            });

    // (.Member object), where it is what is written to.
    private static bool IsMemberPlace(SExprBase item) =>
        item is List { IsEmpty: false, First: Symbol { Package: null } member } && DotNet.IsMemberName(member.Name);

    // The code to put in place of an item that MayBeResolved.
    private ValueTask<SExprBase> ResolveAsync(SExprBase item, FormPart part, SourcePosition at, Environment env)
    {
        if (part.Parts is not null && item is List group)
        {
            var (matcher, from) = PartMatcher.ForGroup(part);
            return ResolveValuesAsync(group, matcher, from, env, at);
        }

        if (part.Special == PartSpecial.Place) return ResolvePlaceAsync((List)item, part, at, env);
        return part.GivenToMember ? EvalArgumentAsync(item, env) : EvalAsync(item, env, tail: false);
    }

    // For the place of set!, add! and remove!, which may have an object and arguments of its own, which come first.
    private async ValueTask<SExprBase> ResolvePlaceAsync(List place, FormPart part, SourcePosition at, Environment env)
    {
        var member = (Symbol)place.First;
        var items = place.ToArray();
        for (var i = 1; i < items.Length; i++)
            items[i] = Resolved(await Carry(EvalArgumentAsync(items[i], env)), items[i]);

        // Eval can no longer see that the struct was read from a member.
        if (part.MemberIsWritten && items.Length > 1
            && items[1] is DotNetObject { Value: ValueType and not Enum } or TypedValue { Value: ValueType and not Enum }
            && IsMemberUse(place[1], env))
            throw CopyOfStruct(member.Name, at);
        return Rebuild(items, place.Position);
    }

    // (check-on-error parameter test expected expression), where any of the three that are code may await.
    private async ValueTask<SExprBase> CheckOnErrorAsync(List form, Environment env)
    {
        try
        {
            return await Carry(EvalAsync(form[4], env, tail: false));
        }
        catch (EvalException e) when (e.InnerException is null)
        {
            if (IsTruthy(await Carry(EvalAsync(form[2], env, tail: false)))) throw;
            return BlameArgument(form, await Carry(EvalAsync(form[3], env, tail: false)), env);
        }
    }

    // A reify is given what its base class's constructor is, waited for here, as the form is what its class is made for.
    private async ValueTask<SExprBase> ReifyAsync(List form, SpecialForm descriptor, Environment env)
    {
        RefuseAwaits(form, descriptor, env);
        // The class is made first, so that a reify that cannot be made waits for nothing.
        var made = Reading(form, env, ReifiedClass);
        var given = new System.Collections.Generic.List<SExprBase>();
        foreach (var argument in ReifyArguments(form)) given.Add(await Carry(EvalArgumentAsync(argument, env)));
        return Reading(form, env, (written, scope) => Instantiate(written, scope, made, given));
    }

    // An argument of a .NET member, as EvalArgument gives it: a cast also says which type the member is given.
    private async ValueTask<SExprBase> EvalArgumentAsync(SExprBase argument, Environment env)
    {
        if (argument is not List list || !Awaits(list, env)) return EvalArgument(argument, env);

        var code = ForAsync(true, () => ExpandWhole(argument, env));
        return code is List { Count: 3 } cast && IsCast(cast)
            ? DotNetForms.Cast(new EvalContext(this, env), (List)await Carry(ResolveOneAsync(cast, 2, env)))
            : await Carry(EvalAsync(code, env, tail: false));
    }

    // The head of code that gives a value, which there is no need to make each time.
    private static readonly Symbol Quote = new("quote");

    // Code that evaluates to the value, placed where what gave it was written.
    private static SExprBase Resolved(SExprBase value, SExprBase written) =>
        value is Symbol or List { IsEmpty: false } || IsLiteral(value) ? LiteralAt(value, written) : value;

    // Code that evaluates to the value, placed where the expression it came from was, for an error that blames it.
    private static List LiteralAt(SExprBase value, SExprBase written) =>
        List.Cons(Quote, new List(value), written.Position);

    private static List Rebuild(SExprBase[] items, SourcePosition at) =>
        List.Cons(items[0], new List(items[1..]), at);

    // The function a call makes, with apply replaced by what it describes, and its arguments. Written is the call, if
    // the arguments are still those written in it.
    private async ValueTask<(SExprBase Function, SExprBase[] Args, List? Written)> Arguments(
        SExprBase callee, List call, Environment env)
    {
        if (!IsFunction(callee))
            throw NotAFunction(call, callee);

        var args = new SExprBase[call.Count - 1];
        var count = 0;
        var takesTypes = callee is BuiltinFunction { TakesTypes: true };
        try
        {
            foreach (var argument in call.Rest)
                args[count++] = takesTypes
                    ? await Carry(EvalArgumentAsync(argument, env))
                    : await Carry(EvalAsync(argument, env, tail: false));
        }
        catch (EvalException e) when (takesTypes && count > 1 && IsUnboundMethodArgument(call, count, env))
        {
            throw WithTargetType(e, call, count, args[0], env);
        }

        var written = call;
        while ((object)callee == _apply)
        {
            try
            {
                (callee, args) = Spread(args);
                written = null;
            }
            catch (EvalException error) when (!error.Position.IsKnown)
            {
                throw PlaceIn(error, written, call.Position);
            }
        }

        return (callee, args, written);
    }

    // Carries on with the body of an async function, in place of the one that awaited the call of it.
    private async ValueTask<(SExprBase Last, Environment Scope)> EnterAsync(
        ClosureValue closure, SExprBase[] args, SourcePosition at, List? call)
    {
        var scope = Bind(closure, args, at, call);
        Debugger?.Replace(closure);
        return (await Carry(EvalAllButLastAsync(closure.Body, scope)), scope);
    }

    // Calls a function whose arguments have been evaluated.
    private SExprBase Apply(SExprBase function, SExprBase[] args, SourcePosition at, List? call)
    {
        if (function is BuiltinFunction builtin) return CallBuiltin(builtin, args, at, call);

        EnterCall(at);
        try
        {
            return Invoke(function, args, at, call);
        }
        catch (EvalException e) when (e.LeavingCall(NameOf(function), at))
        {
            throw; // not reached
        }
        finally
        {
            _depth--;
        }
    }

    private static string? NameOf(SExprBase function) =>
        function is GenericFunction generic ? generic.Name : (function as ClosureValue)?.Name;

    // Where Lispish waits for what it is given to await, and so where it carries on, maybe on another thread.
    private async ValueTask<SExprBase> AwaitValue(SExprBase value, List form)
    {
        var at = form.Position;
        var task = TaskOf(value) ?? throw NotATask(value, form);
        try
        {
            await Resuming(task);
        }
        // The task keeps its exception, and gives the same one to whatever else awaits it.
        catch (EvalException e)
        {
            throw e.Again(at, keepCalls: true);
        }
        catch (Exception e)
        {
            throw new EvalException($"await: {e.Message}", at, e);
        }

        return ResultOf(task);
    }

    // Every wait on a task that is not Lispish's own goes through this, to take with it what the thread knows about the
    // code being evaluated. The call depth stays behind, as it is that of the thread's stack.
    private Resumption Resuming(Task task) => new(task, this);

    // Lets the other processes that are waiting to run have a turn, and carries on after them.
    private static async ValueTask YieldTurn() => await Task.Yield();

    // Every wait for Lispish's own work goes through this, for the same reason. Work that finishes just before it is
    // awaited, or a host's SynchronizationContext, resumes what follows on a thread that knows nothing of the code.
    //
    // The awaiters hold the evaluator, not what the thread knows, which is taken when something is waiting on them. They
    // are fields of the state machine of every function that awaits, whatever they are used for, so what they hold is
    // paid for by every process that is waiting.
    private CarriedResult<T> Carry<T>(ValueTask<T> work) => new(work, this);

    private CarriedWork Carry(ValueTask work) => new(work, this);

    private readonly record struct ThreadState(
        Evaluator? Evaluator, string? File, SourcePosition? ExpandingAt, Loading? Loader, bool MustNotWait,
        object? DebugFlow)
    {
        // What the thread running now knows, of the code the evaluator is running. Asked for when a wait starts, which
        // is on the thread that has been running the code.
        public static ThreadState Of(Evaluator evaluator) =>
            new(evaluator, _evaluatingFile, _expandingAt, _loader, _mustNotWait, Debugger.CurrentFlow);

        public static ThreadState OfThread =>
            new(Current, _evaluatingFile, _expandingAt, _loader, _mustNotWait, Debugger.CurrentFlow);

        public void Restore()
        {
            (Current, _evaluatingFile, _expandingAt, _loader, _mustNotWait) =
                (Evaluator, File, ExpandingAt, Loader, MustNotWait);
            if (DebugFlow is not null || Debugger.CurrentFlow is not null) Debugger.SetFlow(DebugFlow);
        }

        // Runs what comes after as if on the thread that waited, then puts back what the thread it runs on had, which
        // may be other Lispish code that completed the work.
        public Action Carrying(Action next)
        {
            var mine = this;
            return () =>
            {
                var outer = OfThread;
                mine.Restore();
                try
                {
                    next();
                }
                finally
                {
                    outer.Restore();
                }
            };
        }
    }

    // Awaits the task, and runs what comes after as if on the thread that waited, then puts back what the thread it
    // runs on had, which may be other Lispish code that completed the task.
    private readonly struct Resumption(Task task, Evaluator evaluator) : ICriticalNotifyCompletion
    {
        public Resumption GetAwaiter() => this;
        public bool IsCompleted => task.IsCompleted;
        public void GetResult() => task.GetAwaiter().GetResult();
        public void OnCompleted(Action next) => task.GetAwaiter().OnCompleted(Carrying(next));
        public void UnsafeOnCompleted(Action next) => task.GetAwaiter().UnsafeOnCompleted(Carrying(next));

        private Action Carrying(Action next) => ThreadState.Of(evaluator).Carrying(next);
    }

    private readonly struct CarriedResult<T>(ValueTask<T> work, Evaluator evaluator) : ICriticalNotifyCompletion
    {
        public CarriedResult<T> GetAwaiter() => this;
        public bool IsCompleted => work.IsCompleted;
        public T GetResult() => work.GetAwaiter().GetResult();
        public void OnCompleted(Action next) => work.GetAwaiter().OnCompleted(ThreadState.Of(evaluator).Carrying(next));
        public void UnsafeOnCompleted(Action next) => work.GetAwaiter().UnsafeOnCompleted(ThreadState.Of(evaluator).Carrying(next));
    }

    private readonly struct CarriedWork(ValueTask work, Evaluator evaluator) : ICriticalNotifyCompletion
    {
        public CarriedWork GetAwaiter() => this;
        public bool IsCompleted => work.IsCompleted;
        public void GetResult() => work.GetAwaiter().GetResult();
        public void OnCompleted(Action next) => work.GetAwaiter().OnCompleted(ThreadState.Of(evaluator).Carrying(next));
        public void UnsafeOnCompleted(Action next) => work.GetAwaiter().UnsafeOnCompleted(ThreadState.Of(evaluator).Carrying(next));
    }

    internal static Task? TaskOf(SExprBase value)
    {
        if (value is not DotNetObject { Value: var awaited }) return null;
        return TaskSight.Look(awaited) switch
        {
            Task task => task,
            ValueTask task => task.AsTask(),
            _ when awaited.GetType() is { IsGenericType: true } type
                && type.GetGenericTypeDefinition() == typeof(ValueTask<>) =>
                DotNet.AsTask(awaited),
            _ => null
        };
    }

    // A task with no result may still be a Task<T>, of a type that is private to .NET.
    internal static SExprBase ResultOf(Task task)
    {
        for (var type = task.GetType(); type is not null; type = type.BaseType)
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
                return type.GetGenericArguments()[0].FullName != "System.Threading.Tasks.VoidTaskResult"
                    ? DotNet.ToLispish(DotNet.ResultOfTask(task, type))
                    : NilValue.Instance;
        return NilValue.Instance;
    }

    private bool IsSpecialForm(SExprBase head, Environment env) =>
        head is Symbol { Package: null } symbol && _forms.Find(symbol) is { } form
        && (form.Redefinable != Redefinition.ByProgram || !IsRedefined(form, symbol, env));

    private bool Awaits(List code, Environment env)
    {
        var generation = Volatile.Read(ref _macroGeneration);
        if (PerEvaluator<List, Awaiting>.TryGet(code, this, out var known) && known.Generation == generation) return known.Value;

        var found = MentionsAwaitExpanded(code, env, orUsing: true);
        PerEvaluator<List, Awaiting>.Set(code, this, new Awaiting(found, generation));
        return found;
    }

    // Expands macros for code that is, or is not, evaluated by EvalAsync.
    private static T ForAsync<T>(bool forAsync, Func<T> expand)
    {
        var outer = _expandForAsync;
        _expandForAsync = forAsync;
        try
        {
            return expand();
        }
        finally
        {
            _expandForAsync = outer;
        }
    }

    // (awaits? code) says whether there is an await in the code once its macros are expanded. A macro uses it to choose
    // what to expand to, so the names are looked up where the macro was called. In code that EvalAsync runs, a using or
    // a load counts too, as either may have to wait.
    private BooleanValue EvalAwaits(IReadOnlyList<SExprBase> args)
    {
        if (args.Count != 1) throw EvalException.Misused("awaits? takes exactly one argument");

        _expansionAsked = true;
        var found = args[0] is List code && MentionsAwaitExpanded(code, _expandingIn ?? _global, orUsing: _expandingForAsync);
        return Boolean(found);
    }

    private bool MentionsAwaitExpanded(SExprBase code, Environment env, bool orUsing) =>
        MentionsAwait(Expanded(code, env, orUsing), orUsing);

    private SExprBase Expanded(SExprBase code, Environment env, bool orUsing)
    {
        try
        {
            return ForAsync(orUsing, () => ExpandAll(code, env, ImmutableHashSet<string>.Empty, 0));
        }
        catch (EvalException) // evaluating it will report this, if it gets that far
        {
        }

        // Not in the catch, which runs on top of the stack that may have run out.
        return code;
    }

    // Whether there is an await in the code itself, rather than in data or in a function written in it.
    private bool MentionsAwait(SExprBase code, bool orUsing = true) => AwaitIn(code, orUsing) is not null;

    // The first of them; with orUsing, what else may have to wait counts too.
    private SExprBase? AwaitIn(SExprBase code, bool orUsing)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("The code is nested too deeply", code.Position);
        switch (code)
        {
            case VectorValue vector: return FirstAwaitIn(vector.Items, orUsing);
            case SetValue set: return FirstAwaitIn(set.Items, orUsing);
            case MapValue map: return FirstAwaitIn(map.Items.SelectMany(e => new[] { e.Key, e.Value }), orUsing);
        }

        if (code is not List { IsEmpty: false } list) return null;

        if (list.First is Symbol head)
        {
            // load is a function, so has no descriptor to say that it may have to wait.
            if (head.Name == "await" || orUsing && head.Name == "load") return list;
            if (_forms.Find(head) is { } form)
            {
                if (orUsing && form.MayWait) return list;
                // A program's own function of the name may be what is called, and takes each argument as a value.
                if (form.Redefinable is not (Redefinition.ByAnyBinding or Redefinition.ByProgram))
                    return PartsAwait(list, 1, PartMatcher.ForForm(form.PartsOf(list)), orUsing, exceptValues: false);
            }
        }

        return FirstAwaitIn(list, orUsing);
    }

    private SExprBase? FirstAwaitIn(IEnumerable<SExprBase> items, bool orUsing)
    {
        foreach (var item in items)
            if (AwaitIn(item, orUsing) is { } found)
                return found;
        return null;
    }

    // The same for the parts of a form from the given one on. What is a value may be left out of the question.
    private SExprBase? PartsAwait(List code, int from, PartMatcher matcher, bool orUsing, bool exceptValues)
    {
        var index = 0;
        foreach (var item in code)
        {
            if (index++ < from) continue;
            var part = matcher.Next(item);
            SExprBase? found;
            if (part.Parts is not null && item is List { IsEmpty: false } group)
            {
                var (inside, first) = PartMatcher.ForGroup(part);
                found = PartsAwait(group, first, inside, orUsing, exceptValues);
            }
            else
                found = part.Special switch
                {
                    PartSpecial.Template => UnquotedAwait(item, orUsing),
                    PartSpecial.NameOrValue => !exceptValues && item is List ? AwaitIn(item, orUsing) : null,
                    _ => part.Role switch
                    {
                        PartRole.Data or PartRole.Binds => null,
                        PartRole.Code when part.IsDeferred => null,
                        PartRole.Value when exceptValues => null,
                        _ => AwaitIn(item, orUsing)
                    }
                };
            if (found is not null) return found;
        }

        return null;
    }

    private SExprBase? UnquotedAwait(SExprBase template, bool orUsing)
    {
        if (template is not List { IsEmpty: false } list) return null;
        if (list.First is Symbol { Name: "unquote" or "unquote-splicing" }) return FirstAwaitIn(list.Rest, orUsing);
        foreach (var item in list)
            if (UnquotedAwait(item, orUsing) is { } found)
                return found;
        return null;
    }
}
