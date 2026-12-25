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
        ["try"] = new("(try body... (catch pattern name [:when test] body...)... (finally body...))", "Evaluates the body, and if it throws, the body of the first catch whose pattern fits. A finally is evaluated however the body is left.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalTry(form, context.KernelScope)), Example = "(try (risky) (catch System.Exception e (.Message e)))", Parts = [P.Catch, P.Finally, FormPart.Code("[body...]")], Arity = Arity.Unchecked, Waiting = Waiting.Try },
        ["throw"] = new("(throw exception)", "Throws an exception.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalThrow(form, context.KernelScope)), Example = "(throw (new System.InvalidOperationException \"no stock\"))", WrittenParts = ["exception"], Parts = [P.Value("exception")] }
    };

    private sealed record Catch(SExprBase Pattern, Symbol Name, SExprBase? When, List Body);

    private SExprBase EvalTry(List form, Environment env)
    {
        var (body, catches, final) = Reading(form, env, ReadTry);
        try
        {
            return EvalBody(body, env);
        }
        catch (Exception error) when (MayCatch(catches, error, env))
        {
            var exception = Thrown(error);
            foreach (var clause in catches)
            {
                if (!Matches(clause.Pattern, exception, env)) continue;
                var scope = CatchScope(clause, exception, env);
                if (clause.When is not null && !IsTruthy(Eval(clause.When, scope))) continue;
                try
                {
                    return EvalBody(clause.Body, scope);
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
            EvalBody(final, env);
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
