using System.Collections.Frozen;

namespace Lispish;

/// <summary>
/// The special forms an evaluator knows, by name. It does not change once made; <see cref="With"/> makes another with a
/// form more, so that which forms there are is something an evaluator, and later a module, is given.
/// </summary>
internal sealed class FormRegistry
{
    private readonly KeyValuePair<string, Evaluator.SpecialForm>[] _given;
    private readonly FrozenDictionary<string, Evaluator.SpecialForm> _forms;

    public FormRegistry(IEnumerable<KeyValuePair<string, Evaluator.SpecialForm>> forms)
    {
        _given = [.. forms];
        _forms = _given.ToFrozenDictionary(StringComparer.Ordinal);
        Names = [.. _given.Select(f => f.Key)];
    }

    /// <summary>The names of the forms, in the order they were given.</summary>
    public IReadOnlyList<string> Names { get; }

    public Evaluator.SpecialForm? Find(string name) => _forms.GetValueOrDefault(name);

    public bool Contains(string name) => _forms.ContainsKey(name);

    /// <summary>These forms and one more. It fails if there is a form of the name already.</summary>
    public FormRegistry With(string name, Evaluator.SpecialForm form) => new([.. _given, new(name, form)]);
}
