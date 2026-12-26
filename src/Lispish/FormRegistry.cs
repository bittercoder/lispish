using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Lispish;

/// <summary>
/// The special forms an evaluator knows, by name. It does not change once made; <see cref="With"/> makes another with a
/// form more, so that which forms there are is something an evaluator, and later a module, is given.
/// </summary>
internal sealed class FormRegistry
{
    // Looking a name up at every evaluation of a list is felt, so every name that some registry has a form for is given
    // a number, which a symbol remembers and each registry indexes its forms by. Only the names of forms are numbered,
    // so that the table does not grow with every name that is ever called.
    private static readonly ConcurrentDictionary<string, int> Ids = new(StringComparer.Ordinal);
    private static int _numbered;

    private readonly Evaluator.SpecialForm?[] _byId;

    // The shapes that macros of extensions declare. The tools read them as they read the library's, after what the
    // program itself has by the name.
    // Copied when added to, and never changed. A Dictionary, so that part of a text can be looked up as it is.
    private Dictionary<string, Evaluator.SpecialForm> _declared = new(StringComparer.Ordinal);

    public FormRegistry(IEnumerable<KeyValuePair<string, Evaluator.SpecialForm>> forms)
    {
        var named = new Dictionary<string, Evaluator.SpecialForm>(forms, StringComparer.Ordinal);
        Names = [.. named.Keys];
        foreach (var name in Names)
            NativeForms.Require(named[name].Evaluate is not null, "the special form {0} has nothing to run it", name);
        // lisp/name is each of the language's own forms, whatever the name has been bound to.
        var written = named.Concat(named.Where(form => !form.Value.FromHost)
            .Select(form => KeyValuePair.Create(Evaluator.OriginalPrefix + form.Key, form.Value))).ToList();
        var ids = written.Select(form => Number(form.Key)).ToArray();
        _byId = new Evaluator.SpecialForm?[ids.DefaultIfEmpty().Max() + 1];
        for (var i = 0; i < ids.Length; i++) _byId[ids[i]] = written[i].Value;
    }

    private FormRegistry(
        FormRegistry forms, Func<string, Evaluator.SpecialForm?>? macros, Func<string, bool>? taken)
    {
        (_byId, Names, Macros, Taken, _declared) = (forms._byId, forms.Names, macros, taken, forms._declared);
    }

    /// <summary>
    /// The shapes of the macros that a name means besides those of the text being looked at, for editing help; null
    /// where only the text's own and the library's are known. Nothing that runs code asks.
    /// </summary>
    public Func<string, Evaluator.SpecialForm?>? Macros { get; }

    /// <summary>
    /// Whether a name means a definition from outside the text, such as a required one, so that it is not the library's
    /// macro of that name, whether or not it declares a shape.
    /// </summary>
    public Func<string, bool>? Taken { get; }

    /// <summary>These forms, with what editing help knows of the macros there are.</summary>
    public FormRegistry WithMacros(Func<string, Evaluator.SpecialForm?> macros, Func<string, bool> taken) =>
        new(this, macros, taken);

    /// <summary>The shape that a macro of an extension declares for the name, or null.</summary>
    public Evaluator.SpecialForm? Declared(string name) => _declared.GetValueOrDefault(Evaluator.Unprefixed(name));

    public bool Declares(ReadOnlySpan<char> name)
    {
        if (_declared.Count == 0) return false;
        if (Evaluator.IsOriginal(name)) name = name[Evaluator.OriginalPrefix.Length..];
        return _declared.GetAlternateLookup<ReadOnlySpan<char>>().ContainsKey(name);
    }

    /// <summary>These forms, with the shape of a macro that an extension defines.</summary>
    public FormRegistry Declaring(string name, Evaluator.SpecialForm shape) =>
        new(this, Macros, Taken)
        {
            _declared = new Dictionary<string, Evaluator.SpecialForm>(_declared, StringComparer.Ordinal) { [name] = shape }
        };

    /// <summary>The number of a name that some registry has a form for, or 0.</summary>
    public static int IdOf(string name) => Ids.GetValueOrDefault(name);

    /// <summary>The same, which the symbol remembers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int IdOf(Symbol head)
    {
        // Above 0 is the name's number. Below, it had none when there were that many, so is asked again once there are
        // more, as one of them may be it.
        var id = head.FormId;
        if (id <= 0 && (id == 0 || id != -Volatile.Read(ref _numbered))) head.FormId = id = Look(head.Name);
        return id;
    }

    /// <summary>The names of the forms, in the order they were given.</summary>
    public IReadOnlyList<string> Names { get; }

    public Evaluator.SpecialForm? Find(string name) => Ids.TryGetValue(name, out var id) ? At(id) : null;

    /// <summary>The same, for a name that is part of a longer text.</summary>
    public Evaluator.SpecialForm? Find(ReadOnlySpan<char> name) =>
        Ids.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var id) ? At(id) : null;

    /// <summary>The form that the head of a list names.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Evaluator.SpecialForm? Find(Symbol head) => At(IdOf(head));

    public bool Contains(string name) => Find(name) is not null;

    /// <summary>These forms and one more. It fails if there is a form of the name already.</summary>
    public FormRegistry With(string name, Evaluator.SpecialForm form) =>
        With([KeyValuePair.Create(name, form)]);

    /// <summary>These forms and those given, after them.</summary>
    public FormRegistry With(params BuiltInForm[] forms) =>
        With(forms.Select(form => KeyValuePair.Create(form.Name, form.Descriptor)));

    /// <summary>These forms and those of each group, after them and in the order given. No name may be twice.</summary>
    public FormRegistry With(params IEnumerable<KeyValuePair<string, Evaluator.SpecialForm>>[] groups) =>
        new([.. Names.Select(n => KeyValuePair.Create(n, Find(n)!)), .. groups.SelectMany(group => group)])
        {
            _declared = _declared
        };

    private Evaluator.SpecialForm? At(int id) => (uint)id < (uint)_byId.Length ? _byId[id] : null;

    private static int Look(string name)
    {
        var numbered = Volatile.Read(ref _numbered); // before looking, so that a number given meanwhile is not missed
        return Ids.TryGetValue(name, out var id) ? id : -numbered;
    }

    // The count is raised only once the number can be found.
    private static int Number(string name)
    {
        lock (Ids)
        {
            if (Ids.TryGetValue(name, out var id)) return id;
            Ids[name] = id = _numbered + 1;
            Volatile.Write(ref _numbered, id);
            return id;
        }
    }
}
