using System.Collections.Frozen;

namespace Lispish;

/// <summary>
/// The special forms an evaluator knows, by name. It does not change once made; <see cref="With"/> makes another with a
/// form more, so that which forms there are is something an evaluator, and later a module, is given.
/// </summary>
internal sealed class FormRegistry
{
    private readonly KeyValuePair<string, Evaluator.SpecialForm>[] _given;
    private readonly FrozenDictionary<string, byte> _slots;

    // The forms by their slots. The first two slots are for a symbol that has not been asked about, and for one whose
    // name is not a form's.
    private readonly Evaluator.SpecialForm?[] _forms;

    // Looking a name up at every evaluation of a list is felt, so a symbol remembers the slot its name has. Only the
    // registry that evaluators share writes there, as a slot means nothing to another.
    private readonly bool _shared;

    private const byte Unasked = 0, NotAForm = 1;

    private FormRegistry(IEnumerable<KeyValuePair<string, Evaluator.SpecialForm>> forms, bool shared)
    {
        _given = [.. forms];
        _forms = [null, null, .. _given.Select(f => f.Value)];
        _slots = _given.Select((f, i) => KeyValuePair.Create(f.Key, checked((byte)(i + 2))))
            .ToFrozenDictionary(StringComparer.Ordinal);
        _shared = shared;
        Names = [.. _given.Select(f => f.Key)];
    }

    /// <summary>The registry that evaluators have unless they are given another. There is to be one in a process.</summary>
    public static FormRegistry Shared(IEnumerable<KeyValuePair<string, Evaluator.SpecialForm>> forms) => new(forms, true);

    /// <summary>The names of the forms, in the order they were given.</summary>
    public IReadOnlyList<string> Names { get; }

    public Evaluator.SpecialForm? Find(string name) => _forms[Slot(name)];

    /// <summary>The form that the head of a list names.</summary>
    public Evaluator.SpecialForm? Find(Symbol head)
    {
        if (!_shared) return Find(head.Name);

        var slot = head.FormSlot;
        if (slot == Unasked) head.FormSlot = slot = Slot(head.Name);
        return _forms[slot];
    }

    public bool Contains(string name) => _slots.ContainsKey(name);

    /// <summary>These forms and one more. It fails if there is a form of the name already.</summary>
    public FormRegistry With(string name, Evaluator.SpecialForm form) => new([.. _given, new(name, form)], false);

    private byte Slot(string name) => _slots.TryGetValue(name, out var slot) ? slot : NotAForm;
}
