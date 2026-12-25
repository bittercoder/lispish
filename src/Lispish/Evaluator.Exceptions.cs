using System.Reflection;
using System.Runtime.ExceptionServices;
using P = Lispish.CoreFormParts;

namespace Lispish;

// (try body... (catch pattern name [:when test] body...)... (finally body...)) and (throw exception). A pattern is an
// exception type, a type with the values some of its properties must have, as in (Type :Property value...), or
// (or pattern...) of those.
public sealed partial class Evaluator
{
    private static Dictionary<string, SpecialForm> ExceptionForms => new()
    {
        ["try"] = new("(try body... (catch pattern name [:when test] body...)... (finally body...))", "Evaluates the body, and if it throws, the body of the first catch whose pattern fits. A finally is evaluated however the body is left.") { Kernel = new TryForm(), Example = "(try (risky) (catch System.Exception e (.Message e)))", Parts = [P.Catch, P.Finally, FormPart.Code("[body...]")], Arity = Arity.Unchecked },
        ["throw"] = new("(throw exception)", "Throws an exception.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalThrow(form, context.KernelScope)), Example = "(throw (new System.InvalidOperationException \"no stock\"))", WrittenParts = ["exception"], Parts = [P.Value("exception")] }
    };

    private sealed record Catch(SExprBase Pattern, Symbol Name, SExprBase? When, List Body);

    /// <summary>
    /// try, whose clauses are read and checked before any of it runs. Nothing in it is in tail position, as the clauses
    /// have still to apply.
    /// </summary>
    internal sealed class TryForm : KernelForm
    {
        public override Step Evaluate(EvalContext context, List form)
        {
            var (evaluator, env) = Reach(context);
            var (body, catches, final) = Reading(form, env, evaluator.ReadTry);
            try
            {
                return Step.Value(evaluator.EvalBody(body, env));
            }
            catch (Exception error) when (evaluator.MayCatch(catches, error, env))
            {
                var exception = Thrown(error);
                foreach (var clause in catches)
                {
                    if (!evaluator.Matches(clause.Pattern, exception, env)) continue;
                    var scope = CatchScope(clause, exception, env);
                    if (clause.When is not null && !IsTruthy(evaluator.Eval(clause.When, scope))) continue;
                    try
                    {
                        return Step.Value(evaluator.EvalBody(clause.Body, scope));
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
                evaluator.EvalBody(final, env);
            }
        }

        // Where one that waits has got to.
        private enum Phase
        {
            Body,
            When,
            Clause,
            Finally
        }

        private sealed class Trying(List body, IReadOnlyList<Catch> catches, List final)
        {
            public readonly IReadOnlyList<Catch> Catches = catches;
            public readonly List Final = final;
            public Phase Phase;
            public List Left = body; // of the body, clause or finally that is running, from what is waited for
            public SExprBase Result = NilValue.Instance;
            public ExceptionDispatchInfo? Failed; // to be thrown once the finally has run

            // What the body raised, while the clauses are tried against it.
            public Exception? Error;
            public int Clause;
            public Environment? Scope;
        }

        public override Wait Begin(Evaluator evaluator, List form, ref Environment env, ref Progress progress)
        {
            var (body, catches, final) = Reading(form, env, evaluator.ReadTry);
            // Patterns are matched without waiting.
            foreach (var clause in catches)
                if (evaluator.MentionsAwait(clause.Pattern))
                    throw new EvalException("await cannot be used in a catch pattern", clause.Pattern.Position);

            var trying = new Trying(body, catches, final);
            progress.State = trying;
            return body.IsEmpty ? Leave(trying, env) : Wait.For(body.First, env);
        }

        public override Wait Resume(
            Evaluator evaluator, List form, SExprBase value, ref Environment env, ref Progress progress)
        {
            var trying = (Trying)progress.State!;
            if (trying.Phase == Phase.When)
            {
                if (IsTruthy(value)) return Run(trying, trying.Catches[trying.Clause].Body, env);
                return Match(evaluator, trying, trying.Clause + 1, env);
            }

            trying.Left = trying.Left.Rest;
            if (!trying.Left.IsEmpty)
                return Wait.For(trying.Left.First, trying.Phase == Phase.Clause ? trying.Scope! : env);
            if (trying.Phase == Phase.Finally) return End(trying);

            trying.Result = value;
            return Leave(trying, env);
        }

        // What a finally raises takes the place of whatever was on its way out.
        public override bool Handles(in Progress progress) => ((Trying)progress.State!).Phase != Phase.Finally;

        public override Wait Caught(
            Evaluator evaluator, List form, Exception error, ref Environment env, ref Progress progress)
        {
            var trying = (Trying)progress.State!;
            if (trying.Phase == Phase.Body && evaluator.MayCatch(trying.Catches, error, env))
            {
                trying.Error = error;
                return Match(evaluator, trying, 0, env);
            }

            if (trying.Phase == Phase.Clause && error is EvalException again) again.LeavingCatch(Thrown(trying.Error!));
            return Fail(trying, error, env);
        }

        // Carries on with the first clause from the given one that is for what was thrown, which leaves its "when" to be
        // asked. What goes wrong in trying them is an error of the try's, and the finally still runs.
        private static Wait Match(Evaluator evaluator, Trying trying, int from, Environment env)
        {
            try
            {
                var exception = Thrown(trying.Error!);
                for (var i = from; i < trying.Catches.Count; i++)
                {
                    var clause = trying.Catches[i];
                    if (!evaluator.Matches(clause.Pattern, exception, env)) continue;
                    trying.Scope = CatchScope(clause, exception, env);
                    if (clause.When is null) return Run(trying, clause.Body, env);

                    (trying.Phase, trying.Clause) = (Phase.When, i);
                    return Wait.For(clause.When, trying.Scope);
                }
            }
            catch (Exception error)
            {
                return Fail(trying, error, env);
            }

            return Fail(trying, trying.Error!, env);
        }

        // Runs the body of the clause that is for what was thrown.
        private static Wait Run(Trying trying, List body, Environment env)
        {
            (trying.Phase, trying.Left) = (Phase.Clause, body);
            return body.IsEmpty ? Leave(trying, env) : Wait.For(body.First, trying.Scope!);
        }

        private static Wait Fail(Trying trying, Exception error, Environment env)
        {
            trying.Failed = ExceptionDispatchInfo.Capture(error);
            return Leave(trying, env);
        }

        private static Wait Leave(Trying trying, Environment env)
        {
            (trying.Phase, trying.Left) = (Phase.Finally, trying.Final);
            return trying.Final.IsEmpty ? End(trying) : Wait.For(trying.Final.First, env);
        }

        private static Wait End(Trying trying)
        {
            trying.Failed?.Throw();
            return Wait.Value(trying.Result);
        }
    }

    // Whether any clause is for the type of what was thrown. An error that none is for is left to go on by itself: to
    // catch and throw it again in every try it passes makes .NET walk the stack each time, which is quadratic in deep
    // recursion. This is asked before inner finally blocks have run, so it must not run Lispish code.
    private bool MayCatch(IReadOnlyList<Catch> catches, Exception error, Environment env)
    {
        // The end of a process is not an error for the code in it to handle, though it can clean up after it.
        if (catches.Count == 0 || ProcessSystem.CannotBeCaught(error)) return false;
        var exception = Thrown(error);
        foreach (var clause in catches)
            if (MatchesType(clause.Pattern, exception, env)) return true;
        return false;
    }

    private bool MatchesType(SExprBase pattern, Exception exception, Environment env)
    {
        if (pattern is List { IsEmpty: false, First: Symbol { Name: "or" } } either)
            return either.Rest.Any(inner => MatchesType(inner, exception, env));

        var symbol = (Symbol)(pattern is List list ? list.First : pattern);
        var type = DotNet.FindType(ExpandAliases(symbol.Name, symbol.Home ?? env), symbol.Position);
        // A return on its way out of a loop is not an error, so a catch of errors in the loop leaves it be.
        return type.IsInstanceOfType(exception)
               && (exception is not ControlTransfer || typeof(ControlTransfer).IsAssignableFrom(type));
    }

    // What .NET threw, if that is what happened, and otherwise the error from Lispish itself.
    private static Exception Thrown(Exception error) => error is EvalException { InnerException: { } cause } ? cause : error;

    private static Environment CatchScope(Catch clause, Exception exception, Environment env)
    {
        var scope = new Environment(env);
        scope.Define(clause.Name.Name, new DotNetObject(exception));
        return scope;
    }

    private SExprBase EvalBody(List body, Environment env)
    {
        SExprBase result = NilValue.Instance;
        foreach (var expression in body) result = Eval(expression, env);
        return result;
    }

    // Splits a try into its body, its catch clauses and what its finally does, checking the clauses before any run.
    private (List Body, IReadOnlyList<Catch> Catches, List Final) ReadTry(List form, Environment env)
    {
        var body = new System.Collections.Generic.List<SExprBase>();
        var catches = new System.Collections.Generic.List<Catch>();
        List? final = null;

        foreach (var item in form.Rest)
        {
            var head = item is List { IsEmpty: false, First: Symbol { Package: null } symbol } ? symbol.Name : null;
            if (final is not null || catches.Count > 0 && head is not ("catch" or "finally"))
                throw new EvalException("Only catch and finally clauses can follow a catch", item.Position);

            if (head == "finally") final = ((List)item).Rest;
            else if (head == "catch") catches.Add(ReadCatch((List)item, env));
            else body.Add(item);
        }

        return (new List(body.ToArray()), catches, final ?? List.Empty);
    }

    private Catch ReadCatch(List clause, Environment env)
    {
        if (clause.Count < 3 || clause[2] is not Symbol { Package: null } name)
        {
            // The usual mistake is to leave out the type, so the name is where the type should be.
            var (wrong, label) = clause.Count < 3 ? (null, null)
                : clause[1] is Symbol { Name: var type } && type.Contains('.') ? (clause[2], "this is not a name")
                : (clause[1], "catch needs a type here, then a name");
            throw Misshapen("catch expects (catch pattern name body...)", clause, wrong, label);
        }

        RequireBindable(name);
        CheckExceptionPattern(clause[1], env);
        var body = clause.Rest.Rest.Rest;
        if (body is { IsEmpty: false, First: KeywordValue { Name: "when" } } && !body.Rest.IsEmpty)
            return new Catch(clause[1], name, body.Rest.First, body.Rest.Rest);
        return new Catch(clause[1], name, null, body);
    }

    private void CheckExceptionPattern(SExprBase pattern, Environment env)
    {
        if (pattern is List { IsEmpty: false, First: Symbol { Package: null, Name: "or" } } either)
        {
            foreach (var inner in either.Rest) CheckExceptionPattern(inner, env);
            return;
        }

        var (name, properties) = pattern is List { IsEmpty: false } list ? (list.First, list.Rest) : (pattern, List.Empty);
        if (name is not Symbol { Package: null } symbol || properties.Count % 2 != 0)
            throw Misshapen("catch expects a pattern: Type, (Type :Property value...) or (or pattern...)",
                new List(new Symbol("catch"), pattern) { Position = pattern.Position }, pattern, "this is not a pattern");

        Type type;
        try
        {
            type = DotNet.FindType(ExpandAliases(symbol.Name, symbol.Home ?? env), symbol.Position);
        }
        catch (EvalException e)
        {
            e = InCatch(e, symbol);
            throw e;
        }

        if (!typeof(Exception).IsAssignableFrom(type))
            throw new EvalException($"{DotNet.NameOf(type)} is not a type of exception", symbol.Position);
    }

    private bool Matches(SExprBase pattern, Exception exception, Environment env)
    {
        if (pattern is List { IsEmpty: false, First: Symbol { Name: "or" } } either)
            return either.Rest.Any(inner => Matches(inner, exception, env));
        if (!MatchesType(pattern, exception, env)) return false;

        var (name, properties) = pattern is List list ? (list.First, list.Rest) : (pattern, List.Empty);
        var symbol = (Symbol)name;
        var type = DotNet.FindType(ExpandAliases(symbol.Name, symbol.Home ?? env), name.Position);
        for (; !properties.IsEmpty; properties = properties.Rest.Rest)
        {
            if (properties.First is not KeywordValue property)
                throw new EvalException(
                    $"catch: expected a property such as :Message, got {properties.First.ToSyntax()}",
                    properties.First.Position);
            if (!DotNet.TryReadMember(exception, type, property.Name, out var actual))
                throw new EvalException(
                    $"{DotNet.NameOf(type)} has no property or field named {property.Name}", property.Position);
            if (!Sequences.AreEqual(actual, Eval(properties.Rest.First, env))) return false;
        }

        return true;
    }

    // (throw exception) throws a .NET exception, which keeps its identity for whatever catches it.
    private SExprBase EvalThrow(List form, Environment env)
    {
        if (form.Count != 2) throw BadForm("throw expects (throw exception)", form, env);

        var value = Eval(form[1], env);
        var raised = value switch
        {
            // An error from Lispish that was caught goes on as it was.
            DotNetObject { Value: EvalException error } => error.Again(form.Position),
            DotNetObject { Value: Exception exception } =>
                new EvalException(exception.Message, form.Position, exception),
            _ => new EvalException($"throw expects an exception, got {value.ToSyntax()}", form.Position)
        };
        // One that was caught and is thrown again is still about where it happened.
        if (value is DotNetObject { Value: not EvalException and Exception }) raised.Deliberate = true;
        throw Observed(form, raised);
    }
}
