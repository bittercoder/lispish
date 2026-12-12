using System.Reflection;

namespace Lispish;

// What only code in a class that a program defined is meant to do.
internal static partial class DotNet
{
    public static bool IsBeingMade(Type type) => ContainsBuilder(type);

    /// <summary>Calls the base class's own version of a method, or of a property's get accessor.</summary>
    public static SExprBase CallBase(string name, IReadOnlyList<SExprBase> args)
    {
        var receiver = (args[0] as DotNetObject)?.Value
            ?? throw new EvalException($"base cannot be used on {args[0].ToSyntax()}", default);
        var methods = new[] { BasePrefix + name, BasePrefix + "get_" + name }
            .Select(n => receiver.GetType().GetMethods().Where(m => m.Name == n).ToArray<MethodBase>())
            .FirstOrDefault(found => found.Length > 0)
            ?? throw new EvalException(
                $"{NameOf(receiver.GetType())} has no base member named {name} to call", default);
        return Invoke(methods, receiver, args.Skip(1).ToArray(), name);
    }

    /// <summary>Calls the handlers of an event that stores them.</summary>
    public static SExprBase RaiseEvent(SExprBase target, string name, IReadOnlyList<SExprBase> args)
    {
        var receiver = (target as DotNetObject)?.Value;
        FieldInfo? field = null;
        for (var type = receiver?.GetType(); type is not null && field is null; type = type.BaseType)
            field = type.GetField($"_event_{name}",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        if (field is null)
            throw new EvalException($"{target.ToSyntax()} has no event named {name} that can be raised", default);

        return field.GetValue(receiver) is Delegate handlers
            ? Invoke([field.FieldType.GetMethod("Invoke")!], handlers, args, name)
            : NilValue.Instance;
    }
}
