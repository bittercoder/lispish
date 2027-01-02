using System.Reflection;
using System.Text.RegularExpressions;

namespace Lispish;

internal static partial class DotNet
{
    [GeneratedRegex(@"#\d+")]
    private static partial Regex DefinitionNumber();

    internal static EvalException UnknownType(string name, SourcePosition at)
    {
        // A record that is a type argument is found by its name and a number, which the program did not write.
        name = DefinitionNumber().Replace(name, "");
        return new($"Unknown .NET type: {name}", at)
        {
            Explain = where =>
            {
                var near = TypeNames.TrySplitGeneric(name, out var definition, out var arguments)
                    ? GenericTypesNamed(definition[..definition.IndexOf('<')], arguments)
                    : TypesNamed(name[(name.LastIndexOf('.') + 1)..]);
                return new Diagnostic("Unknown .NET type")
                {
                    Primary = new Label(default, $"no type is named {name}"),
                    Hint = BuiltInType.WrongArguments(name) is { } miscounted
                        ? miscounted
                        : name == "Integer"
                        ? "Integer is a whole number of any size, so it is no one .NET type. Write long, or System.Numerics.BigInteger."
                        : BuiltInType.Named(name) is not null && near.Count == 0
                        ? $"{name} is a type of Lispish's own. To check that a value is one, write (expect {name} value)."
                        : Suggest.DidYouMean(near),
                    Fixes = FixEdits.Renames(where, name, near)
                };
            }
        };
    }

    // The generic types of a short name that take these type arguments, each written in full with them.
    private static IReadOnlyList<string> GenericTypesNamed(string name, IReadOnlyList<string> arguments) =>
        FullNames(t => t.IsGenericTypeDefinition && t.Name == $"{name}`{arguments.Count}",
            t => $"{t.Namespace}.{name}<{string.Join(",", arguments)}>");

    // The full names of the types with a short name.
    internal static IReadOnlyList<string> TypesNamed(string name) =>
        FullNames(t => !t.IsGenericType && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase), t => t.FullName!);

    // The names of some of the types that are loaded, those of System first.
    private static IReadOnlyList<string> FullNames(Func<Type, bool> wanted, Func<Type, string> written) =>
        AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic)
            .SelectMany(ExportedTypes)
            .Where(IsListed)
            .Where(t => !t.IsNested && wanted(t))
            .Select(written)
            .Distinct()
            .OrderBy(n => !n.StartsWith("System.", StringComparison.Ordinal))
            .ThenBy(n => n.Length)
            .ThenBy(n => n, StringComparer.Ordinal)
            .Take(3)
            .ToList();

    private static EvalException NotAMethod(Type type, string name, string dotted, string message) =>
        new(message, default)
        {
            Explain = _ => new Diagnostic("Not a method")
            {
                Primary = new Label(default, $"{Blamed.TypeName(type)}.{name} is read, not called"),
                Text = message,
                Hint = $"Write ({dotted} target) with nothing after the target."
            }
        };

    private static EvalException UnknownMember(Type type, string name, bool isStatic, SourcePosition at, string message) =>
        new(message, at)
        {
            Explain = where =>
            {
                var (hint, near) = MemberHint(type, name, isStatic);
                // A static member is written after its type's .NET name.
                var shown = isStatic ? NameOf(type) : Blamed.TypeName(type);
                return new Diagnostic("Unknown member")
                {
                    Primary = new Label(default, $"{shown} has no {name}"),
                    Text = $"{shown} has no public {(isStatic ? "static" : "instance")} member named {name}.",
                    Hint = hint,
                    Fixes = FixEdits.Renames(where, name, near)
                };
            }
        };

    internal static (string? Hint, IReadOnlyList<string> Near) MemberHint(Type type, string name, bool isStatic)
    {
        var names = MembersOf(type, isStatic ? StaticFlags : InstanceFlags)
            .Where(m => m is FieldInfo { IsSpecialName: false } or PropertyInfo or EventInfo
                or MethodInfo { IsSpecialName: false })
            .Select(m => m.Name)
            .Distinct()
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var near = Suggest.Similar(name, names);
        return (Suggest.DidYouMean(near) ?? (names.Count == 0 ? null : $"Its members are {Suggest.Join(names)}."), near);
    }

    private const int MaxSignatures = 10;

    private static bool IsAboveChar(SExprBase value) => value is CharacterValue { Value.IsBmp: false };

    // For a key or a value that a .NET dictionary cannot hold, says which of the two it is, and underlines it. The blame
    // counts from the first argument that the member takes, after those skipped.
    private static EvalException? NotHeld(
        string dotted, MethodBase[] methods, IReadOnlyList<SExprBase> args, int skipped = 0)
    {
        var arguments = global::Lispish.DictionaryTypes.Arguments(methods, args.Count);
        for (var i = 0; i < args.Count; i++)
        {
            if (arguments[i] is not var (_, isKey, held)) continue;
            if (TryConvert(args[i], held, out _)) continue;
            var wanted = global::Lispish.DictionaryTypes.Wanted(isKey, held);
            return EvalException.Blaming($"{dotted} takes {wanted}, got {args[i].ToSyntax()}",
                new Blame(i + skipped, dotted, wanted, args[i])
                {
                    Fault = ("Bad argument", $"this is {Blame.Describe(args[i])}"),
                    Wanted = ($"{dotted} expects this argument to be:", wanted, Blame.Shown(args[i]))
                });
        }

        return null;
    }

    // The extension methods of a dictionary, such as GetValueOrDefault, made for the types that this one holds.
    private static MethodBase[] Closed(MethodBase[] extensions, Type type) =>
        type.GetInterfaces().FirstOrDefault(i => i.IsGenericType
            && i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)) is { } held
            ? [.. extensions.OfType<MethodInfo>()
                .Where(m => m.DeclaringType == typeof(System.Collections.Generic.CollectionExtensions)
                    && m.GetGenericArguments().Length == 2)
                .Select(m => m.MakeGenericMethod(held.GetGenericArguments()))]
            : [];

    private static EvalException NoneTakes(
        string message, string name, IReadOnlyList<SExprBase> args, IEnumerable<MethodBase> methods) =>
        new(message, default)
        {
            Explain = _ =>
            {
                var signatures = methods.Select(Parameters).Distinct().Order(StringComparer.Ordinal).ToList();
                if (signatures.Count > MaxSignatures)
                    signatures = [.. signatures.Take(MaxSignatures), $"and {signatures.Count - MaxSignatures} more"];
                // A character above FFFF is not a char to .NET, and calling it a Character would look like it was one.
                var high = args.Any(IsAboveChar);
                var refusal = Refusal(methods, args);
                return new Diagnostic("No method takes these arguments")
                {
                    // A class is registered as Name#2, to be told from an earlier one of the name.
                    ExpectedIntro = $"{DefinitionNumber().Replace(name, "")} can be given:",
                    Expected = signatures.Count == 0 ? null : string.Join('\n', signatures),
                    ActualIntro = "But it was given:",
                    Actual = $"({string.Join(' ', args.Select(a => IsAboveChar(a) ? "Rune" : Blame.TypeName(a)))})",
                    Primary = new Label(default, refusal?.Label ?? $"{DefinitionNumber().Replace(name, "")} does not take these arguments"),
                    Hint = high
                        ? "A character above FFFF does not fit in a .NET char, so it is given as a System.Text.Rune."
                        : refusal?.Hint
                };
            }
        };

    /// <summary>
    /// A method that takes arguments is used where its result was wanted: a.B.C, where B is such a method. Says that it
    /// has to be called first, and shows the call that was probably meant.
    /// </summary>
    internal static EvalException NeedsCalling(string called, string? next, string example,
        IEnumerable<MethodBase> methods, SourcePosition at) =>
        new(next is null
            ? $"{called} is a method that takes arguments, so it has to be called with them"
            : $"{called} is a method that takes arguments, so .{next} cannot be used on it until it is called", at)
        {
            Explain = _ =>
            {
                var signatures = methods
                    .Select(m => "(" + string.Join(' ', m.GetParameters().Select(p => $"{p.Name}:{p.ParameterType.Name}")) + ")")
                    .Distinct().OrderBy(s => s.Count(c => c == ':')).ThenBy(s => s, StringComparer.Ordinal).ToList();
                if (signatures.Count > MaxSignatures)
                    signatures = [.. signatures.Take(MaxSignatures), $"and {signatures.Count - MaxSignatures} more"];
                return new Diagnostic("A method has to be called before its result can be used")
                {
                    Text = next is null
                        ? $"{called} is a method, and a method gives something only once it is called, with its arguments:\n\n    {example}"
                        : $"{called} is a method that takes arguments, so it gives nothing until it is called. .{next} takes a member "
                            + $"of what comes before the dot, which here is the method itself, not its result.\n\nCall the method first, then use .{next} on what it gives:\n\n    {example}",
                    ExpectedIntro = $"{called} can be called with:",
                    Expected = signatures.Count == 0 ? null : string.Join('\n', signatures)
                };
            }
        };

    /// <summary>Whether a method can be called with no arguments, as every one of its parameters is optional.</summary>
    internal static bool TakesNothing(MethodBase method) => method.GetParameters()
        .All(p => p.IsOptional || p.GetCustomAttribute<ParamArrayAttribute>() is not null);

    private static string Parameters(MethodBase method) => "(" + string.Join(' ', method.GetParameters()
        .Where(p => !IsOutOnly(p))
        .Select(p => Blame.TypeName(ValueType(p)))) + ")";
}
