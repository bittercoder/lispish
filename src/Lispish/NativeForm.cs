using System.Diagnostics.CodeAnalysis;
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
public sealed record NativeForm
{
    /// <summary>
    /// How it is written, such as <c>(for-range (name from to) [:by step] body...)</c>. The first word is the form's
    /// name. Editors and errors show it.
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
    public string Name => Signature is ['(', .. var rest] ? rest.Split(' ', ')')[0] : "";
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
        var found = All(part);
        NativeForms.Require(found.Count < 2, $"the part {part} repeats, so ask for All of it");
        return found.Count == 0 ? null : found[0];
    }

    /// <summary>What was written for a part that repeats, in the order written.</summary>
    public IReadOnlyList<FormArgument> All(string part) =>
        [.. Nodes(part).Select(node =>
        {
            NativeForms.Require(node.Inside is null, $"{part} is a group or a clause, so ask for what is Inside it");
            return new FormArgument(_call, node);
        })];

    /// <summary>The group or clause of a name that is written once.</summary>
    public FormCall Inside(string part) => FindInside(part) ?? throw Absent(part, "FindInside, or EachInside");

    /// <summary>The group or clause of a name that may be left out; null if it was.</summary>
    public FormCall? FindInside(string part)
    {
        var found = EachInside(part);
        NativeForms.Require(found.Count < 2, $"the part {part} repeats, so ask for EachInside of it");
        return found.Count == 0 ? null : found[0];
    }

    /// <summary>Each group or clause of a name that repeats, in the order written.</summary>
    public IReadOnlyList<FormCall> EachInside(string part) =>
        [.. Nodes(part).Select(node =>
        {
            NativeForms.Require(node.Inside is not null, $"{part} is not a group or a clause, so ask for it itself");
            return new FormCall(_call, node.Inside!);
        })];

    /// <summary>
    /// An error about the whole of this form, group or clause. Say what is wrong, what to write under it, and what to
    /// do about it.
    /// </summary>
    public EvalException Error(string message, string label, string hint, string title = "Bad form") =>
        _call.Error(_match.Written.Position, message, label, hint, title);

    private List<NativeNode> Nodes(string part)
    {
        NativeForms.Require(_match.Parts.ContainsKey(part), $"there is no part named {part} here");
        return _match.Parts[part];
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

    /// <summary>What kind of part it is.</summary>
    public PartRole Role => _node.Part.Role;

    /// <summary>Where it was written.</summary>
    public SourcePosition Position => _node.Code.Position.IsKnown ? _node.Code.Position : _call.Written.Position;

    /// <summary>
    /// The code as written, for a part that is not a value: code to evaluate, data or a name.
    /// </summary>
    public SExprBase Code
    {
        get
        {
            NativeForms.Require(_node.Slot < 0, $"{_node.Part.Name} is a value, which has been evaluated: use Value");
            return _node.Code;
        }
    }

    /// <summary>What a <see cref="PartRole.Value"/> or <see cref="PartRole.Argument"/> part came to.</summary>
    public SExprBase Value
    {
        get
        {
            NativeForms.Require(_node.Slot >= 0, $"{_node.Part.Name} is not a value: evaluate it with the context");
            return _call.Values[_node.Slot];
        }
    }

    /// <summary>
    /// The error for a value that is not of the type the form takes, which underlines what was written for it.
    /// </summary>
    /// <param name="expected">The type, as Lispish names it, such as Integer or String.</param>
    /// <param name="hint">What to do about it.</param>
    public EvalException Mismatch(string expected, string hint) => Mismatch(Value, expected, hint);

    /// <summary>The same for what the form got by evaluating a part of code.</summary>
    public EvalException Mismatch(SExprBase actual, string expected, string hint)
    {
        var (name, part) = (_call.Name, _node.Part.Name);
        var blame = new Blame(0, name, expected, actual) { Sort = "form", Hint = hint };
        return new EvalException($"{name}: expected {expected} for {part}, got {actual.ToSyntax()}", Position)
        {
            Explain = _ => blame.Explain(mapped: true)
        };
    }

    /// <summary>
    /// An error about what was written here, which is underlined. Say what is wrong, what to write under it, and what
    /// to do about it.
    /// </summary>
    public EvalException Error(string message, string label, string hint, string title = "Bad argument") =>
        _call.Error(Position, message, label, hint, title);
}

public readonly partial struct EvalContext
{
    /// <summary>The value of a part of code. A part that is a value has been evaluated already.</summary>
    public SExprBase Eval(FormArgument argument) => Eval(Runnable(argument));

    /// <summary>Has a part of code evaluated in this scope, in place of the form.</summary>
    public Step Tail(FormArgument argument) => Tail(Runnable(argument));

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

    private static SExprBase Runnable(FormArgument argument)
    {
        NativeForms.Require(argument.Role is PartRole.Code or PartRole.Deferred,
            "only a part of code is evaluated: a value has been already, and data and names are not code");
        return argument.Code;
    }
}

public sealed partial class Evaluator
{
    /// <summary>
    /// Gives this evaluator a form written in .NET. It is a form wherever it is written, so its name must not be one
    /// that means something already. Define it before evaluating code that uses it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The name is taken, or the parts cannot be matched.</exception>
    public void DefineForm(NativeForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var name = form.Name;
        NativeForms.Require(name.Length > 0, $"a form's signature starts with ( and its name, not {form.Signature}");
        NativeForms.Require(!_forms.Contains(name), $"there is a form named {name} already");
        NativeForms.Require(!_global.TryLookup(name, out _), $"{name} is defined already, and a form would hide it");
        NativeForms.RequireMatchable(form.Parts);
        _forms = _forms.With(name, NativeForms.Descriptor(form));
    }
}

// What was written, matched against the parts. It depends only on the list, so is made once for each.
internal sealed record NativeMatch(List Written, Dictionary<string, List<NativeNode>> Parts);

// One item: what matched it, what is inside it if it is a group or clause, and where its value is kept if it has one.
internal sealed record NativeNode(FormPart Part, SExprBase Code, NativeMatch? Inside, int Slot);

// One run of a form: what was written, and what its values came to.
internal sealed record NativeCall(string Name, List Written, SExprBase[] Values)
{
    public EvalException Error(SourcePosition at, string message, string label, string hint, string title)
    {
        var said = $"{Name}: {message}";
        return new EvalException(said, at)
        {
            Explain = _ => new Diagnostic(title) { Primary = new Label(default, label), Hint = hint }
        };
    }
}

// Makes the descriptor that the evaluator runs a native form by.
internal static class NativeForms
{
    // Everything that whoever writes a form in .NET can get wrong is refused here. One that is met while the form is
    // run is reported as a fault of the form's, at the form.
    public static void Require([DoesNotReturnIf(false)] bool right, string otherwise)
    {
        if (!right) throw new InvalidOperationException(otherwise);
    }

    public static void RequireMatchable(IReadOnlyList<FormPart> parts)
    {
        Require(parts.Select(p => p.Name).Distinct().Count() == parts.Count, "two parts of a list have one name");
        var positional = parts.Where(p => p.Positional).ToList();
        Require(!positional.SkipWhile(p => !p.Optional).Any(p => !p.Optional), "a required part follows an optional one");
        Require(!positional.SkipLast(1).Any(p => p.Repeats), "a part follows one that repeats, so would never be matched");
        foreach (var part in parts)
            if (part.Parts is { } inside)
                RequireMatchable(inside);
    }

    public static Evaluator.SpecialForm Descriptor(NativeForm form)
    {
        var name = form.Name;
        var matched = new ConditionalWeakTable<List, Tuple<NativeMatch, List<NativeNode>>>();
        var shape = new NativeShape(form);

        Tuple<NativeMatch, List<NativeNode>> Match(List written)
        {
            if (matched.TryGetValue(written, out var known)) return known;
            var values = new List<NativeNode>();
            var found = Tuple.Create(shape.Match(written, written.Rest, form.Parts, name, values), values);
            matched.AddOrUpdate(written, found);
            return found;
        }

        return new Evaluator.SpecialForm(form.Signature, form.Doc)
        {
            Parts = form.Parts,
            Example = form.Example,
            Check = (_, written) => Match(written),
            Evaluate = (context, written) =>
            {
                var (match, valued) = Match(written);
                Exception fault;
                try
                {
                    var values = valued.Count == 0 ? [] : new SExprBase[valued.Count];
                    for (var i = 0; i < values.Length; i++)
                        values[i] = valued[i].Part.Role == PartRole.Argument
                            ? context.EvalArgument(valued[i].Code)
                            : context.Eval(valued[i].Code);
                    var step = form.Run(context, new FormCall(new NativeCall(name, written, values), match));
                    Require(step.Expression is not null, "its Run gave no Step: give Step.Value or a tail");
                    return step;
                }
                catch (Exception e) when (Evaluator.IsUnexpected(e))
                {
                    fault = e;
                }

                // Out of the catch, so that the stack says where it was raised.
                throw Fault(name, fault, written.Position);
            }
        };
    }

    // What the .NET code of a form threw, which a program can still catch by its type.
    private static EvalException Fault(string name, Exception e, SourcePosition at)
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
