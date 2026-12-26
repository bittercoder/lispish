using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>Runs a native form. It is given what was written already matched against the form's parts.</summary>
public delegate Step NativeFormBody(EvalContext context, FormCall call);

/// <summary>
/// A form written in .NET, given to an evaluator with <c>Evaluator.DefineForm</c>. Its <see cref="Parts"/> say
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
        FormFaults.Require(!found.Part.Repeats, "the part {0} repeats, so ask for All of it", part);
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
        FormFaults.Require(!found.Part.Repeats && !found.Part.StartsAgain,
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
        FormFaults.Require(known, "there is no part named {0} here", part);
        FormFaults.Require(found!.Part.Parts is not null == inside,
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
            FormFaults.Require(!IsValue, "{0} is a value, which has been evaluated: use Value", _node.Part.Name);
            return _node.Code;
        }
    }

    /// <summary>What a <see cref="PartRole.Value"/> part came to.</summary>
    public SExprBase Value
    {
        get
        {
            FormFaults.Require(IsValue, "{0} is not a value: evaluate it with the context", _node.Part.Name);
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
        var expected = FormFaults.NameOf(type);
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
        return new EvalException(message, Position) { Explain = _ => Hooks.Explain?.Invoke(blame, true) ?? new Diagnostic(message) };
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

// What was written, matched against the parts. It depends only on the list, so is made once for each.
internal sealed record NativeMatch(Dictionary<string, PartFound> Parts);

// One part, and the items that matched it.
internal sealed record PartFound(FormPart Part, List<NativeNode> Nodes);

// One item: what matched it, what is inside it if it is a group or clause, and where its value is kept if it has one.
internal sealed record NativeNode(FormPart Part, SExprBase Code, NativeMatch? Inside, int Slot);

// One run of a form: what was written, and what its values came to.
internal sealed record NativeCall(string Name, List Written, SExprBase[] Values);

internal static class FormFaults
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

    // What Lispish calls the types that a value can be asked to be.
    public static string NameOf(Type type)
    {
        var name = type == typeof(IntValue) ? KindNames.Integer
            : type == typeof(DoubleValue) ? KindNames.Double
            : type == typeof(DecimalValue) ? KindNames.Decimal
            : type == typeof(StringValue) ? KindNames.String
            : type == typeof(CharacterValue) ? KindNames.Character
            : type == typeof(BooleanValue) ? KindNames.Boolean
            : type == typeof(KeywordValue) ? KindNames.Keyword
            : type == typeof(Symbol) ? KindNames.Symbol
            : type == typeof(List) ? KindNames.List
            : type == typeof(VectorValue) ? KindNames.Vector
            : type == typeof(MapValue) ? KindNames.Map
            : type == typeof(SetValue) ? KindNames.Set
            : null;
        Require(name is not null, "As cannot ask for a {0}, which Lispish has no one name for", type.Name);
        return name;
    }
}
