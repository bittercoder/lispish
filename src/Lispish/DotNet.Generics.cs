using System.Reflection;

namespace Lispish;

// Gives generic methods their type arguments: those written after the name, or else ones the arguments imply.
internal static partial class DotNet
{
    // "Empty<System.Int32>" is the method Empty with the type argument given.
    private static (string Name, Type[]? TypeArguments) SplitMethodName(string written)
    {
        if (!TypeNames.TrySplitGeneric(written, out var definition, out var arguments)) return (written, null);

        var types = arguments
            .Select(a => TryFindArgument(a, out var type) ? type : throw UnknownType(a, default))
            .ToArray();
        return (definition[..definition.IndexOf('<')], types);
    }

    private static string WithTypeArguments(string name, Type[] types) =>
        $"{name}<{string.Join(",", types.Select(NameOf))}>";

    // The method with its type arguments, or null if it can't take them or they can't all be worked out.
    private static MethodBase? Close(
        MethodBase method, Type[]? given, IReadOnlyList<SExprBase> args, bool emptyTarget)
    {
        if (method is not MethodInfo { IsGenericMethodDefinition: true } definition)
            return given is null ? method : null;

        var arguments = given ?? Infer(definition, args, emptyTarget);
        return arguments is null || arguments.Length != ProfileOf(definition).GenericArity
            ? null
            : CloseOver(definition, arguments);
    }

    private static Type[]? Infer(MethodInfo method, IReadOnlyList<SExprBase> args, bool emptyTarget)
    {
        var inputs = ProfileOf(method).Inputs;
        var expands = inputs is [.., var last] && last.IsDefined(typeof(ParamArrayAttribute));

        var pairs = new System.Collections.Generic.List<(Type Wanted, Type Given)>();
        // The places in pairs of the integers that no cast is written for, by the type parameter that each is given as.
        var integers = new System.Collections.Generic.List<(Type Wanted, int At)>();
        for (var i = 0; i < args.Count; i++)
        {
            // A cast says what the type is, even of nil. Otherwise nil says nothing about a type, and a function nothing until it has run.
            var natural = Passed(args[i]);
            var typed = (args[i] as TypedValue)?.Type;
            if (IsFunction(args[i]) || typed is null && natural is null) continue;
            if (Evaluator.IsLookup(args[i]) && i < inputs.Length && Signature(ValueType(inputs[i])) is not null) continue;
            Type wanted;
            if (expands && i >= inputs.Length - 1 && !(args.Count == inputs.Length && natural is Array))
                wanted = inputs[^1].ParameterType.GetElementType()!;
            else if (i < inputs.Length) wanted = ValueType(inputs[i]);
            else return null;
            // A string is read as a span of its characters.
            var given = IsSpan(wanted) && natural is string ? typeof(char[]) : typed ?? natural!.GetType();
            // A list stands for a collection wherever a collection is wanted, not just T.
            if (args[i] is MapValue map && DictionaryTypes(wanted) is not null)
                given = typeof(Dictionary<,>).MakeGenericType(SharedItemType(map.Items.Keys), SharedItemType(map.Items.Values));
            else if (args[i] is SetValue set && SetElement(wanted) is not null)
                given = typeof(HashSet<>).MakeGenericType(SharedItemType(set.Items));
            else if (IsList(args[i]) && !wanted.IsGenericMethodParameter)
            {
                if (ArrayTypeOf(args[i]) is not { } array) continue;
                given = array;
            }

            if (wanted.IsGenericMethodParameter && args[i] is IntValue) integers.Add((wanted, pairs.Count));
            pairs.Add((wanted, given));
        }

        // Integers of two sizes, or a sized and a plain one, are one T only as long, which holds both.
        foreach (var same in integers.GroupBy(n => n.Wanted))
            if (same.Select(n => pairs[n.At].Given).Distinct().Skip(1).Any())
                foreach (var (wanted, at) in same)
                    pairs[at] = (wanted, typeof(long));

        var found = new Type?[ProfileOf(method).GenericArity];
        // Types inside others, such as the T of IEnumerable<T>, can only be what they are, so they are settled first.
        // An argument that is just T may yet be converted.
        foreach (var (wanted, given) in pairs.OrderBy(p => p.Wanted.IsGenericMethodParameter))
            Unify(wanted, given, found);

        // A type that only a function's delegate mentions, such as what Select gives, is taken to be object.
        for (var i = 0; i < args.Count && i < inputs.Length; i++)
        {
            if (!Evaluator.IsCallable(args[i]) || Signature(ValueType(inputs[i])) is not { } signature) continue;
            foreach (var type in signature.GetParameters().Select(p => p.ParameterType).Append(signature.ReturnType))
                FillWithObject(type, found);
        }

        // Nor has an empty vector, map or set any items to say what they are, however the method is called.
        for (var i = 0; i < args.Count && i < inputs.Length; i++)
            if (args[i] is VectorValue { Items.IsEmpty: true } or MapValue { Count: 0 } or SetValue { Count: 0 })
                FillWithObject(ValueType(inputs[i]), found);

        // An empty list that an extension method is used on has no items to say what they are.
        if (emptyTarget && inputs.Length > 0) FillWithObject(ValueType(inputs[0]), found);

        return found.Any(t => t is null) ? null : (Type[])found!;
    }

    private static Type SharedItemType(IEnumerable<SExprBase> items) =>
        ArrayTypeOf(new List(items.ToArray()))?.GetElementType() ?? typeof(object);

    private static void FillWithObject(Type type, Type?[] found)
    {
        if (type.IsGenericMethodParameter) found[type.GenericParameterPosition] ??= typeof(object);
        else if (type.ContainsGenericParameters)
            foreach (var argument in type.IsGenericType ? type.GetGenericArguments() : [type.GetElementType()!])
                FillWithObject(argument, found);
    }

    private static void Unify(Type wanted, Type given, Type?[] found)
    {
        if (wanted.IsGenericMethodParameter)
        {
            ref var bound = ref found[wanted.GenericParameterPosition];
            if (bound is null || given != bound && given.IsAssignableFrom(bound)) bound = given;
            return;
        }

        if (!wanted.ContainsGenericParameters) return;

        if (IsSpan(wanted))
        {
            if (given.IsArray) Unify(wanted.GetGenericArguments()[0], given.GetElementType()!, found);
            return;
        }

        if (wanted.IsArray)
        {
            if (given.IsArray) Unify(wanted.GetElementType()!, given.GetElementType()!, found);
            return;
        }

        // A list, which is given as an array, can also make a collection such as List<T>.
        if (given.IsArray && wanted.IsClass && wanted.GetGenericArguments() is [var item])
        {
            Unify(item, given.GetElementType()!, found);
            return;
        }

        var definition = wanted.GetGenericTypeDefinition();
        var match = Ancestors(given).FirstOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == definition);
        if (match is null) return;

        foreach (var (inner, actual) in wanted.GetGenericArguments().Zip(match.GetGenericArguments()))
            Unify(inner, actual, found);
    }

    private static IEnumerable<Type> Ancestors(Type type)
    {
        for (var t = type; t is not null; t = t.BaseType) yield return t;
        foreach (var implemented in type.GetInterfaces()) yield return implemented;
    }
}
