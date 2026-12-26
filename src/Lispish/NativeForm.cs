using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>Runs a native form. It is given what was written already matched against the form's parts.</summary>
public delegate Step NativeFormBody(EvalContext context, FormCall call);

/// <summary>
/// A form written in .NET, given to an evaluator with <see cref="Evaluator.DefineForm"/>. Its <see cref="Parts"/> say
/// how it is written. Lispish checks what is written against them, and reports what is missing, to spare or misspelled,
/// before <see cref="Run"/> is called. Macro expansion, async functions, completion and help go by the parts too, so
/// they should say what <see cref="Run"/> does with each.
/// </summary>
public sealed class NativeForm : Form
{
    /// <summary>
    /// How it is written, such as <c>(for-range (name from to) [:by step] [body...])</c>. The first word is the form's
    /// name. The rest has to agree with the <see cref="Parts"/>: <c>[ ]</c> around what may be left out, and
    /// <c>...</c> after what repeats. Editors and errors show it.
    /// </summary>
    public required string Signature { get; init; }

    /// <summary>What it does.</summary>
    public required string Doc { get; init; }

    /// <summary>A short use of it that works, which errors about how it is written show.</summary>
    public required string Example { get; init; }

    /// <summary>What is written after the name.</summary>
    public required IReadOnlyList<FormPart> Parts { get; init; }

    /// <summary>
    /// Runs the form. Its <see cref="PartRole.Value"/> parts have been evaluated already; the form evaluates its
    /// <see cref="PartRole.Code"/> parts itself.
    /// </summary>
    public required NativeFormBody Run { get; init; }

    /// <summary>The first word of the <see cref="Signature"/>.</summary>
    public override string Name => Signature is ['(', .. var rest] ? rest.Split(' ', ')')[0] : "";
}

/// <summary>
/// One writing of a native form, or of a group or clause inside it, with its items found by the names of their parts.
/// </summary>
public sealed class FormCall
{
    private readonly NativeCall _call;
    private readonly NativeMatch _match;

    internal FormCall(NativeCall call, NativeMatch match) => (_call, _match) = (call, match);

    /// <summary>What was written for a part that is written once.</summary>
    public FormArgument this[string part] => Find(part) ?? throw Absent(part, "Find, or All");

    /// <summary>What was written for a part that may be left out; null if it was.</summary>
    public FormArgument? Find(string part)
    {
        var found = Found(part, inside: false);
        NativeForms.Require(!found.Part.Repeats, "the part {0} repeats, so ask for All of it", part);
        return found.Nodes.Count == 0 ? null : new FormArgument(_call, found.Nodes[0]);
    }

    /// <summary>What was written for a part that repeats, in the order written.</summary>
    public IReadOnlyList<FormArgument> All(string part)
    {
        var nodes = Found(part, inside: false).Nodes;
        var all = new FormArgument[nodes.Count];
        for (var i = 0; i < all.Length; i++) all[i] = new FormArgument(_call, nodes[i]);
        return all;
    }

    /// <summary>The group or clause of a name that is written once.</summary>
    public FormCall Inside(string part) => FindInside(part) ?? throw Absent(part, "FindInside, or EachInside");

    /// <summary>The group or clause of a name that may be left out; null if it was.</summary>
    public FormCall? FindInside(string part)
    {
        var found = Found(part, inside: true);
        NativeForms.Require(!found.Part.Repeats && !found.Part.StartsAgain,
            "the part {0} repeats, so ask for EachInside of it", part);
        return found.Nodes.Count == 0 ? null : new FormCall(_call, found.Nodes[0].Inside!);
    }

    /// <summary>
    /// Each group or clause of a name that repeats, or each time round of <see cref="FormPart.Tuples"/>, in the order
    /// written.
    /// </summary>
    public IReadOnlyList<FormCall> EachInside(string part)
    {
        var nodes = Found(part, inside: true).Nodes;
        var all = new FormCall[nodes.Count];
        for (var i = 0; i < all.Length; i++) all[i] = new FormCall(_call, nodes[i].Inside!);
        return all;
    }

    private PartFound Found(string part, bool inside)
    {
        var known = _match.Parts.TryGetValue(part, out var found);
        NativeForms.Require(known, "there is no part named {0} here", part);
        NativeForms.Require(found!.Part.Parts is not null == inside,
            inside ? "{0} is not a group or a clause, so ask for it itself"
                : "{0} is a group or a clause, so ask for what is Inside it", part);
        return found;
    }

    private static InvalidOperationException Absent(string part, string instead) =>
        new($"nothing was written for {part}, which may be left out or repeat: use {instead}");
}

/// <summary>What was written for one part of a native form.</summary>
public sealed class FormArgument
{
    private readonly NativeCall _call;
    private readonly NativeNode _node;

    internal FormArgument(NativeCall call, NativeNode node) => (_call, _node) = (call, node);

    internal PartRole Role => _node.Part.Role;

    internal bool IsValue => _node.Slot >= 0;

    private SourcePosition Position => _node.Code.Position.IsKnown ? _node.Code.Position : _call.Written.Position;

    /// <summary>
    /// The code as written, for a part that is not a value: code to evaluate, data or a name.
    /// </summary>
    public SExprBase Code
    {
        get
        {
            NativeForms.Require(!IsValue, "{0} is a value, which has been evaluated: use Value", _node.Part.Name);
            return _node.Code;
        }
    }

    /// <summary>What a <see cref="PartRole.Value"/> part came to.</summary>
    public SExprBase Value
    {
        get
        {
            NativeForms.Require(IsValue, "{0} is not a value: evaluate it with the context", _node.Part.Name);
            return _call.Values[_node.Slot];
        }
    }

    /// <summary>
    /// The <see cref="Value"/> as the type the form takes, such as <c>As&lt;IntValue&gt;</c>. One of another type is an
    /// error that underlines what was written for it and names the type expected.
    /// </summary>
    /// <param name="hint">What to do about it.</param>
    public T As<T>(string hint) where T : SExprBase => Value as T ?? throw Mismatch(typeof(T), hint);

    private EvalException Mismatch(Type type, string hint)
    {
        var (name, part, actual) = (_call.Name, _node.Part.Name, Value);
        var expected = NativeForms.NameOf(type);
        // A big integer is an Integer too, so saying that one is expected would say nothing.
        var tooBig = type == typeof(IntValue) && actual is BigIntValue;
        var blame = new Blame(0, name, expected, actual)
        {
            Sort = "form",
            Hint = hint,
            Fault = tooBig
                ? ("Number out of range",
                    $"this is too {(((BigIntValue)actual).Value > BigInteger.Zero ? "large" : "small")}: "
                    + $"{name} takes an Integer from {long.MinValue} to {long.MaxValue}")
                : null
        };
        var message = tooBig
            ? $"{name}: {part} is out of range, got {actual.ToSyntax()}"
            : $"{name}: expected {expected} for {part}, got {actual.ToSyntax()}";
        return new EvalException(message, Position) { Explain = _ => blame.Explain(mapped: true) };
    }

    /// <summary>
    /// An error about what was written here, which is underlined. Say what is wrong, what to write under it, and what
    /// to do about it.
    /// </summary>
    public EvalException Error(string message, string label, string hint) =>
        new($"{_call.Name}: {message}", Position)
        {
            Explain = _ => new Diagnostic("Bad argument") { Primary = new Label(default, label), Hint = hint }
        };
}

public readonly partial struct EvalContext
{
    /// <summary>The value of a part: what a value came to, or else what the code of the part gives in this scope.</summary>
    public SExprBase Eval(FormArgument argument) => argument.IsValue ? argument.Value : Eval(Runnable(argument));

    /// <summary>The same, with code evaluated in place of the form.</summary>
    public Step Tail(FormArgument argument) =>
        argument.IsValue ? Step.Value(argument.Value) : Tail(Runnable(argument));

    /// <summary>Evaluates parts in order, and gives the value of the last. None give nil.</summary>
    public SExprBase EvalBody(IReadOnlyList<FormArgument> body)
    {
        // A form that goes round counts for something each time, whatever its body does.
        _evaluator.CountStep();
        SExprBase value = NilValue.Instance;
        for (var i = 0; i < body.Count; i++) value = Eval(body[i]);
        return value;
    }

    /// <summary>Evaluates parts in order, the last of them in place of the form. None give nil.</summary>
    public Step TailBody(IReadOnlyList<FormArgument> body)
    {
        for (var i = 0; i < body.Count - 1; i++) Eval(body[i]);
        return body.Count == 0 ? Step.Value(NilValue.Instance) : Tail(body[^1]);
    }

    /// <summary>Binds what was written for a <see cref="PartRole.Binds"/> part, in this scope.</summary>
    public void Bind(FormArgument name, SExprBase value)
    {
        NativeForms.Require(name.Role == PartRole.Binds, "only a part that binds a name can be bound");
        Bind((Symbol)name.Code, value);
    }

    /// <summary>Calls a function, such as one that was given to the form as a value, and gives what it returns.</summary>
    public SExprBase Call(SExprBase function, params SExprBase[] arguments) =>
        _evaluator.CallForForm(function, arguments);

    private static SExprBase Runnable(FormArgument argument)
    {
        NativeForms.Require(argument.Role == PartRole.Code,
            "only a part of code is evaluated: data and names are not code");
        return argument.Code;
    }
}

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

// What was written, matched against the parts. It depends only on the list, so is made once for each.
internal sealed record NativeMatch(Dictionary<string, PartFound> Parts);

// One part, and the items that matched it.
internal sealed record PartFound(FormPart Part, List<NativeNode> Nodes);

// One item: what matched it, what is inside it if it is a group or clause, and where its value is kept if it has one.
internal sealed record NativeNode(FormPart Part, SExprBase Code, NativeMatch? Inside, int Slot);

// The whole of a form as written: its parts, its values in the order written, and what may be a misspelled clause.
internal sealed record NativeWriting(NativeMatch Match, List<NativeNode> Values, List<(Symbol Head, string Meant)> Suspects)
{
    /// <summary>The scope the form is written in, which the names it binds are bound inside.</summary>
    public required Environment Scope { get; init; }
}

// One run of a form: what was written, and what its values came to.
internal sealed record NativeCall(string Name, List Written, SExprBase[] Values);

// Makes the descriptor that the evaluator runs a native form by.
internal static class NativeForms
{
    // Everything that whoever writes a form in .NET can get wrong is refused here. One that is met while the form is
    // run is reported as a fault of the form's, at the form. The message is only made up when something is wrong.
    public static void Require([DoesNotReturnIf(false)] bool right, string otherwise, object? of = null)
    {
        if (!right) Refuse(of is null ? otherwise : string.Format(otherwise, of));
    }

    // The same, where something else failed first.
    [DoesNotReturn]
    public static void Refuse(string message, Exception? cause = null) =>
        throw new InvalidOperationException(message, cause);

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

    // What Lispish calls the types that a value can be asked to be.
    public static string NameOf(Type type)
    {
        var name = type == typeof(IntValue) ? "Integer"
            : type == typeof(DoubleValue) ? "Double"
            : type == typeof(DecimalValue) ? "Decimal"
            : type == typeof(StringValue) ? "String"
            : type == typeof(CharacterValue) ? "Character"
            : type == typeof(BooleanValue) ? "Boolean"
            : type == typeof(KeywordValue) ? "Keyword"
            : type == typeof(Symbol) ? "Symbol"
            : type == typeof(List) ? "List"
            : type == typeof(VectorValue) ? "Vector"
            : type == typeof(MapValue) ? "Map"
            : type == typeof(SetValue) ? "Set"
            : null;
        Require(name is not null, "As cannot ask for a {0}, which Lispish has no one name for", type.Name);
        return name;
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
