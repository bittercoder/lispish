using System.Reflection;

namespace Lispish;

internal static partial class DotNet
{
    /// <summary>Adds a handler to, or removes it from, the static event that <c>Type:Event</c> names.</summary>
    public static void ChangeStaticEvent(Symbol symbol, SExprBase handler, bool add)
    {
        var type = StaticType(symbol);
        var found = type.GetEvent(symbol.Name,
                BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            ?? throw new EvalException($"{symbol.Package} has no public static event named {symbol.Name}", default);
        Change(found, null, handler, add, symbol.ToSyntax());
    }

    /// <summary>Adds a handler to, or removes it from, the event that <c>.Event</c> names on an object.</summary>
    public static void ChangeEvent(string dotted, IReadOnlyList<SExprBase> args, SExprBase handler, bool add)
    {
        var receiver = Receiver(dotted, args);
        var type = MemberType(args[0], receiver);
        var found = args.Count == 1
            ? type.GetEvent(dotted[1..], BindingFlags.Public | BindingFlags.Instance)
            : null;
        Change(found ?? throw new EvalException(
            $"{NameOf(type)} has no public instance event named {dotted[1..]}", default), receiver, handler, add, dotted);
    }

    // The same function always gives the same delegate, made from how it was first added, which is how remove! finds what
    // add! added.
    private static void Change(EventInfo found, object? receiver, SExprBase handler, bool add, string name)
    {
        var type = found.EventHandlerType!;
        var subscriber = Evaluator.IsCallable(handler) && CanBeDelegate(handler, type, out _)
            ? DelegateFor(handler, type, null)
            : TryConvert(handler, type, out var converted) && converted.Value is Delegate made
                ? made
                : throw new EvalException($"{name} cannot be given {handler.ToSyntax()}", default);
        if (add) Handlers.AddOrUpdate(subscriber, true);
        Guard(name, () =>
        {
            (add ? found.AddMethod! : found.RemoveMethod!).Invoke(receiver, [subscriber]);
            return true;
        });
        // A handler that calls into an evaluator is taken off again when that is disposed.
        if (Evaluator.IsCallable(handler)) Evaluator.Current?.Subscribed(found, receiver, subscriber, add);
    }
}
