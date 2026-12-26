using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>
    /// Gives this evaluator a form written in .NET. Its name must not be one that means something already. Where a
    /// program later binds the name, as a parameter, a local or a definition of its own, the program's binding is what
    /// the name means, and the language's own code never means the form. Define it before evaluating code that uses it.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The name is taken, the parts cannot be matched, or the signature does not agree with them.
    /// </exception>
    public void DefineForm(NativeForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var name = form.Name;
        NativeForms.Require(name.Length > 0, "a form's signature starts with ( and its name, not {0}", form.Signature);
        NativeForms.Require(NativeForms.IsName(name),
            "{0} cannot be the name of a form, as it is not read as a plain name", name);
        NativeForms.Require(!_forms.Contains(name), "there is a form named {0} already", name);
        NativeForms.Require(!_global.TryLookup(name, out _), "{0} is defined already, and a form would hide it", name);
        NativeForms.RequireMatchable(form.Parts);
        NativeSignature.RequireAgreement(form);
        _forms = _forms.With(name, NativeForms.Descriptor(form));
    }

    // What a native form calls. It does not know where the form is written, which the form's own catch adds.
    internal SExprBase CallForForm(SExprBase function, SExprBase[] arguments) => IsFunction(function)
        ? CallFromDotNet(function, arguments)
        : throw new NotCallable(function);
}

// A value that a native form tried to call and cannot be, until the form says where it was written.
internal sealed class NotCallable(SExprBase value) : Exception($"cannot call {value.ToSyntax()}")
{
    public SExprBase Value { get; } = value;
}

// The whole of a form as written: its parts, its values in the order written, and what may be a misspelled clause.
internal sealed record NativeWriting(NativeMatch Match, List<NativeNode> Values, List<(Symbol Head, string Meant)> Suspects)
{
    /// <summary>The scope the form is written in, which the names it binds are bound inside.</summary>
    public required Environment Scope { get; init; }
}

// Makes the descriptor that the evaluator runs a native form by.
internal static class NativeForms
{
    // Refused as whatever else whoever writes a form can get wrong is.
    public static void Require([DoesNotReturnIf(false)] bool right, string otherwise, object? of = null) =>
        FormFaults.Require(right, otherwise, of);

    [DoesNotReturn]
    public static void Refuse(string message, Exception? cause = null) => FormFaults.Refuse(message, cause);

    // Whether it is read as the name it is written as, rather than as a number, a name from a module (alias/name) or
    // anything else.
    public static bool IsName(string name)
    {
        try
        {
            return Parser.Parse(name) is Symbol { Package: null } read && read.Name == name
                && !(name.IndexOf('/') is > 0 and var slash && slash < name.Length - 1);
        }
        catch (ParseException)
        {
            return false;
        }
    }

    public static void RequireMatchable(IReadOnlyList<FormPart> parts)
    {
        Require(parts.Select(p => p.Name).Distinct().Count() == parts.Count, "two parts of a list have one name");
        var positional = parts.Where(p => p.Positional).ToList();
        Require(!positional.SkipWhile(p => !p.Optional).Any(p => !p.Optional), "a required part follows an optional one");
        Require(!positional.SkipLast(1).Any(p => p.Repeats), "a part follows one that repeats, so would never be matched");
        foreach (var part in parts)
        {
            if (part.Placement == PartPlacement.Option)
                Require(part.Name is [':', _, ..], "an option is a keyword, written with its colon, not {0}", part.Name);
            if (part.Parts is not { } inside) continue;
            if (part.StartsAgain)
                Require(!part.Repeats && inside.Count > 0
                    && inside.All(p => p is { Positional: true, Optional: false, Repeats: false }),
                    "the tuples {0} are written in one list, of parts that are each written every time", part.Name);
            RequireMatchable(inside);
        }
    }

    public static Evaluator.SpecialForm Descriptor(NativeForm form)
    {
        var runner = new NativeRunner(form);
        return new Evaluator.SpecialForm(form.Signature, form.Doc)
        {
            Parts = form.Parts,
            Example = form.Example,
            Native = runner,
            Check = runner.Check,
            Evaluate = (context, written) =>
            {
                var writing = runner.Match(written, context.WrittenIn);
                var valued = writing.Values;
                var values = valued.Count == 0 ? [] : new SExprBase[valued.Count];
                for (var i = 0; i < values.Length; i++) values[i] = context.Eval(valued[i].Code);
                return runner.Run(context, written, writing, values);
            }
        };
    }

    // Underlines what was written for the value, where the value that cannot be called is one of the form's.
    public static EvalException Uncallable(
        string name, NotCallable not, List written, List<NativeNode> valued, SExprBase[] values)
    {
        var index = Array.FindIndex(values, v => ReferenceEquals(v, not.Value));
        var at = index >= 0 && valued[index].Code.Position.IsKnown ? valued[index].Code.Position : written.Position;
        var described = Blame.Describe(not.Value);
        return new EvalException($"{name}: {not.Message}, which is not a function", at)
        {
            Explain = _ => new Diagnostic("Not a function")
            {
                Primary = new Label(default, index >= 0 ? $"this is {described}" : $"{name} tried to call {described}"),
                Hint = $"Give {name} a function, such as (lambda (x) x)."
            }
        };
    }

    // What the .NET code of a form threw, which a program can still catch by its type.
    public static EvalException Fault(string name, Exception e, SourcePosition at)
    {
        var said = e.Message.ReplaceLineEndings(" ");
        return new EvalException($"{name}: {said}", at, e)
        {
            Explain = _ => new Diagnostic("Fault in a form")
            {
                Primary = new Label(default, $"the code of {name} failed here"),
                Text = said,
                Hint = $"This is a fault in the .NET code that defines {name}, not in yours, "
                    + "so report it to whoever wrote the form."
            }
        };
    }
}

// Matches and runs one native form. Its values are evaluated by whoever calls it, as an async function waits for them
// where the form itself cannot.
internal sealed class NativeRunner(NativeForm form)
{
    private readonly ConditionalWeakTable<List, NativeWriting> _matched = new();
    private readonly NativeShape _shape = new(form);

    public NativeWriting Match(List written, Environment scope)
    {
        if (_matched.TryGetValue(written, out var known)) return known;
        var found = _shape.Match(written, scope);
        _matched.AddOrUpdate(written, found);
        return found;
    }

    public void Check(EvalContext context, List written)
    {
        foreach (var (head, meant) in Match(written, context.WrittenIn).Suspects)
            if (!context.Means(head))
                throw _shape.UnknownClause(head, meant);
    }

    public Step Run(EvalContext context, List written, NativeWriting writing, SExprBase[] values)
    {
        var name = form.Name;
        Exception fault;
        try
        {
            var step = form.Run(context, new FormCall(new NativeCall(name, written, values), writing.Match));
            NativeForms.Require(step.Expression is not null, "its Run gave no Step: give Step.Value or a tail");
            return step;
        }
        // What Call raised has no place of its own, as it was not written anywhere.
        catch (EvalException e) when (!e.Position.IsKnown && written.Position.IsKnown)
        {
            throw e.At(written.Position);
        }
        catch (Exception e) when (Evaluator.IsUnexpected(e))
        {
            fault = e;
        }

        // Out of the catch, so that the stack says where it was raised.
        if (fault is NotCallable not) throw NativeForms.Uncallable(name, not, written, writing.Values, values);
        throw NativeForms.Fault(name, fault, written.Position);
    }
}
