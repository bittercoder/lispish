using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text;

namespace Lispish;

/// <summary>
/// A type made by <c>defrecord</c>. Types are compared by reference, so redefining a record makes a new type.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed class RecordType : LispType
{
    internal RecordType(string name, ImmutableArray<string> fields, ISequenceProtocol protocol) : base(name) =>
        (Fields, Protocol) = (fields, protocol);

    public ImmutableArray<string> Fields { get; }

    // The declared type of each field that has one, and the scope their tests are run in.
    internal ImmutableArray<DeclaredParameter?> Types { get; set; } = [];

    // For each field, the .NET type that its numbers are held as, where they are not whole numbers.
    internal ImmutableArray<Type?> Numbers { get; set; } = [];

    internal Environment? Scope { get; init; }

    // The name of its test, made once as it is looked up on every check of a union that it is a case of.
    internal string Predicate => field ??= Name + "?";

    // The record's own declaration, and that of the union it is a case of, where it is one.
    internal TypeDef? Declaration { get; set; }

    internal TypeDef? Sum { get; set; }

    // A case of a union that is now one of .NET types, so that a pattern of its name is of a type.
    internal bool Retired { get; set; }

    // What a type that is this record leads to. A lone case that is named as its union is, is the union.
    internal TypeDefUse? Use => Sum is { } sum ? new(sum, [], sum.Name == Name ? null : Name)
        : Declaration is { } own ? new(own, []) : null;

    /// <summary>The doc string written after the name, or null.</summary>
    internal string? Doc { get; init; }

    internal SourcePosition DefinedAt { get; init; }

    /// <summary>The module the record was defined in, which is its namespace in .NET, or null.</summary>
    internal string? Space { get; init; }

    /// <summary>Whether it is a value type in .NET, as <c>:struct</c> asks.</summary>
    internal bool IsStruct { get; init; }

    /// <summary>Reads what <c>:members</c> declares, for the class being made.</summary>
    internal Func<System.Reflection.Emit.TypeBuilder, (TypeSpec, IMethodBodies)>? Members { get; init; }

    /// <summary>Makes the class, for the context of the evaluator that made the record.</summary>
    internal Action<RecordType> Emit { get; init; } = static _ => { };

    /// <summary>Checks the values of an object that C# made against the types of the fields.</summary>
    internal Func<IReadOnlyList<SExprBase>, ImmutableArray<SExprBase>> Check { get; set; } = static values => [.. values];

    /// <summary>The class of a union's cases, by the union's name.</summary>
    internal Func<string, Type?> UnionClass { get; init; } = static _ => null;

    /// <summary>The class of another declaration, for the attribute of this one's class to refer to.</summary>
    internal Func<TypeDef, Type?> ClassOf { get; init; } = static _ => null;

    /// <summary>Whether <c>:members</c> writes its own ToString, which str then shows.</summary>
    internal bool OwnText { get; set; }

    // Set where the members that a union gives its cases could not be made.
    internal bool MembersFailed { get; set; }

    // Whether the members are those that a union gives all its cases, whose class is made after the cases are.
    internal bool SharedMembers { get; set; }

    // The form that its members are written in, for errors to name.
    internal string MembersForm => SharedMembers ? "defunion" : "defrecord";

    private Type? _class;
    private readonly Lock _making = new();

    /// <summary>The .NET class of the record, which is made the first time it is asked for.</summary>
    internal Type ClrType()
    {
        if (_class is { } made) return made;
        // The cases of a union are made together, so one lock covers them all.
        lock (Union?.Making ?? _making)
        {
            if (_class is null) Emit(this);
            return _class!;
        }
    }

    internal void Made(Type type) => _class = type;

    /// <summary>
    /// Whether the record's object could be of a type. Asked before making one, which a type it cannot be needs no class for.
    /// </summary>
    internal bool MightBe(Type type) =>
        Members is not null || type.IsAssignableFrom(typeof(object)) || type == typeof(ValueType)
        || type.IsGenericParameter || System.Nullable.GetUnderlyingType(type) is not null
        || type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEquatable<>)
        || DotNet.IsProgramMade(type);

    /// <summary>The union the record is a case of, or null.</summary>
    internal RecordUnion? Union { get; set; }

    private static long _made;

    /// <summary>A number that no other record type has, to tell types of the same name apart in Lispish.</summary>
    internal long Id { get; } = Interlocked.Increment(ref _made);

    /// <summary>How the type's records are written, for a built-in type that has a form of its own.</summary>
    internal Func<RecordValue, string>? Printer { get; init; }

    /// <summary>The evaluator that made the type, which knows the methods that can make it a sequence.</summary>
    internal ISequenceProtocol Protocol { get; }
}

/// <summary>A union of records, whose classes extend a class of its own.</summary>
internal sealed class RecordUnion(string name, string? space, ImmutableArray<RecordType> cases)
{
    public string Name { get; } = name;

    public string? Space { get; } = space;

    public ImmutableArray<RecordType> Cases { get; } = cases;

    /// <summary>The class the cases extend, once they have been made.</summary>
    public Type? Base { get; set; }

    /// <summary>Held while the classes are made.</summary>
    public Lock Making { get; } = new();
}

/// <summary>Finds out about record types that are sequences, which takes calls to Lispish methods.</summary>
internal interface ISequenceProtocol
{
    bool IsSequence(RecordType type);
    bool TryUncons(RecordValue record, out SExprBase first, out ISequence rest);
}

/// <summary>
/// An immutable instance of a <see cref="RecordType"/>. It always implements <see cref="ISequence"/>, but only counts
/// as a sequence while <see cref="IsSequence"/> is true, which it becomes when its type is given the methods.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(LispJson))]
public sealed record RecordValue(RecordType Type, ImmutableArray<SExprBase> Values) : SExprBase, ISequence
{
    internal override string KindName => Type.Name;

    // The type arguments that all it holds was found to fit, or null.
    internal IReadOnlyList<TypeExpr>? CheckedFor { get; set; }

    // The object that .NET is given for it, once one has been needed.
    internal object? Object { get; set; }

    /// <summary>Whether .NET is given an object of the record's class, rather than the record itself.</summary>
    internal bool HasObject => Type.Printer is null && !IsSequence;

    // Whether it can be told without making its object that the object would not be of the type.
    internal bool CannotBe(Type type) => HasObject && !Type.MightBe(type) && !type.IsInstanceOfType(this);

    internal override bool MayBeSequence => IsSequence;

    // A union's class says which case was written, which it cannot do for a struct.
    internal bool IsCase => HasObject && Type is { Union: not null, IsStruct: false };

    // Whether .NET would write the record's object wrongly, or could not make it, for what this record or one that it
    // holds has: a BigInteger in a field of type Integer, or, in the browser, where classes and fields are without their
    // JSON attributes, a union's case or any BigInteger.
    internal bool WritesByHand() => OperatingSystem.IsBrowser() && IsCase
        || RuntimeHelpers.TryEnsureSufficientExecutionStack()
        && Values.Where((value, i) => value is RecordValue { HasObject: true } held && held.WritesByHand()
            || value is BigIntValue && (OperatingSystem.IsBrowser()
                || Type.Types[i] is { Type: var type } && TypeRules.Carry(type).Carrier is var carrier
                && (Nullable.GetUnderlyingType(carrier) ?? carrier) == typeof(long))).Any();

    internal override bool TryWriteJson(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        if (IsSequence) return false;
        // As .NET writes the record's object, so that what is written in a list can be read as what is written alone.
        // What has no .NET object is written field by field.
        if (HasObject && !WritesByHand() && TryMakeObject() is { } made)
        {
            JsonSerializer.Serialize(writer, made, DotNet.WrittenAs(made), options);
            return true;
        }

        writer.WriteStartObject();
        if (IsCase) writer.WriteString("$type", Type.Name);
        for (var i = 0; i < Values.Length; i++)
        {
            writer.WritePropertyName(HasObject ? PropertyName(DotNet.MemberName(Type.Fields[i]), options) : Type.Fields[i]);
            LispJson.WriteValue(writer, Values[i], options);
        }

        if (OperatingSystem.IsBrowser() && HasObject && Type.Members is not null) WriteComputed(writer, options);

        writer.WriteEndObject();
        return true;
    }

    private static string PropertyName(string name, JsonSerializerOptions options) =>
        options.PropertyNamingPolicy?.ConvertName(name) ?? name;

    // The properties that :members works out, which .NET would write with the object.
    private void WriteComputed(Utf8JsonWriter writer, JsonSerializerOptions options)
    {
        object? made;
        try
        {
            made = TryMakeObject();
        }
        // A record with an integer too large for its class has no object to ask.
        catch (EvalException)
        {
            return;
        }

        if (made is null) return;
        var fields = Type.Fields.Select(DotNet.MemberName).ToHashSet();
        foreach (var property in made.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (fields.Contains(property.Name) || property.GetIndexParameters().Length > 0
                || property.GetMethod is not { IsPublic: true }
                || property.IsDefined(typeof(JsonIgnoreAttribute))) continue;
            writer.WritePropertyName(property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                                     ?? PropertyName(property.Name, options));
            LispJson.WriteValue(writer, DotNet.ToLispish(
                property.GetValue(made, BindingFlags.DoNotWrapExceptions, null, null, null)), options);
        }
    }

    // A record whose class was not made before its evaluator was disposed has no object.
    private object? TryMakeObject()
    {
        try
        {
            return DotNet.RecordObject(this);
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    public bool IsSequence => Type.Protocol.IsSequence(Type);

    /// <summary>Reads from the front by calling the type's <c>empty?</c>, <c>first</c> and <c>rest</c> methods.</summary>
    public bool TryUncons(out SExprBase first, out ISequence rest) =>
        Type.Protocol.TryUncons(this, out first, out rest);

    /// <summary>
    /// Sequences are equal when their items are. Other records are equal when they have the same type and equal fields.
    /// </summary>
    public bool Equals(RecordValue? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        if (IsSequence || other.IsSequence)
            return IsSequence && other.IsSequence && Sequences.AreEqual(this, other);
        if (other.Type != Type) return false;
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("Records are nested too deeply to compare", default);

        for (var i = 0; i < Values.Length; i++)
            if (!Sequences.AreEqual(Values[i], other.Values[i])) return false;
        return true;
    }

    // Equal records may differ in type and fields (sequences), and a type can become a sequence at any time. One hash
    // code for all of them stays right either way, runs no Lispish code, and matches sequences nested in lists.
    public override int GetHashCode() => Sequences.HashCodeOfAny;

    public override string ToSyntax()
    {
        if (IsSequence) return Sequences.ToSyntax(this);
        if (Type.Printer is { } print) return print(this);
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new EvalException("A record is nested too deeply to print", Position);

        var text = new StringBuilder("#<").Append(Type.Name);
        for (var i = 0; i < Values.Length; i++)
            text.Append(" :").Append(Type.Fields[i]).Append(' ').Append(Values[i].ToSyntax());
        return text.Append('>').ToString();
    }
}

/// <summary>What is wrong with a record, with what is under the caret and what to do about it.</summary>
internal static class RecordFaults
{
    public static EvalException Of(string message, SourcePosition at, string label, string hint) => new(message, at)
    {
        Explain = _ => new Diagnostic("Wrong record") { Primary = new Label(default, label), Hint = hint }
    };
}
