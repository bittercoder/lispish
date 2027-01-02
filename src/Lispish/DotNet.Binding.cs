using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;

namespace Lispish;

// Chooses which overload a call means, and turns Lispish arguments into what its parameters want.
internal static partial class DotNet
{
    // One argument made ready for a parameter. A lower cost is a closer match.
    internal readonly record struct Converted(object? Value, int Cost);

    // A method that can take the arguments, with what to pass it.
    private sealed record Candidate(MethodBase Method, object?[] Arguments, Converted[] Given, Type[] Targets,
        bool Expanded, int Omitted, MethodProfile Profile)
    {
        // The positions of the out and ref parameters, whose values the call gives back.
        public int[] Outputs => Profile.Outputs;
    }

    // An out parameter takes no argument. (A ref one does, and so does an in one.)
    internal static bool IsOutOnly(ParameterInfo parameter) =>
        parameter.ParameterType.IsByRef && parameter.IsOut && !parameter.IsIn;

    private static Type ValueType(ParameterInfo parameter) => parameter.ParameterType is { IsByRef: true } byRef
        ? byRef.GetElementType()!
        : parameter.ParameterType;

    // The .NET types that an integer can be of.
    internal static IEnumerable<Type> WholeTypes => Integrals.Select(i => i.Type).Append(typeof(BigInteger));

    // The integral types, closest first. Narrowing is allowed when the value fits.
    private static readonly (Type Type, BigInteger Min, BigInteger Max)[] Integrals =
    [
        (typeof(int), int.MinValue, int.MaxValue),
        (typeof(uint), uint.MinValue, uint.MaxValue),
        (typeof(short), short.MinValue, short.MaxValue),
        (typeof(ushort), ushort.MinValue, ushort.MaxValue),
        (typeof(sbyte), sbyte.MinValue, sbyte.MaxValue),
        (typeof(byte), byte.MinValue, byte.MaxValue),
        (typeof(long), long.MinValue, long.MaxValue),
        (typeof(ulong), ulong.MinValue, ulong.MaxValue)
    ];

    // The .NET value a Lispish value is most like. One with no equivalent stays as it is.
    internal static object? Natural(SExprBase value) => value switch
    {
        NilValue => null,
        BooleanValue b => b.Value,
        ByteValue b => b.Value,
        IntValue i => i.Value,
        BigIntValue b => b.Value,
        DecimalValue d => d.Value,
        FloatValue f => f.Value,
        DoubleValue d => d.Value,
        StringValue s => s.Value,
        CharacterValue c => c.Value.IsBmp ? (char)c.Value.Value : c.Value,
        DotNetObject o => TaskSight.Look(o.Value),
        TypedValue t => t.Value,
        RecordValue { HasObject: true } r => RecordObject(r),
        _ => value
    };

    // What a sized integer is to a number or a type parameter, which is the .NET type of its size. To anything else,
    // such as Object, it is a long as other integers are, so that it is the same key in a .NET collection.
    private static object? Passed(SExprBase value) => value is IntValue { Size: not IntSize.None } sized
        ? sized.Size switch
        {
            IntSize.SByte => (object)(sbyte)sized.Value,
            IntSize.Byte => (byte)sized.Value,
            IntSize.Int16 => (short)sized.Value,
            IntSize.UInt16 => (ushort)sized.Value,
            IntSize.Int32 => (int)sized.Value,
            IntSize.UInt32 => (uint)sized.Value,
            _ => sized.Value
        }
        : Natural(value);

    private static bool TakesSize(Type target) =>
        target == typeof(BigInteger) || !target.IsEnum && Type.GetTypeCode(target) is >= TypeCode.SByte and <= TypeCode.Decimal;

    // What an argument costs to pass as it is to a parameter that takes anything.
    private const int ObjectCost = 30;

    internal static bool TryConvert(SExprBase value, Type target, out Converted converted)
    {
        converted = default;
        if (value is TypedValue typed && !IsSpan(target)) return TryConvertTyped(typed, target, out converted);
        if (IsSpan(target)) return TryConvertToSpan(value, target, out converted);
        if (value is RecordValue record && record.CannotBe(target)) return false;
        // What takes Lispish's own values is given the record itself.
        if (value is RecordValue && target.IsInstanceOfType(value) && target != typeof(object))
        {
            converted = new(value, 1);
            return true;
        }
        if (value is MapValue map && DictionaryTypes(target) is { } types)
            return TryConvertToDictionary(map, types.Key, types.Value, out converted);
        if (value is SetValue flags && target.IsEnum && target.IsDefined(typeof(FlagsAttribute), inherit: false))
            return TryConvertToFlags(flags, target, out converted);
        if (value is SetValue set && SetElement(target) is { } member)
            return TryConvertToReadOnlySet(set, member, out converted);
        if (IsList(value) && ElementTypeFor(target) is { } element)
            return TryConvertToArray(value, element, out converted);
        if (value is KeywordValue keyword && target.IsEnum) return TryConvertToEnum(keyword.Name, target, out converted);
        if (Evaluator.IsCallable(value) && TryConvertToDelegate(value, target, out converted)) return true;
        var underlying = Nullable.GetUnderlyingType(target);
        var natural = TakesSize(underlying ?? target) ? Passed(value) : Natural(value);

        if (natural is null)
        {
            if (target.IsValueType && underlying is null) return false;
            converted = new(null, target == typeof(object) ? ObjectCost : 1);
            return true;
        }

        if (underlying is not null)
        {
            if (!TryConvert(value, underlying, out converted)) return false;
            converted = converted with { Cost = converted.Cost + 1 };
            return true;
        }

        if (target == natural.GetType())
        {
            converted = new(natural, 0);
            return true;
        }

        BigInteger? integer = natural switch
        {
            byte b => b, sbyte b => b, short s => s, ushort s => s, int i => i, uint i => i, long l => l,
            BigInteger b => b, _ => null
        };
        if (integer is { } n)
        {
            for (var i = 0; i < Integrals.Length; i++)
            {
                var (type, min, max) = Integrals[i];
                if (type != target) continue;
                if (n < min || n > max) return false;
                // A byte widens to long, which is what Lispish's other integers are, before anything else.
                var cost = natural is byte && target == typeof(long) ? 1 : i + 2;
                // As in C#, a size goes to a type that holds all of it before one that holds only this number.
                if (value is IntValue { Size: not IntSize.None } && !HoldsEveryWhole(target, natural.GetType()))
                    cost += Integrals.Length;
                converted = new(System.Convert.ChangeType((long)BigInteger.Min(n, long.MaxValue), type), cost);
                if (type == typeof(ulong)) converted = converted with { Value = (ulong)n };
                return true;
            }

            if (target == typeof(BigInteger)) converted = new(n, 12);
            else if (target == typeof(decimal) && BigInteger.Abs(n) <= (BigInteger)decimal.MaxValue)
                converted = new((decimal)n, 13);
            else if (target == typeof(double)) converted = new((double)n, 14);
            else if (target == typeof(float)) converted = new((float)n, 15);
            if (converted.Value is not null) return true;
        }

        if (natural is float f && target == typeof(double))
        {
            converted = new((double)f, 1);
            return true;
        }

        if (natural is char ch && target == typeof(Rune) && Rune.TryCreate(ch, out var rune))
        {
            converted = new(rune, 1);
            return true;
        }

        if (!target.IsInstanceOfType(natural)) return TryImplicit(natural, natural.GetType(), target, out converted);
        converted = new(natural, target == typeof(object) ? ObjectCost : 20);
        return true;
    }

    // Null when the method can't be given these arguments, or isn't of a kind that can be called.
    private static Candidate? Match(MethodBase method, IReadOnlyList<SExprBase> args)
    {
        var profile = ProfileOf(method);
        if (profile.ContainsGenericParameters || !profile.CanBeCalled) return null;

        return Match(method, profile, args, expanded: false)
            ?? (profile.HasParamArray ? Match(method, profile, args, expanded: true) : null);
    }

    private static Candidate? Match(
        MethodBase method, MethodProfile profile, IReadOnlyList<SExprBase> args, bool expanded)
    {
        var parameters = profile.Parameters;
        var fixedCount = expanded ? parameters.Length - 1 : parameters.Length;
        if (!expanded && args.Count > profile.Inputs.Length) return null;

        var arguments = new object?[parameters.Length];
        var given = new Converted[args.Count];
        var targets = new Type[args.Count];
        var (next, omitted) = (0, 0); // the argument to use next
        for (var i = 0; i < fixedCount; i++)
        {
            if (profile.OutOnly[i]) continue; // .NET fills it in
            if (next >= args.Count)
            {
                if (!parameters[i].HasDefaultValue) return null;
                arguments[i] = Type.Missing;
                omitted++;
                continue;
            }

            targets[next] = profile.ValueTypes[i];
            // As in String.Format("{0}", list), a list is one of the params objects, not all of them.
            if (IsList(args[next]) && targets[next] == typeof(object[])
                && parameters[i].IsDefined(typeof(ParamArrayAttribute)))
                return null;
            if (!TryConvert(args[next], targets[next], out given[next])) return null;
            // (cast String nil) says that the nil is meant.
            if (args[next] is NilValue && RefusesNil(parameters[i])) return null;
            arguments[i] = given[next].Value;
            next++;
        }

        if (expanded)
        {
            var element = parameters[^1].ParameterType.GetElementType()!;
            var rest = Array.CreateInstance(element, args.Count - next);
            for (var i = next; i < args.Count; i++)
            {
                targets[i] = element;
                if (!TryConvert(args[i], element, out given[i])) return null;
                rest.SetValue(given[i].Value, i - next);
            }

            arguments[^1] = rest;
        }

        return new Candidate(method, arguments, given, targets, expanded, omitted, profile);
    }

    // Whether a is at least as close as b for every argument, and closer in some way.
    private static bool IsBetter(Candidate a, Candidate b)
    {
        var closer = false;
        for (var i = 0; i < a.Given.Length; i++)
        {
            var (x, y) = (a.Targets[i], b.Targets[i]);
            var order = a.Given[i].Cost.CompareTo(b.Given[i].Cost);
            if (order == 0 && x != y) order = y.IsAssignableFrom(x) ? -1 : x.IsAssignableFrom(y) ? 1 : 0;
            if (order > 0) return false;
            closer |= order < 0;
        }

        if (closer) return true;
        if (!a.Targets.SequenceEqual(b.Targets)) return false;
        if (a.Method.IsGenericMethod != b.Method.IsGenericMethod) return !a.Method.IsGenericMethod;
        if (a.Expanded != b.Expanded) return !a.Expanded;
        if (a.Omitted != b.Omitted) return a.Omitted < b.Omitted;
        if (a.Outputs.Length != b.Outputs.Length) return a.Outputs.Length < b.Outputs.Length;
        // A member that hides one of the same shape in a base type.
        return a.Method.DeclaringType != b.Method.DeclaringType
            && b.Method.DeclaringType!.IsAssignableFrom(a.Method.DeclaringType);
    }

    // Closes a generic method over its type arguments, then matches it. Null if either can't be done.
    private static Candidate? Apply(
        MethodBase method, IReadOnlyList<SExprBase> args, Type[]? typeArguments, bool emptyTarget = false) =>
        Close(method, typeArguments, args, emptyTarget) is { } closed ? Match(closed, args) : null;

    private static System.Collections.Generic.List<Candidate> Applicable(
        MethodBase[] methods, IReadOnlyList<SExprBase> args, Type[]? typeArguments, bool emptyTarget = false)
    {
        var applicable = new System.Collections.Generic.List<Candidate>();
        foreach (var method in methods)
            if (Apply(method, args, typeArguments, emptyTarget) is { } candidate)
                applicable.Add(candidate);
        return applicable;
    }

    private static Candidate Choose(
        System.Collections.Generic.List<Candidate> candidates, IReadOnlyList<SExprBase> args, string name,
        IEnumerable<MethodBase> methods)
    {
        if (candidates is [var sole]) return sole;
        var best = candidates.Where(c => !candidates.Any(other => other != c && IsBetter(other, c))).ToList();
        if (best.Count == 1) return best[0];

        // Neither is closer in every argument, so take the closest overall if only one is.
        var closest = best.GroupBy(c => c.Given.Sum(g => g.Cost)).MinBy(g => g.Key)?.ToList();
        if (closest is [var only]) return only;
        if (TryAggregate(candidates, args, name, out var aggregate)) return aggregate;

        var given = "(" + string.Join(" ", args.Select(a => a.ToSyntax())) + ")";
        if (candidates.Count == 0) throw NoneTakes($"No {name} method takes {given}", name, args, methods);
        var delegates = args.Select((arg, i) =>
            IsFunction(arg) || Evaluator.IsLookup(arg) && candidates.Any(c => TakesDelegate(c, i))).Any(made => made);
        var hint = delegates ? "; say which delegate a function is with (cast System.Func<...> function)" : "";
        throw new EvalException($"{name} is ambiguous for {given}{hint}", default)
        {
            Explain = _ => new Diagnostic("More than one method fits")
            {
                Primary = new Label(default, $"more than one {name} takes these arguments"),
                Hint = delegates
                    ? "Say which delegate a function is with (cast System.Func<...> function)."
                    : "Say which type an argument is with (cast Type value)."
            }
        };
    }

    private static bool TakesDelegate(Candidate candidate, int argument) =>
        candidate.Method.GetParameters() is var parameters && argument < parameters.Length
        && Signature(parameters[argument].ParameterType) is not null;

    /// <summary>
    /// Calls whichever of the methods best fits the arguments. Errors carry no position, as the caller supplies it.
    /// </summary>
    private static SExprBase Invoke(
        IEnumerable<MethodBase> methods, object? receiver, IReadOnlyList<SExprBase> args, string name,
        Type[]? typeArguments = null)
    {
        var all = methods as MethodBase[] ?? methods.ToArray();
        var written = args;
        if (typeArguments is null && all is [{ DeclaringType: var declaring } method, ..]
            && declaring == typeof(System.Text.Json.JsonSerializer) && method.Name.StartsWith("Serialize", StringComparison.Ordinal))
            args = AsLispishWrites(args);
        return Call(TryResolve(all, args, typeArguments, name, out var chosen)
            ? chosen
            : Choose([], written, name, all), receiver, name, args);
    }

    // The first of the arguments that the member's parameters take is after those skipped, such as a receiver.
    private static SExprBase Call(
        Candidate chosen, object? receiver, string name, IReadOnlyList<SExprBase> args, int skipped = 0)
    {
        CheckArguments(chosen, args, skipped, name);
        var result = chosen.Profile.UsesSpans
            ? InvokeStub(chosen.Method, receiver, chosen.Arguments, name)
            : Guard((chosen, receiver, name), static call => call.name, static call =>
                call.chosen.Method is ConstructorInfo constructor
                    ? constructor.Invoke(BindingFlags.OptionalParamBinding, null, call.chosen.Arguments, null)
                    : call.chosen.Method.Invoke(
                        call.receiver, BindingFlags.OptionalParamBinding, null, call.chosen.Arguments, null),
                static call => AskedType(call.chosen.Method, call.chosen.Arguments));
        if (chosen.Outputs.Length == 0) return CheckResult(chosen.Method, ToLispish(result), name);

        // The return value, if there is one, then what was left in each out and ref parameter.
        var outputs = chosen.Outputs.Select(i => ToLispish(chosen.Arguments[i]));
        if (chosen.Method is not MethodInfo method || method.ReturnType != typeof(void))
            outputs = outputs.Prepend(CheckResult(chosen.Method, ToLispish(result), name));
        return new List(outputs.ToArray());
    }

    // The type that a call names, such as the one to read JSON as.
    private static Type? AskedType(MethodBase method, object?[] arguments) =>
        method is MethodInfo { IsGenericMethod: true } generic
            ? generic.GetGenericArguments()[0]
            : arguments.OfType<Type>().FirstOrDefault();

    private static readonly ConcurrentDictionary<(string, ImportSet), BuiltinFunction> InstanceMembers = new();

    /// <summary>Whether a name is one such as <c>.Length</c>, which stands for a member of its first argument.</summary>
    public static bool IsMemberName(string name) =>
        name.Length > 1 && name[0] == '.' && (char.IsLetter(name[1]) || name[1] == '_');

    /// <summary>
    /// The function that <c>.Member</c> stands for, where these namespaces have been imported for their extension
    /// methods.
    /// </summary>
    public static BuiltinFunction InstanceMember(string dotted, ImportSet imports) => InstanceMembers.GetOrAdd(
        (dotted, imports), static key =>
        {
            var (dotted, imports) = (key.Item1, key.Item2.Spaces);
            // Type arguments are looked up at each call, as what they name can change when an assembly is loaded.
            var plain = dotted.Contains('<') ? null : dotted[1..];
            return new BuiltinFunction(dotted, (args, _) => UseMember(dotted, args, imports, plain: plain))
            {
                TakesTypes = true,
                // The type of the object isn't known yet, so whether there is such a method is found out when called.
                Specialise = dotted.Contains('<') ? null : types =>
                {
                    var specialised = WithTypeArguments(dotted, types);
                    return new BuiltinFunction(specialised, (args, _) => UseMember(dotted, args, imports, types))
                    {
                        TakesTypes = true
                    };
                }
            };
        });

    // Reads a property or field of the first argument, or calls its method, or an extension method, with the others.
    private static SExprBase UseMember(
        string dotted, IReadOnlyList<SExprBase> args, string[] imports, Type[]? given = null, string? plain = null)
    {
        if (args.Count == 0) throw new EvalException($"{dotted} needs an object to be used on", default);
        var (name, written) = plain is null ? SplitMethodName(dotted[1..]) : (plain, null);
        var typeArguments = given ?? written;
        SExprBase[] rest = args.Count == 1 ? [] : new SExprBase[args.Count - 1];
        for (var i = 0; i < rest.Length; i++) rest[i] = args[i + 1];

        // A list has no .NET members, and neither does nil, but either can be given to an extension method.
        var receiver = Natural(args[0]);
        if (receiver is SExprBase) receiver = null;
        var type = receiver is null ? null : MemberType(args[0], receiver);
        var (value, isEvent, named) = type is null ? default : MemberNamed(type, name);
        if (receiver is Array array && name == "Item" && rest.Length > 0)
            return ReadElement(dotted, array, rest);

        if (value is not null && rest.Length == 0) return ReadValue(dotted, value, receiver);

        if (isEvent)
            throw new EvalException($"{name} is an event; use add! or remove!", default);

        var methods = named ?? [];
        if (TryResolve(methods, rest, typeArguments, dotted, out var own)) return Call(own, receiver, dotted, args, skipped: 1);

        // As in C#, an extension method is used only if no member of the object's own can be.
        var extensions = IsExtensionTarget(args[0], receiver) ? Extensions(name, imports) : [];
        // LINQ would be given a copy of one of Lispish's collections to answer these.
        if (name is "Count" or "LongCount" or "Any" && rest.Length == 0 && typeArguments is null or { Length: 0 }
            && extensions.Length > 0 && Array.TrueForAll(extensions, m => m.DeclaringType?.Namespace == "System.Linq")
            // Of nothing there is no type to infer, which is LINQ's to say.
            && Evaluator.Size(args[0]) is { } size && (size > 0 || name == "Count"))
            return name == "Any" ? BooleanValue.True : Numbers.Int(size);

        if (extensions.Length > 0)
        {
            var (candidates, all) = ApplicableExtensions(extensions, args.ToArray(), typeArguments);
            if (candidates.Count == 0 && methods.Length == 0 && value is null && type is not null
                && NotHeld(dotted, Closed(extensions, type), rest, skipped: 1) is { } unfit)
                throw unfit;
            if (candidates.Count > 0 || methods.Length == 0 && value is null)
                return Call(Choose(candidates, all, dotted, extensions), null, dotted, args);
        }

        if (methods.Length > 0)
        {
            if (NotHeld(dotted, methods, rest, skipped: 1) is { } refused) throw refused;
            Choose([], rest, dotted, methods); // which says why none of them will do
        }
        // GetType works on collections too, which otherwise expose no .NET members.
        if (receiver is null && name == "GetType" && rest.Length == 0 && args[0] is not NilValue)
            return ToLispish(args[0].GetType());
        if (receiver is null) throw new EvalException($"Cannot use {dotted} on {args[0].ToSyntax()}", default);
        if (value is not null) throw NotAMethod(type!, name, dotted, $"{Blamed.TypeName(type!)}.{name} is not a method");
        throw UnknownMember(type!, name, false, default, $"{Blamed.TypeName(type!)} has no public instance member named {name}");
    }

    // What .Member of a value of a type can be: a field or property that is read as a value, an event, or else the
    // methods of the name, and the getters of indexers, which take arguments as methods do. A check before a run asks
    // this too, so that it refuses what the run does.
    private static (MemberInfo? Value, bool IsEvent, MethodBase[] Methods) MemberNamed(Type type, string name)
    {
        var members = InstanceMembersOf(type, name);
        var value = Array.Find(members, IsValueMember);
        return value is not null
            ? (value, false, [])
            : (null, Array.Exists(members, static m => m is EventInfo), ProfileOf(type).Callable(name));
    }

    // These two pass what they need as state: a lambda that captured it would allocate at every read.
    private static SExprBase ReadElement(string dotted, Array array, SExprBase[] indices) => Guard(
        (dotted, array, indices), static read => read.dotted,
        static read => ToLispish(read.array.GetValue(Indices(read.dotted, read.indices))));

    private static SExprBase ReadValue(string dotted, MemberInfo member, object? receiver) => Guard(
        (dotted, member, receiver), static read => read.dotted,
        static read => ToLispish(ValueOf(read.member, read.receiver)));

    // Whether a member is one that is read as a value: a field, or a property that takes no arguments.
    internal static bool IsValueMember(MemberInfo member) =>
        member is FieldInfo || member is PropertyInfo property && property.GetIndexParameters().Length == 0;

    private static object? ValueOf(MemberInfo member, object? receiver) =>
        member is FieldInfo field ? field.GetValue(receiver) : ((PropertyInfo)member).GetValue(receiver);

    // The type whose members .Member would be looked for on, if the first argument has any.
    internal static Type? TargetType(SExprBase target)
    {
        var receiver = Natural(target);
        return receiver is null or SExprBase ? null : MemberType(target, receiver);
    }

    // Lists, nil and .NET values can be the first argument of an extension method.
    private static bool IsExtensionTarget(SExprBase target, object? receiver) =>
        receiver is not null || IsList(target) || target is NilValue or TypedValue { Value: null };

    // The .NET object that the first argument of .Member is.
    private static object Receiver(string dotted, IReadOnlyList<SExprBase> args)
    {
        if (args.Count == 0) throw new EvalException($"{dotted} needs an object to be used on", default);
        var receiver = Natural(args[0]);
        return receiver is null or SExprBase
            ? throw new EvalException($"Cannot use {dotted} on {args[0].ToSyntax()}", default)
            : receiver;
    }

    // The indices of an array element, one for each of its dimensions.
    private static int[] Indices(string dotted, IReadOnlyList<SExprBase> args)
    {
        var indices = new int[args.Count];
        for (var at = 0; at < indices.Length; at++)
        {
            var a = args[at];
            indices[at] = TryConvert(a, typeof(int), out var index) && index.Value is int i
                ? i
                : throw new EvalException($"{dotted} expects whole numbers as indices, got {a.ToSyntax()}", default);
        }

        return indices;
    }

    private static PropertyInfo[] Indexers(Type type, string name) => ProfileOf(type).Indexers(name);

    /// <summary>Makes an object of the type with whichever public constructor best fits the arguments.</summary>
    public static SExprBase Construct(Type type, IReadOnlyList<SExprBase> args)
    {
        if (type.ContainsGenericParameters)
            throw new EvalException($"{NameOfDefinition(type)} needs type arguments", default);

        var name = $"new {NameOf(type)}";
        var constructors = type.IsAbstract ? [] : ConstructorsOf(type);
        // A struct can be made with no arguments even though it declares no such constructor.
        if (type.IsValueType && args.Count == 0 && !constructors.Any(c => c.GetParameters().Length == 0))
            return Guard(name, () => ToLispish(Activator.CreateInstance(type)));
        return constructors.Length > 0
            ? Invoke(constructors, null, args, name)
            : throw new EvalException($"{NameOf(type)} cannot be constructed", default);
    }

    /// <summary>Sets the static property or field that <c>Type:Member</c> names.</summary>
    public static void WriteStatic(Symbol symbol, SExprBase value)
    {
        var type = StaticType(symbol);
        var member = StaticMembersOf(type, symbol.Name)
            .FirstOrDefault(m => m is FieldInfo or PropertyInfo)
            ?? throw UnknownMember(type, symbol.Name, true, default,
                $"{symbol.Package} has no public static member named {symbol.Name}");
        Write(member, null, [], value, symbol.ToSyntax());
    }

    /// <summary>
    /// Sets a property or field of the first argument of <c>.Member</c>, or its indexer at the other arguments.
    /// </summary>
    public static void WriteMember(string dotted, IReadOnlyList<SExprBase> args, SExprBase value, List? form = null)
    {
        var receiver = Receiver(dotted, args);
        var type = MemberType(args[0], receiver);
        var name = dotted[1..];
        var indices = args.Skip(1).ToArray();

        if (receiver is Array array && name == "Item" && indices.Length > 0)
        {
            if (!TryConvert(value, array.GetType().GetElementType()!, out var element))
                throw new EvalException($"{dotted} cannot be set to {value.ToSyntax()}", default);
            Guard(dotted, () =>
            {
                array.SetValue(element.Value, Indices(dotted, indices));
                return true;
            });
            return;
        }

        if (indices.Length > 0 && Indexers(type, name) is { Length: > 0 } indexers)
        {
            var setters = indexers.Select(p => p.GetSetMethod()).OfType<MethodInfo>().ToArray<MethodBase>();
            if (setters.Length == 0) throw new EvalException($"{dotted} cannot be set", default);
            SExprBase[] given = [.. indices, value];
            if (!TryResolve(setters, given, null, dotted, out var chosen))
            {
                if (NotHeld(dotted, setters, given) is { } refused)
                    throw form is null ? refused : PlacedInSet(refused, form);
                chosen = Choose([], given, dotted, setters);
            }

            try
            {
                Call(chosen, receiver, dotted, given);
            }
            // A dictionary that keeps a type refuses from within the setter, and names the key or the value.
            catch (EvalException refused) when (form is not null && refused.Blame is { Function: "set!" })
            {
                throw PlacedInSet(refused, form);
            }

            return;
        }

        var member = InstanceMembersOf(type, name)
            .FirstOrDefault(m => m is FieldInfo or PropertyInfo)
            ?? throw UnknownMember(type, name, false, default, $"{Blamed.TypeName(type)} has no public instance member named {name}");
        Write(member, receiver, indices, value, dotted);
    }

    // The indices are written in the place of the set!, after the member and its object, and the value after the place.
    private static EvalException PlacedInSet(EvalException refused, List form)
    {
        var place = (List)form[1];
        var at = refused.Blame!.Argument + 2;
        return Evaluator.PlaceOn(refused, at < place.Count ? place[at] : form[2], form.Position);
    }

    // The property or field of a name, and the type that set! gives it, which is null where it cannot be written; null if
    // the type has no such member.
    internal static (MemberInfo Member, Type? Target)? WritableTarget(Type type, string name) =>
        InstanceMembersOf(type, name).FirstOrDefault(m => m is FieldInfo or PropertyInfo) switch
        {
            null => null,
            PropertyInfo property when property.GetIndexParameters().Length > 0 => null,
            var member => (member, TargetOf(member))
        };

    private static Type? TargetOf(MemberInfo member) => member switch
    {
        FieldInfo { IsInitOnly: false, IsLiteral: false } field => field.FieldType,
        PropertyInfo property when property.GetSetMethod() is { } setter && !IsInitOnly(setter)
            && property.GetIndexParameters().Length == 0 => property.PropertyType,
        _ => null
    };

    private static void Write(MemberInfo member, object? receiver, SExprBase[] indices, SExprBase value, string name)
    {
        var (target, set) = member switch
        {
            FieldInfo { IsInitOnly: false, IsLiteral: false } field =>
                (field.FieldType, (Action<object?>)(v => field.SetValue(receiver, v))),
            PropertyInfo property when property.GetSetMethod() is { } setter && !IsInitOnly(setter)
                && property.GetIndexParameters().Length == 0 =>
                (property.PropertyType, v => property.SetValue(receiver, v)),
            _ => throw CannotBeSet($"{name} cannot be set", $"{name} can only be read",
                "Remove the set!, or make a new object with the value you want.")
        };

        if (indices.Length > 0) throw new EvalException($"{name} cannot be set", default);
        if (!TryConvert(value, target, out var converted))
            throw Refusal(value, target) is not null
                ? Refused($"{name} cannot be set to {value.ToSyntax()}", value, target)
                : CannotBeSet($"{name} cannot be set to {value.ToSyntax()}", $"{name} does not take {value.ToSyntax()}",
                    $"Give {name} a value of type {Blamed.TypeName(target)}.");
        if (value is NilValue && RefusesNil(member)) throw NilNotTaken(name);
        Guard(name, () =>
        {
            set(converted.Value);
            return true;
        });
    }

    private static EvalException CannotBeSet(string message, string label, string hint) =>
        new(message, default) { Explain = _ => new Diagnostic("Cannot be set") { Primary = new Label(default, label), Hint = hint } };

    // C# only allows an init accessor to be used while the object is being made.
    private static bool IsInitOnly(MethodInfo setter) =>
        setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit));

    // The error from Lispish inside what .NET threw, unless it is one of an aggregate's, which has to be kept whole.
    private static EvalException? FromLispish(Exception? e)
    {
        while (e is not null and not EvalException and not AggregateException) e = e.InnerException;
        return e as EvalException;
    }

    // An aggregate of what functions threw holds those exceptions themselves, as it would for C#'s.
    private static Exception Unwrapped(Exception e) => e.GetType() == typeof(AggregateException)
        ? new AggregateException(((AggregateException)e).InnerExceptions
            .Select(inner => inner is EvalException { InnerException: { } cause } ? cause : inner))
        : e;

    public static bool HasReadableMember(Type type, string name) => ReadableMember(type, name) is not null;

    public static IReadOnlyList<string> ReadableMemberNames(Type type) =>
    [
        .. type.GetMembers(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m is FieldInfo or PropertyInfo { GetMethod.IsPublic: true })
            .Select(m => m.Name).Distinct().Order(StringComparer.Ordinal)
    ];

    private static MemberInfo? ReadableMember(Type type, string name) =>
        InstanceMembersOf(type, name).FirstOrDefault(m => m is FieldInfo or PropertyInfo { GetMethod.IsPublic: true });

    /// <summary>Reads a property or field of an object, as a type that it has declares it.</summary>
    public static bool TryReadMember(object receiver, Type type, string name, out SExprBase value)
    {
        var member = ReadableMember(type, name);
        value = member switch
        {
            FieldInfo or PropertyInfo => ReadValue(name, member, receiver),
            _ => null!
        };
        return member is not null;
    }

    private static EvalException Failed(string name, Exception thrown, Type? asked = null)
    {
        var cause = Unwrapped(thrown);
        // What .NET gathered from functions of the program, as Parallel.For does, is shown as the first of them says.
        var own = (thrown as AggregateException)?.Flatten().InnerExceptions.Select(FromLispish)
            .FirstOrDefault(e => e is not null);
        if (own is null && (WithoutCase(name, cause) ?? UnknownCase(name, cause, asked)) is { } unnamed) return unnamed;
        return own is null
            ? new EvalException($"{name} failed: {Worded(cause)}", default, cause)
            : new EvalException($"{name} failed: {own.Detail}", default, cause) { Details = own.Diagnostic };
    }

    private static EvalException? UnknownCase(string name, Exception e, Type? asked)
    {
        if (e is not (JsonException or NotSupportedException)
            || UnrecognizedDiscriminator().Match(e.Message) is not { Success: true } found)
            return null;
        var (written, path) = (found.Groups[1].Value, found.Groups[2].Value);
        var at = path == "$" ? "" : $" at {path}";
        // .NET does not say which union it was reading, so its cases are known only where the call names it.
        var union = path == "$" && asked is not null ? UnionOf(asked) : null;
        // Nor whether it was a union at all, which another library's hierarchy is not.
        if (union is null && (path == "$" || asked is null || !ReachesUnion(asked, []))) return null;
        return new($"{name} failed: \"$type\"{at} is \"{written}\", which is no case of the union", default, e)
        {
            Details = new Diagnostic("Unknown union case")
            {
                Primary = new Label(default, $"\"$type\"{at} is \"{written}\" in this JSON"),
                Hint = union is null
                    ? "Write the name of a case of the union as the value of \"$type\"."
                    : $"The cases of {union.Name} are {Suggest.Join([.. union.Cases.Select(c => $"\"{c.Name}\"")])}. Write one of them as the value of \"$type\"."
            }
        };
    }

    private static RecordUnion? UnionOf(Type type) =>
        RecordClasses.Select(r => r.Value.Union).OfType<RecordUnion>().FirstOrDefault(u => u.Base == type);

    // Whether JSON that is read as a type can hold a union of the program's. The cases of one are read in its place.
    private static bool ReachesUnion(Type type, HashSet<Type> seen)
    {
        // The limit is for a generic class that holds itself at another type, each of which is new.
        if (seen.Count > 500 || !seen.Add(type)) return false;
        if (UnionOf(type) is not null) return true;
        if (type.IsArray) return ReachesUnion(type.GetElementType()!, seen);
        return type.GetGenericArguments().Any(argument => ReachesUnion(argument, seen))
               || type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                   .Any(property => ReachesUnion(property.PropertyType, seen));
    }

    [GeneratedRegex(@"unrecognized type discriminator id '(.*)'\. Path: (\S+)", RegexOptions.Singleline)]
    private static partial Regex UnrecognizedDiscriminator();

    // System.Text.Json finds which case of a union it reads only from a first property named $type.
    private static EvalException? WithoutCase(string name, Exception e)
    {
        if (e is not (JsonException or NotSupportedException)
            || MissingDiscriminator().Match(e.Message) is not { Success: true } found)
            return null;
        // Only a union of the program's is known to name its case in $type.
        var (written, path) = (found.Groups[1].Value, found.Groups[2].Value);
        var shared = RecordClasses.FirstOrDefault(r => r.Value.Union is not null && r.Key.BaseType?.FullName == written)
            .Key?.BaseType;
        if (shared is null) return null;
        var union = Renumbered().Replace(shared.Name, "");
        var at = path == "$" ? "" : $" at {path}";
        return new($"{name} failed: the JSON object for {union}{at} does not start with \"$type\"", default, e)
        {
            Details = new Diagnostic("JSON with no case")
            {
                Primary = new Label(default, $"the JSON for {union} does not start with \"$type\""),
                Hint = $"Put \"$type\" first in the object, with the name of the case of {union} as its value."
            }
        };
    }

    [GeneratedRegex(@"abstract type '([^']+)' must specify a type discriminator\. Path: (\S+)")]
    private static partial Regex MissingDiscriminator();

    [GeneratedRegex(@"_v\d+$")]
    private static partial Regex Renumbered();

    [GeneratedRegex(@"\s*\(Parameter '[^']*'\)|\s*Actual value was [^\n]*\.")]
    private static partial Regex ParameterNotes();

    [GeneratedRegex(@"^The given key '(.*)' was not present in the dictionary\.$", RegexOptions.Singleline)]
    private static partial Regex MissingKey();

    [GeneratedRegex(@"System\.Nullable`1\[([^\]]+)\]")]
    private static partial Regex NullableName();

    // A record that is defined again has its class numbered.
    [GeneratedRegex($@"\b{ClassNamespace}\.(\w+?)(?:_v\d+)?\b")]
    private static partial Regex ClassName();

    [GeneratedRegex(@"(?<=could not be converted to )[\w.]+(?=\. Path:)")]
    private static partial Regex ConvertedTo();

    // System.Text.Json names types as .NET does, which for a record's class or a number is not what the program wrote.
    private static string WithoutClassNames(string message) => ConvertedTo().Replace(
        ClassName().Replace(NullableName().Replace(message, "$1"), "$1"),
        // Integer and Int64 are both held as a long, and the first listed is the one that programs write.
        named => BuiltInType.All.Values.FirstOrDefault(t => t.Carrier?.FullName == named.Value)?.Name ?? named.Value);

    // .NET's message, without what is about the parameters of its methods, which a program does not see.
    private static string Worded(Exception e) => e switch
    {
        ArgumentNullException => "one of the arguments is nil, which it cannot be",
        KeyNotFoundException when MissingKey().Match(e.Message) is { Success: true } key =>
            $"the dictionary has no key {new StringValue(key.Groups[1].Value).ToSyntax()}",
        AggregateException { InnerExceptions: [var only] } => Worded(only),
        ArgumentException => ParameterNotes().Replace(e.Message, ""),
        JsonException or NotSupportedException => WithoutClassNames(e.Message),
        _ => e.Message
    };

    // Turns what .NET throws while a member is used into an evaluation error.
    private static T Guard<T>(string name, Func<T> use) =>
        Guard((name, use), static guarded => guarded.name, static guarded => guarded.use());

    // For what is run often: with its parts passed as state, a caller needs no closure and no name until it fails.
    private static T Guard<TState, T>(
        TState state, Func<TState, string> named, Func<TState, T> use, Func<TState, Type?>? asked = null)
    {
        try
        {
            return use(state);
        }
        catch (Exception e) when (FromLispish(e) is { } error) // a delegate's own error says more than what wraps it
        {
            ExceptionDispatchInfo.Throw(error);
            throw; // not reached
        }
        catch (TargetInvocationException e) when (e.InnerException is { } inner)
        {
            var name = named(state);
            throw Failed(name, inner, asked?.Invoke(state));
        }
        catch (AggregateException e)
        {
            var name = named(state);
            throw Failed(name, e);
        }
        // such as a ref struct result, or an index that is out of range
        catch (Exception e) when (e is NotSupportedException or ArgumentException or IndexOutOfRangeException)
        {
            var name = named(state);
            throw new EvalException($"{name} failed: {Worded(e)}", default, e);
        }
    }
}
