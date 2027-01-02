using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using P = Lispish.CoreFormParts;

namespace Lispish;

// (async-lambda (parameter...) body...) makes a function that gives a .NET task when it is called, and in whose body
// (await task) waits for a task without blocking the thread. define-async, in lib/core, names one.
//
// There are two ways to evaluate. Code that may have to wait once its macros are expanded, for an await, a using or a
// recur in an async function, is evaluated by EvalAsync, which can be suspended. Everything else is evaluated by Eval as anywhere else, so it costs no more here.
public sealed partial class Evaluator
{
    // Whether a list has an await in it, which means expanding its macros to find out, so is remembered. A macro that
    // is defined later may change the answer.
    private int _macroGeneration;

    private sealed record Awaiting(bool Value, int Generation, bool? RecurWaits);

    // The await that a form cannot wait for, if it has one, which is remembered for the same reason.
    private sealed record Refusing(SExprBase? Await, int Generation, bool? RecurWaits);

    /// <summary>
    /// What is told of an error in an async function given to a delegate that returns nothing, as there is no task for
    /// it to be in. It is written to standard error unless this is set.
    /// </summary>
    public Action<Exception> UnhandledAsyncError { get; set; } =
        error => Console.Error.WriteLine($"Unhandled error in an async function:\n{DiagnosticRenderer.Render(error, DiagnosticRenderer.ColorsStandardError)}");

    // It is a built-in as far as the rest of the evaluator is concerned: calling it starts the closure.
    internal BuiltinFunction AsyncFunction(ClosureValue written, bool awaitsResult = false)
    {
        var closure = written.IsAsync ? written : written with { IsAsync = true };
        return new(closure.Name ?? "function", (args, at) => StartAsync(closure, args, at, null, awaitsResult))
        {
            Async = closure,
            Start = (args, at, call) => StartAsync(closure, args, at, call, awaitsResult)
        };
    }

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
        RefuseInTransaction(closure.Name is { } named && !named.StartsWith('%') ? named : "an async function", at);
        var scope = Bind(closure, [..args], at, call, givesArguments: true);
        var outer = (Current, _evaluatingFile, _loader);
        // Each call is an evaluation of its own, so that two that require a file are not taken for a circle.
        (Current, _loader) = (this, Loading.CalledBy(_loader));
        try
        {
            // The depth is that of the thread's stack, so the call only counts until it first has to wait.
            EnterCall(at);
            // The function has a line of control of its own, which carries on after this call has returned.
            var caller = Debugger?.BeginAsync(closure, args, call);
            try
            {
                return new DotNetObject(RunAsync(closure, scope, awaitsResult, at));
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
    private async Task<object?> RunAsync(ClosureValue closure, Environment scope, bool awaitsResult, SourcePosition at)
    {
        var flow = Debugger.CurrentFlow; // that of this call, which began it
        try
        {
            var last = await Carry(EvalAllButLastAsync(closure.Body, scope));
            var expected = new Promised();
            if (closure.Returns is not null) Expect(ref expected.Latest, closure, scope, at);
            var result = await Carry(EvalAsync(last, scope, tail: true, expected));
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

            if (expected.Latest is { } pending) result = CheckResults(pending, result);

            // A task that is the result is only passed on, to whatever awaits this one.
            // A record stays itself, so that no class is made where only Lispish awaits it.
            return result is DotNetObject passed ? passed.Value : result is RecordValue ? result : DotNet.Natural(result);
        }
        finally
        {
            Debugger?.EndFlow(flow);
        }
    }

    // Eval for code that may await. It loops in the same way for what is in tail position. "tail" says that the result
    // is that of an async function, so that awaiting a call of another can carry on with its body, and async tail calls
    // use neither stack nor a chain of tasks.
    private async ValueTask<SExprBase> EvalAsync(SExprBase expr, Environment env, bool tail,
        Promised? expected = null)
    {
        var expansions = 0; // since a function was last called
        (string Name, SourcePosition At, bool BuiltIn)? expanded = null;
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
                if (Meaning(head, env) is { } form)
                {
                    form.Check?.Invoke(new EvalContext(this, env), list);
                    form.CheckNames?.Invoke(list);
                    if (form.Native is { } native)
                    {
                        RefuseAwaits(list, form, env);
                        return await Carry(RunNativeAsync(native, list, env));
                    }

                    if (form.Waiter is { } waiter && waiter.Waits(list))
                    {
                        if (waiter.PlacesErrors(list)) calledAt = list.Position;
                        var progress = new Progress();
                        var wait = waiter.Begin(this, list, tail, ref env, ref progress);
                        while (wait.Next >= Wait.Kind.For)
                        {
                            var value = (SExprBase)NilValue.Instance;
                            try
                            {
                                switch (wait.Next)
                                {
                                    case Wait.Kind.For:
                                        value = await Carry(EvalAsync(wait.Expression, wait.Scope!, tail: false));
                                        break;
                                    case Wait.Kind.Argument:
                                        value = await Carry(EvalArgumentAsync(wait.Expression, wait.Scope!));
                                        break;
                                    case Wait.Kind.Values:
                                        value = await Carry(ResolveValuesAsync(list,
                                            PartMatcher.ForForm(form.PartsOf(list)), 1, wait.Scope!, list.Position));
                                        break;
                                    case Wait.Kind.Yield:
                                        await Carry(YieldTurn());
                                        break;
                                    case Wait.Kind.Task:
                                        await Carry(new ValueTask(wait.Work));
                                        break;
                                }
                            }
                            catch (Exception error) when (waiter.Handles(progress))
                            {
                                wait = waiter.Caught(this, list, error, ref env, ref progress);
                                continue;
                            }

                            wait = waiter.Resume(this, list, value, ref env, ref progress);
                        }

                        switch (wait.Next)
                        {
                            case Wait.Kind.Value:
                                return wait.Expression;
                            case Wait.Kind.Tail:
                                (expr, env) = (wait.Expression, wait.Scope!);
                                continue;
                            case Wait.Kind.Await:
                                return await Carry(AwaitValue(wait.Expression, list));
                            default:
                                var call = wait.Call!;
                                var (callee, args, written) = await Carry(Arguments(wait.Expression, call, wait.Scope!));
                                // One whose result is checked is a task to be looked at, so it is called as any other is.
                                if (callee is BuiltinFunction { Async: { } next } deferred && !ChecksResult(deferred.Held.Value))
                                {
                                    deferred.Deprecated.Value?.Invoke(call.Position);
                                    if (deferred.Held.Value is { } kept)
                                        args = AdmitHeld(kept, args, written, call.Position);
                                    (expr, env) = await Carry(EnterAsync(next, args, call.Position, written));
                                    if (next.Returns is not null) Expect(ref (expected ??= new()).Latest, next, env, call.Position);
                                    expanded = null;
                                    expansions = 0;
                                    continue;
                                }

                                return await Carry(AwaitValue(Apply(callee, args, call.Position, written), list));
                        }
                    }

                    // The simple shapes, which have nothing that an await is refused in. A form that waits by itself is
                    // here only when it is written in a way that it does not, and is taken part by part.
                    switch (form.Waiter is null ? form.Shape : ValueShape.General)
                    {
                        case ValueShape.One when form.ValuesAt < list.Count:
                            return Eval(await Carry(ResolveOneAsync(list, form.ValuesAt, env)), env);
                        case ValueShape.FromOn:
                            return Eval(await Carry(
                                ResolveFromAsync(list, form.ValuesAt, form.ValuesAreArguments, env)), env);
                        case ValueShape.PlaceThenValue when list.Count == 3:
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
                        throw EndlessExpansion(macro.Name, list.Position);
                    expr = ExpandForAsync(macro, list, env);
                    if (macro.Returns is { } returns)
                    {
                        if (expected is null) expr = CheckedExpansion(macro, expr, list);
                        else Expect(ref expected.Latest, macro.Name, returns, macro.Environment, list.Position);
                    }
                    expanded ??= (macro.Name, list.Position, IsBuiltInMacro(macro));
                    continue;
                }

                var (target, arguments, passed) = await Carry(Arguments(evaluated, list, env));
                return (object)target == _load
                    ? await Carry(LoadAsync(arguments, list.Position))
                    : Apply(target, arguments, list.Position, passed);
            }
        }
        catch (EvalException e) when (expanded is { } m && e.Position == m.At && !e.InExpansion && !m.BuiltIn)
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

    // A method of its own, as a lambda in EvalAsync would make it allocate a closure on every entry.
    private SExprBase ExpandForAsync(MacroValue macro, List list, Environment env)
    {
        using var expanding = new Expanding(true);
        return Expand(macro, list, env);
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

    // Refuses an await written where the form would not have it waited for, before anything is evaluated.
    internal void RefuseAwaits(List form, SpecialForm descriptor, Environment env)
    {
        if (!descriptor.MayRefuseAwait) return;

        var generation = Generation;
        if (!PerEvaluator<List, Refusing>.TryGet(form, this, out var known) || known.Generation != generation
            || known.RecurWaits is { } waited && waited != RecurWaits(env))
        {
            var outer = _metRecur;
            _metRecur = false;
            ImmutableHashSet<string>? bound = null;
            var refused = Expanded(form, env, orUsing: false) is List code
                ? PartsAwait(PartWalk.Of(code, descriptor), env, orUsing: false, exceptValues: true, ref bound)
                : null;
            known = new Refusing(refused, generation, _metRecur ? RecurWaits(env) : null);
            _metRecur |= outer;
            PerEvaluator<List, Refusing>.Set(form, this, known);
        }

        if (known.Await is { } found) throw CannotAwaitThere(form, descriptor, found.Position);
    }

    private static EvalException CannotAwaitThere(List form, SpecialForm descriptor, SourcePosition refused)
    {
        var name = ((Symbol)form.First).Name;
        // A transaction cannot be picked up again after a wait, which is not something still to be done.
        if (name == "dosync") return IsRecurAt(form, refused) ? RecurInTransaction(refused) : AwaitInTransaction(form, refused);
        return new EvalException($"await is not supported inside {name} yet", form.Position)
        {
            // One that a macro made is not underlined, as it is not written here.
            Explain = at => new Diagnostic("Cannot await here")
            {
                Primary = new Label(Underlined(form, refused, at),
                    $"{name} cannot wait for this"),
                // What a native form runs itself it may run many times, or not at all.
                Hint = descriptor.Native is not null
                    ? $"{name} decides when this runs, and how often, so it cannot wait here. If the result is the same "
                      + $"each time, await it before the {name} and use its name. If not, write the loop or the choice "
                      + "as a defn-async function of your own."
                    : $"Await it before the {name}, and use the name of the result: (let [result (await ...)] ...)."
            }
        };
    }

    // recur in an async function waits, so is found with the awaits.
    private static bool IsRecurAt(List code, SourcePosition at)
    {
        if (code is { IsEmpty: false, First: Symbol { Name: "recur" } } && code.Position == at) return true;
        foreach (var item in code)
            if (BindingList.Items(item) is { } list && IsRecurAt(list, at))
                return true;
        return false;
    }

    private static EvalException AwaitInTransaction(List form, SourcePosition refused) =>
        new("dosync: a transaction cannot wait", form.Position)
        {
            Explain = at => new Diagnostic("Waiting in a transaction")
            {
                Primary = new Label(Underlined(form, refused, at), "a transaction cannot wait for this"),
                Hint = "Await it before the dosync, and use the name of the result: (let [result (await ...)] (dosync ...))."
            }
        };

    // Where to underline in a form: the part at fault, if it is written there.
    private static SourcePosition Underlined(List form, SourcePosition refused, SourcePosition at)
    {
        return refused.IsKnown && refused != at && IsWrittenIn(form, refused) ? refused : default;

        static bool IsWrittenIn(List code, SourcePosition at)
        {
            if (code.Position == at) return true;
            foreach (var item in code)
                if (BindingList.Items(item) is { } list && IsWrittenIn(list, at))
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
        var writing = native.Match(form, env);
        var values = new SExprBase[writing.Values.Count];
        for (var i = 0; i < values.Length; i++)
            values[i] = await Carry(EvalAsync(writing.Values[i].Code, env, tail: false));
        var step = native.Run(new EvalContext(this, env), form, writing, values);
        return step.Scope is null ? step.Expression : Eval(step.Expression, Unsafe.As<Environment>(step.Scope));
    }

    // What evaluates to itself is left, as a keyword that says what follows it must be.
    private static bool MayBeResolved(SExprBase item, FormPart part) =>
        (item is Symbol or List || item is VectorValue && part.IsBindingList || IsLiteral(item))
        && (BindingList.Group(part, item) is { IsEmpty: false }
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
        if (BindingList.Group(part, item) is { } group) return ResolveGroupAsync(item, group, part, at, env);

        if (part.Special == PartSpecial.Place) return ResolvePlaceAsync((List)item, part, at, env);
        return part.GivenToMember ? EvalArgumentAsync(item, env) : EvalAsync(item, env, tail: false);
    }

    // What was written as a vector is given back as one, as the form refuses a list where it binds names.
    private async ValueTask<SExprBase> ResolveGroupAsync(
        SExprBase written, List group, FormPart part, SourcePosition at, Environment env)
    {
        var (matcher, from) = PartMatcher.ForGroup(part);
        var resolved = await Carry(ResolveValuesAsync(group, matcher, from, env, at));
        if (ReferenceEquals(resolved, group)) return written;
        return written is VectorValue ? BindingList.Vector((List)resolved, written.Position) : resolved;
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

    // An argument of a .NET member, as EvalArgument gives it: a cast also says which type the member is given.
    private async ValueTask<SExprBase> EvalArgumentAsync(SExprBase argument, Environment env)
    {
        if (argument is not List && !IsLiteral(argument) || !Awaits(argument, env)) return EvalArgument(argument, env);

        var code = ExpandWholeForAsync(argument, env);
        return code is List { Count: 3 } cast && ConversionOf(cast, env) is { } conversion
            ? conversion.Convert(new EvalContext(this, env), (List)await Carry(ResolveOneAsync(cast, 2, env)))
            : await Carry(EvalAsync(code, env, tail: false));
    }

    // The head of code that gives a value, which there is no need to make each time.
    private static readonly Symbol Quote = new("quote");

    // Code that evaluates to the value, placed where what gave it was written.
    private static SExprBase Resolved(SExprBase value, SExprBase written) =>
        value is Symbol or List { IsEmpty: false } || IsLiteral(value) ? LiteralAt(value, written) : value;

    // Code that evaluates to the value, placed where the expression it came from was, for an error that blames it.
    internal static List LiteralAt(SExprBase value, SExprBase written) =>
        List.Cons(Quote, new List(value), written.Position);

    internal static List Rebuild(SExprBase[] items, SourcePosition at) =>
        List.Cons(items[0], new List(items[1..]), at);

    // The function a call makes, with apply replaced by what it describes, and its arguments. Written is the call, if
    // the arguments are still those written in it.
    private async ValueTask<(SExprBase Function, SExprBase[] Args, List? Written)> Arguments(
        SExprBase callee, List call, Environment env)
    {
        if (!IsCallable(callee))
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
        var scope = Bind(closure, args, at, call, givesArguments: true);
        Debugger?.Replace(closure, args);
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
        var task = value is AgentCell agent ? AgentsDone("await", [agent], at)
            : TaskOf(value) ?? throw NotATask(value, form);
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
            new(evaluator, _evaluatingFile, Evaluator.ExpandingAt, _loader, _mustNotWait, Debugger.CurrentFlow);

        public static ThreadState OfThread =>
            new(Current, _evaluatingFile, Evaluator.ExpandingAt, _loader, _mustNotWait, Debugger.CurrentFlow);

        public void Restore()
        {
            (Current, _evaluatingFile, Evaluator.ExpandingAt, _loader, _mustNotWait) =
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

    // Changes when what was found in code may no longer hold: a macro has changed, or a special form's name been bound.
    private int Generation => Volatile.Read(ref _macroGeneration) + _boundForms.Version;

    private bool Awaits(SExprBase code, Environment env)
    {
        var generation = Generation;
        if (PerEvaluator<SExprBase, Awaiting>.TryGet(code, this, out var known) && known.Generation == generation
            && (known.RecurWaits is not { } waited || waited == RecurWaits(env)))
            return known.Value;

        var outer = _metRecur;
        _metRecur = false;
        var found = MentionsAwaitExpanded(code, env, orUsing: true);
        PerEvaluator<SExprBase, Awaiting>.Set(code, this,
            new Awaiting(found, generation, _metRecur ? RecurWaits(env) : null));
        _metRecur |= outer;
        return found;
    }

    // Says, until disposed of, whether the macros being expanded are for code that EvalAsync runs.
    private readonly ref struct Expanding
    {
        private readonly bool _outer;

        public Expanding(bool forAsync)
        {
            _outer = _expandForAsync;
            _expandForAsync = forAsync;
        }

        public void Dispose() => _expandForAsync = _outer;
    }

    // ExpandWhole for such code, which an await does each time, and so without a closure to allocate.
    internal SExprBase ExpandWholeForAsync(SExprBase code, Environment env)
    {
        using var expanding = new Expanding(true);
        return ExpandWhole(code, env);
    }

    // (awaits? code) says whether there is an await in the code once its macros are expanded. A macro uses it to choose
    // what to expand to, so the names are looked up where the macro was called. In code that EvalAsync runs, a using or
    // a load counts too, as either may have to wait.
    private BooleanValue EvalAwaits(IReadOnlyList<SExprBase> args)
    {
        if (args.Count != 1) throw EvalException.Misused("awaits? takes exactly one argument");

        _expansionAsked = true;
        var found = MentionsAwaitExpanded(args[0], _expandingIn ?? _global, orUsing: _expandingForAsync);
        return Boolean(found);
    }

    private bool MentionsAwaitExpanded(SExprBase code, Environment env, bool orUsing) =>
        MentionsAwait(Expanded(code, env, orUsing), env, orUsing);

    private SExprBase Expanded(SExprBase code, Environment env, bool orUsing)
    {
        var outer = _expandingToLook;
        _expandingToLook = true;
        try
        {
            using var expanding = new Expanding(orUsing);
            return ExpandAll(code, env, ImmutableHashSet<string>.Empty, 0);
        }
        catch (EvalException) // evaluating it will report this, if it gets that far
        {
        }
        finally
        {
            _expandingToLook = outer;
        }

        // Not in the catch, which runs on top of the stack that may have run out.
        return code;
    }

    // Whether there is an await in the code itself, rather than in data or in a function written in it.
    internal bool MentionsAwait(SExprBase code, Environment env, bool orUsing = true) =>
        AwaitIn(code, env, orUsing) is not null;

    // The first of them; with orUsing, what else may have to wait counts too. The code has not run, so bound is what it
    // binds around the part being looked at and env does not have yet, of the names that hide a form. It is null where
    // there are none, as is usual.
    private SExprBase? AwaitIn(SExprBase code, Environment env, bool orUsing, ImmutableHashSet<string>? bound = null)
    {
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("The code is nested too deeply", code.Position);
        if (IsLiteral(code)) return FirstAwaitIn(ItemsIn(code), env, orUsing, bound);

        if (code is not List { IsEmpty: false } list) return null;

        if (list.First is Symbol head)
        {
            // load is a function, so has no descriptor to say that it may have to wait.
            if (Is(head, "await") || orUsing && Is(head, "load")) return list;
            // Anything else bound to a form's name is called, and takes each argument as a value.
            if (Meaning(head, env, bound) is { } form)
            {
                if (orUsing && form.MayWait) return list;
                if (form.Waiter is RecurForm)
                {
                    _metRecur = true;
                    if (RecurWaits(env)) return list;
                }

                var inside = bound;
                return PartsAwait(PartWalk.Of(list, form), env, orUsing, exceptValues: false, ref inside);
            }
        }

        return FirstAwaitIn(list, env, orUsing, bound);
    }

    private SExprBase? FirstAwaitIn(
        IEnumerable<SExprBase> items, Environment env, bool orUsing, ImmutableHashSet<string>? bound)
    {
        foreach (var item in items)
        {
            if (AwaitIn(item, env, orUsing, bound) is { } found) return found;
            bound = HidingAfter(item, bound);
        }

        return null;
    }

    // What is bound once the names are.
    private ImmutableHashSet<string>? Hiding(ImmutableHashSet<string>? bound, SExprBase names)
    {
        foreach (var name in NamesIn(names))
            if (_forms.Find(name) is not null)
                bound = (bound ?? ImmutableHashSet<string>.Empty).Add(name);
        return bound;
    }

    // What is bound for the code that follows an item of a body, which may have defined a name.
    private ImmutableHashSet<string>? HidingAfter(SExprBase item, ImmutableHashSet<string>? bound) =>
        item is List { Count: >= 2, First: Symbol head } definition
        && head.Package is null && (Is(head, "defmacro") || DefinitionHeads.IsDefinition(Unprefixed(head.Name)))
            ? Hiding(bound, definition[1] is List { IsEmpty: false } function ? function.First : definition[1])
            : bound;

    // The same for the parts of a form. What is a value may be left out of the question. What a part binds is bound for
    // those after it, as when macros are expanded.
    private SExprBase? PartsAwait(
        PartWalk parts, Environment env, bool orUsing, bool exceptValues, ref ImmutableHashSet<string>? bound)
    {
        var outer = bound; // what a value that is evaluated before the form is run sees
        foreach (var node in parts)
        {
            var (_, item, part, name) = node;
            // Only a function sees the name that it is being bound to.
            if (name is not null && MakesFunction(item, env, bound)) bound = Hiding(bound, name);
            var seen = part is { Role: PartRole.Value, ByForm: false, Parts: null } ? outer : bound;
            SExprBase? found;
            if (node.TryGroup(out var members))
            {
                var inside = bound;
                found = PartsAwait(members, env, orUsing, exceptValues, ref inside);
                if (part.PassesOnBinds) bound = inside;
                if (part.Role == PartRole.Binds) bound = Hiding(bound, item);
            }
            else
            {
                if (part.Role == PartRole.Binds && part.Special == PartSpecial.None) bound = Hiding(bound, item);
                found = part.Special switch
                {
                    PartSpecial.Template => UnquotedAwait(item, env, orUsing, seen),
                    PartSpecial.NameOrValue => !exceptValues && item is List ? AwaitIn(item, env, orUsing, seen) : null,
                    _ => part.Role switch
                    {
                        PartRole.Data or PartRole.Binds => null,
                        PartRole.Code when part.IsDeferred => null,
                        PartRole.Value when exceptValues => null,
                        _ => AwaitIn(item, env, orUsing, seen)
                    }
                };
            }

            if (found is not null) return found;
            bound = HidingAfter(item, bound);
            if (name is not null) bound = Hiding(bound, name);
        }

        return null;
    }

    private SExprBase? UnquotedAwait(SExprBase template, Environment env, bool orUsing, ImmutableHashSet<string>? bound)
    {
        if (template is not List { IsEmpty: false } list) return null;
        if (Is(list.First, "unquote") || Is(list.First, "unquote-splicing")) return FirstAwaitIn(list.Rest, env, orUsing, bound);
        foreach (var item in list)
            if (UnquotedAwait(item, env, orUsing, bound) is { } found)
                return found;
        return null;
    }
}
