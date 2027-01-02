using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Lispish;

// What is converted where Lispish meets .NET, beyond numbers and lists.
internal static partial class DotNet
{
    private const int EnumCost = 5, ImplicitCost = 25;

    private static bool IsMutableInterface(Type target) =>
        target == typeof(IList)
        || target.IsGenericType && target.GetGenericTypeDefinition() is var definition
        && (definition == typeof(IList<>) || definition == typeof(ICollection<>));

    /// <summary>
    /// The member that a keyword names, as <c>:ReadWrite</c>, <c>:readwrite</c> and <c>:read-write</c> name
    /// <c>ReadWrite</c>; null if none does.
    /// </summary>
    internal static string? EnumMember(string keyword, Type type)
    {
        var written = keyword.Replace("-", "");
        var names = Enum.GetNames(type);
        var alike = Array.FindAll(names, n => n.Equals(written, StringComparison.OrdinalIgnoreCase));
        return alike is [var only] ? only : Array.Find(alike, n => n == written);
    }

    private static bool TryConvertToEnum(string keyword, Type type, out Converted converted)
    {
        converted = default;
        if (EnumMember(keyword, type) is not { } member) return false;
        converted = new(Enum.Parse(type, member), EnumCost);
        return true;
    }

    // The keywords of a set, combined into one value of a [Flags] enum.
    private static bool TryConvertToFlags(SetValue set, Type type, out Converted converted)
    {
        converted = default;
        var bits = 0UL;
        foreach (var item in set.Items)
        {
            if (item is not KeywordValue keyword || EnumMember(keyword.Name, type) is not { } member) return false;
            var value = (IConvertible)Enum.Parse(type, member);
            bits |= Enum.GetUnderlyingType(type) == typeof(ulong)
                ? value.ToUInt64(null)
                : unchecked((ulong)value.ToInt64(null));
        }

        converted = new(Enum.ToObject(type, bits), EnumCost);
        return true;
    }

    // What to do about an argument that no method takes, where Lispish knows why.
    private static (string Label, string Hint)? Refusal(IEnumerable<MethodBase> methods, IReadOnlyList<SExprBase> args)
    {
        foreach (var method in methods)
        {
            // Only a method that would otherwise be called says why it is not.
            var inputs = ProfileOf(method).Inputs;
            if (args.Count > inputs.Length || inputs.Skip(args.Count).Any(p => !p.HasDefaultValue)) continue;
            (string, string)? first = null;
            var i = 0;
            for (; i < args.Count; i++)
                if (Refusal(args[i], ValueType(inputs[i])) is { } refusal) first ??= refusal;
                else if (args[i] is NilValue && RefusesNil(inputs[i]))
                    first ??= ($"{inputs[i].Name} does not take nil",
                        $".NET declares {inputs[i].Name} as never null. Give it a value, or leave the call out when there is none.");
                else if (!TryConvert(args[i], ValueType(inputs[i]), out _)) break;
            if (i == args.Count && first is not null) return first;
        }

        return null;
    }

    private static (string Label, string Hint)? Refusal(SExprBase value, Type target)
    {
        var type = Nullable.GetUnderlyingType(target) ?? target;
        if (value is KeywordValue keyword && type.IsEnum && EnumMember(keyword.Name, type) is null)
        {
            var names = EnumValues(type).Select(v => v.Value.ToSyntax()).ToList();
            var near = Suggest.SimilarMembers(":" + keyword.Name, names);
            return ($":{keyword.Name} is not a {NameOf(type)}", Suggest.DidYouMean(near)
                ?? $"{NameOf(type)} is one of {Suggest.Join(names.Take(MaxSignatures).ToList())}.");
        }

        if (!IsList(value) || type.ContainsGenericParameters || MutableFor(type) is not { } made) return null;
        var (kind, written) = value switch
        {
            MapValue => ("map", "entries"),
            SetValue => ("set", "items"),
            _ => ("list", "items")
        };
        return ($"a {kind} is not copied into a {NameOf(made)} unasked",
            $"Writes to a copy would be lost, so ask for one with (new {NameOf(made)} {written}).");
    }

    private static EvalException NilNotTaken(string name) => new($"{name} cannot be set to nil", default)
    {
        Explain = _ => new Diagnostic("This value does not fit")
        {
            Primary = new Label(default, $"{name} does not take nil"),
            Hint = $".NET declares {name} as never null. Give it a value instead."
        }
    };

    private static EvalException Refused(string message, SExprBase value, Type target) => new(message, default)
    {
        Explain = Refusal(value, target) is var (label, hint)
            ? _ => new Diagnostic("This value does not fit")
            {
                Primary = new Label(default, label),
                Hint = hint
            }
            : null
    };

    // The class to make where a parameter wants a collection that can be written to; null for any other.
    private static Type? MutableFor(Type target)
    {
        if (target.IsClass) return CollectionFor(target) is null ? null : target;
        if (!target.IsGenericType) return null;
        var definition = target.GetGenericTypeDefinition();
        var made = definition == typeof(IList<>) || definition == typeof(ICollection<>) ? typeof(List<>)
            : definition == typeof(ISet<>) ? typeof(HashSet<>)
            : definition == typeof(IDictionary<,>) ? typeof(Dictionary<,>)
            : null;
        return made?.MakeGenericType(target.GetGenericArguments());
    }

    // The key and value types of the dictionary to make for a parameter that can only read a map.
    private static (Type Key, Type Value)? DictionaryTypes(Type target)
    {
        if (!target.IsInterface || !target.IsGenericType || IsMutableInterface(target)) return null;
        var arguments = target.GetGenericArguments();
        if (target.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>)) return (arguments[0], arguments[1]);
        if (arguments is not [{ IsGenericType: true } pair] || pair.GetGenericTypeDefinition() != typeof(KeyValuePair<,>))
            return null;
        var types = pair.GetGenericArguments();
        return target.IsAssignableFrom(typeof(Dictionary<,>).MakeGenericType(types)) ? (types[0], types[1]) : null;
    }

    private static bool TryConvertToDictionary(MapValue map, Type key, Type value, out Converted converted)
    {
        converted = default;
        var dictionary = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(key, value))!;
        var worst = 0;
        foreach (var (from, to) in map.Items)
        {
            // Two keys of the map may convert to one of .NET's.
            if (!TryConvert(from, key, out var k) || k.Value is null || dictionary.Contains(k.Value)
                || !TryConvert(to, value, out var v))
                return false;
            dictionary.Add(k.Value, v.Value);
            worst = Math.Max(worst, Math.Max(k.Cost, v.Cost));
        }

        converted = new(dictionary, 18 + (worst + 9) / 10);
        return true;
    }

    private static Type? SetElement(Type target) =>
        target.IsGenericType && target.GetGenericTypeDefinition() == typeof(IReadOnlySet<>)
            ? target.GetGenericArguments()[0]
            : null;

    private static bool TryConvertToReadOnlySet(SetValue set, Type element, out Converted converted)
    {
        if (!TryConvertToArray(set, element, out converted)) return false;
        converted = converted with
        {
            Value = Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(element), converted.Value)
        };
        return true;
    }

    // As in C#, an implicit operator of either type, after a standard conversion of the value if it needs one.
    private static bool TryImplicit(
        object value, Type source, Type target, out Converted converted, bool constant = true) =>
        TryImplicit(value, source, target, out converted, out _, constant);

    // thrown is what an operator threw, where one did.
    private static bool TryImplicit(
        object value, Type source, Type target, out Converted converted, out Exception? thrown, bool constant = true)
    {
        thrown = null;
        converted = default;
        if (target == typeof(object) || target.IsInterface) return false;
        foreach (var (method, taken) in ImplicitOperators(source, target))
        {
            if (!TryStandard(value, source, taken, constant, out var from)) continue;
            try
            {
                converted = new(method.Invoke(null, [from]), ImplicitCost);
                return true;
            }
            // Overloads are still being chosen: one that cannot take the value does not stop the others.
            catch (TargetInvocationException e)
            {
                thrown = e.InnerException ?? e;
            }
        }

        return false;
    }

    // The op_Implicit methods of either type that give the target, each with what it takes.
    private static IEnumerable<(MethodInfo Method, Type Taken)> ImplicitOperators(Type source, Type target) =>
        ConversionsOf(target).Concat(ConversionsOf(source))
            .Where(m => m.Name == "op_Implicit" && target.IsAssignableFrom(m.ReturnType) && ProfileOf(m).Parameters is [_])
            .Select(m => (m, ProfileOf(m).Parameters[0].ParameterType));

    private static bool TryStandard(object value, Type source, Type target, bool constant, out object? result)
    {
        result = value;
        if (target.IsAssignableFrom(source)) return true;
        // A whole number that fits, as a constant of C# would.
        if (constant && value is long n && Integrals.FirstOrDefault(i => i.Type == target) is { Type: not null } integral)
        {
            if (n < integral.Min || n > integral.Max) return false;
            result = System.Convert.ChangeType(n, target);
            return true;
        }

        if (!Widenings.TryGetValue(source, out var wider) || !wider.Contains(target)) return false;
        result = System.Convert.ChangeType(value is char c ? (int)c : value, target);
        return true;
    }
}
