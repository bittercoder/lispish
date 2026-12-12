using System.Reflection;

namespace Lispish;

// What only code in a class that a program defined is meant to do.
internal static partial class DotNet
{
    public static bool IsBeingMade(Type type) => ContainsBuilder(type);

    /// <summary>
    /// Calls the base class's own version of a method, or of a property's get accessor, for a method of
    /// <paramref name="type"/>.
    /// </summary>
    public static SExprBase CallBase(Type type, string name, IReadOnlyList<SExprBase> args)
    {
        var receiver = Receiver(type, args[0], "base");
        var methods = new[] { BasePrefix + name, BasePrefix + "get_" + name }
            .Select(n => type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == n).ToArray<MethodBase>())
            .FirstOrDefault(found => found.Length > 0)
            ?? throw new EvalException($"{NameOf(type)} has no base member named {name} to call", default);
        return Invoke(methods, receiver, args.Skip(1).ToArray(), name);
    }

    /// <summary>Calls the handlers of an event that <paramref name="type"/> declares and stores them.</summary>
    public static SExprBase RaiseEvent(Type type, SExprBase target, string name, IReadOnlyList<SExprBase> args)
    {
        var receiver = Receiver(type, target, "raise-event");
        var field = type.GetField($"_event_{name}",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            ?? throw new EvalException($"{NameOf(type)} has no event named {name} that can be raised", default);

        return field.GetValue(receiver) is Delegate handlers
            ? Invoke([field.FieldType.GetMethod("Invoke")!], handlers, args, name)
            : NilValue.Instance;
    }

    private static object Receiver(Type type, SExprBase written, string what) =>
        written is DotNetObject { Value: var receiver } && type.IsInstanceOfType(receiver)
            ? receiver
            : throw new EvalException(
                $"{what} can only be used on an object of {NameOf(type)}, not {written.ToSyntax()}", default);
}
