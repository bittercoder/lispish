using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// What an evaluator has worked out about something that others may use too, such as a form, kept so that it is worked
/// out once.
/// </summary>
// The keys can outlive the evaluators, as the forms of the core library and the functions for .NET's static methods do.
// What is kept here usually leads back to its evaluator, so it is the key that holds the table and the evaluator that
// is only a weak key in it. Held the other way round, by a table of the evaluator's own, a key that stays alive would
// keep the value alive, and through it the evaluator and the table itself, which would then never be freed.
internal static class PerEvaluator<TKey, TValue> where TKey : class where TValue : class
{
    // A key that is no longer used takes its table with it.
    private static readonly ConditionalWeakTable<TKey, ConditionalWeakTable<Evaluator, TValue>> Tables = new();

    public static bool TryGet(TKey key, Evaluator evaluator, out TValue value)
    {
        value = null!;
        return Tables.TryGetValue(key, out var known) && known.TryGetValue(evaluator, out value!);
    }

    public static void Set(TKey key, Evaluator evaluator, TValue value) =>
        Tables.GetValue(key, static _ => new()).AddOrUpdate(evaluator, value);

    public static TValue GetOrAdd(TKey key, Evaluator evaluator, Func<Evaluator, TValue> make) =>
        Tables.GetValue(key, static _ => new()).GetValue(evaluator, make.Invoke);
}
