using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>What an evaluator has worked out about a form, kept so that it is worked out once.</summary>
// Forms can outlive the evaluators that run them, as those of the core library do. What is kept here usually leads back
// to its evaluator, so it is the form that holds the table and the evaluator that is only a weak key in it. Held the
// other way round, by a table of the evaluator's own, a form that stays alive would keep the value alive, and through
// it the evaluator and the table itself, which would then never be freed.
internal static class FormCache<T> where T : class
{
    // A form that is no longer used takes its table with it.
    private static readonly ConditionalWeakTable<List, ConditionalWeakTable<Evaluator, T>> Forms = new();

    public static bool TryGet(List form, Evaluator evaluator, out T value)
    {
        value = null!;
        return Forms.TryGetValue(form, out var known) && known.TryGetValue(evaluator, out value!);
    }

    public static void Set(List form, Evaluator evaluator, T value) =>
        Forms.GetValue(form, static _ => new()).AddOrUpdate(evaluator, value);

    public static T GetOrAdd(List form, Evaluator evaluator, Func<Evaluator, T> make) =>
        Forms.GetValue(form, static _ => new()).GetValue(evaluator, make.Invoke);
}
