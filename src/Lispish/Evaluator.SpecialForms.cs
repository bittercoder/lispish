using P = Lispish.CoreFormParts;

namespace Lispish;

public sealed partial class Evaluator
{
    /// <summary>
    /// How a special form is written, and what it does. <paramref name="Types"/> names the parameters of the signature that
    /// are written as a type, so that only types are offered there.
    /// </summary>
    public sealed record SpecialForm(string Signature, string Doc, params string[] Types)
    {
        /// <summary>
        /// The parts the form has, which say how few and how many it takes and what a missing one is called; null where
        /// that is not described.
        /// </summary>
        public IReadOnlyList<FormPart>? Parts
        {
            get => _parts;
            init
            {
                // A host's mistake rather than a program's, so these are not among the errors a .lsp case can raise.
                if (value is not null)
                {
                    ArgumentOutOfRangeException.ThrowIfNotEqual(
                        value.Where(p => p.Positional).SkipWhile(p => !p.Optional).Count(p => !p.Optional), 0,
                        "required parts after an optional one");
                    ArgumentOutOfRangeException.ThrowIfGreaterThan(
                        value.Count(p => p.Positional && p.Repeats), 1, "repeating parts");
                }

                _parts = value;
                _words = value is null ? [] : [.. value.Select(p => p.Word).OfType<string>()];
                _firstWord = value?.TakeWhile(p => p.Word is null).Count() ?? 0;
                _mayRefuse = value is null || value.Any(RefusesAwait);
                (_shape, _valuesAt) = ShapeOfValues(value);
                Recount();
            }
        }

        /// <summary>
        /// How few and how many parts there are, and what a missing one is called, where the <see cref="Parts"/> do not
        /// say: a form that repeats a group of them, may leave one out before another, or is written in more than one way.
        /// </summary>
        internal Arity? Arity
        {
            get => _arity;
            init
            {
                _arity = value;
                Recount();
            }
        }

        // Worked out again from whichever says, as a copy made with "with" may take either away.
        private void Recount() => (_fewest, _most) =
            _arity is { } said ? (said.Fewest, said.Most)
            : _parts is { } parts
                // A clause or an option may be written besides the parts that are counted.
                ? (parts.Count(p => p.Positional && !p.Optional),
                    parts.Any(p => p.Repeats || !p.Positional) ? int.MaxValue : parts.Count)
                : (0, int.MaxValue);

        // Worked out once, as a form is checked each time it is run.
        private readonly IReadOnlyList<FormPart>? _parts;
        private readonly Arity? _arity;
        private readonly bool _mayRefuse = true;
        private readonly ValueShape _shape;
        private readonly int _valuesAt;
        private int _fewest;
        private int _most = int.MaxValue;
        private readonly string[] _words = [];
        private readonly int _firstWord;

        /// <summary>The parts of a form whose first is written as a list, where that is another way to write it.</summary>
        internal IReadOnlyList<FormPart>? SignatureParts { get; init; }

        /// <summary>The parts that what is written is to be matched against.</summary>
        internal IReadOnlyList<FormPart>? PartsOf(List form) =>
            SignatureParts is not null && !form.Rest.IsEmpty && form.Rest.First is List ? SignatureParts : _parts;

        /// <summary>
        /// Refuses an option of a name the form does not have, before an async function evaluates what follows it.
        /// </summary>
        internal Action<List>? CheckNames { get; init; }

        /// <summary>How it is run where there is something to wait for.</summary>
        internal Waiting Waiting { get; init; }

        /// <summary>Whether it may have to wait though nothing in it is written await.</summary>
        internal bool MayWait { get; init; }

        /// <summary>What runs it, if it was given to this evaluator by <see cref="DefineForm"/>.</summary>
        internal NativeRunner? Native { get; init; }

        /// <summary>Whether it makes a function, which may call itself by the name it is bound to.</summary>
        internal bool MakesFunction { get; init; }

        /// <summary>Whether it has a part that an await may be written in and yet not be waited for before the form.</summary>
        internal bool MayRefuseAwait => _mayRefuse;

        /// <summary>
        /// Where the values are, for the forms that are simple enough that they need not be matched part by part each
        /// time, and the first item that is one.
        /// </summary>
        internal ValueShape Shape => _shape;

        internal int ValuesAt => _valuesAt;

        /// <summary>Whether the values from there on are given to a .NET member.</summary>
        internal bool ValuesAreArguments => _shape == ValueShape.FromOn && _parts![^1].GivenToMember;

        private static (ValueShape, int) ShapeOfValues(IReadOnlyList<FormPart>? parts)
        {
            if (parts is null || parts.Any(p => !p.Positional || p.Parts is not null)) return default;
            if (parts is [{ Special: PartSpecial.Place }, { Role: PartRole.Value, Special: PartSpecial.None, Repeats: false }])
                return (ValueShape.PlaceThenValue, 2);

            // Names and types, then values.
            var first = 0;
            while (first < parts.Count && parts[first] is { Role: PartRole.Data, Repeats: false }) first++;
            if (first == parts.Count || parts[first].Role != PartRole.Value
                || parts.Any(p => p.Special != PartSpecial.None))
                return default;
            var (value, rest) = (parts[first], parts.Skip(first + 1).ToArray());
            if (!value.GivenToMember && !value.Repeats && rest.All(p => p.Role == PartRole.Data))
                return (ValueShape.One, first + 1);
            return parts[^1].Repeats && rest.All(p => p.Role == PartRole.Value && p.GivenToMember == value.GivenToMember)
                ? (ValueShape.FromOn, first + 1)
                : default;
        }

        private static bool RefusesAwait(FormPart part) =>
            part.Role == PartRole.Code && !part.IsDeferred && part.Parts is null || part.Parts?.Any(RefusesAwait) == true;

        internal int Fewest => _fewest;

        internal int Most => _most;

        /// <summary>The words of the parts, and the place of the first part that has one.</summary>
        internal string[] Words => _words;

        internal int FirstWord => _firstWord;

        /// <summary>What to write, shown when the form is written wrongly.</summary>
        public string? Example { get; init; }

        /// <summary>Runs the form. A <see cref="FormRegistry"/> takes no descriptor without it.</summary>
        internal FormEvaluation Evaluate { get; init; } = null!;

        /// <summary>
        /// Raises the error for a form that is not written as it should be, or null. It is made before the form is
        /// run, and by an editor that does not run it.
        /// </summary>
        internal FormCheck? Check { get; init; }

        /// <summary>
        /// What an editor checks besides <see cref="Check"/>: what running the form finds wrong with how it is written
        /// as it goes. Null where there is nothing more.
        /// </summary>
        internal FormStaticCheck? CheckStatically { get; init; }

        /// <summary>
        /// The words that, written before a value, are taken for the name of the part it is, and left out of the form
        /// that is offered in its place; null where none are.
        /// </summary>
        internal string[]? WrittenParts { get; init; }

        /// <summary>
        /// Whether what is left without those words is a form that would do, where that is more than having as many
        /// parts as the form takes.
        /// </summary>
        internal Func<SExprBase[], bool>? Fits { get; init; }

        internal bool Takes(int parts) => parts >= Fewest && parts <= Most;

        /// <summary>Whether a program's own definition of the name may be called in place of the form.</summary>
        internal Redefinition Redefinable { get; init; }
    }

    /// <summary>How few and how many parts there are, and what a missing one of the first of them is called.</summary>
    internal sealed record Arity(int Fewest, int Most, params string[] Names)
    {
        /// <summary>For a form that says for itself what is wrong with how many it is given.</summary>
        public static Arity Unchecked { get; } = new(0, int.MaxValue);
    }

    /// <summary>Where the values of a form are, where that is simply said.</summary>
    internal enum ValueShape
    {
        /// <summary>Each part is to be matched.</summary>
        General,

        /// <summary>One item is a value.</summary>
        One,

        /// <summary>Every item from one on is a value.</summary>
        FromOn,

        /// <summary>A place to write to, then a value.</summary>
        PlaceThenValue
    }

    // The form checked against its parts before it is run: that there are as many as it takes, and that no part's word
    // is written where its value goes. The check is a delegate like any other, which the runtime can then inline, and
    // holds the descriptor, which would otherwise have to be found each time.
    // It is applied last: the check holds the descriptor it is given, so a copy made from the result with other Parts
    // would still be checked against these.
    internal static SpecialForm CheckedByParts(SpecialForm form)
    {
        ArgumentNullException.ThrowIfNull(form.Parts, nameof(form));
        return form with { Check = (context, written) => context.CheckParts(written, form) };
    }

    // Every special form is in a group, declared beside what runs it, with its doc; the registry is made from the
    // groups, so no form can be added without one. A group is a property rather than a field, as the order in which
    // the fields of different files are made is not defined. The editor reads each signature (see FormHelp): a
    // parameter written as Type, or type, offers only types, and a word written as :keyword in brackets is offered as a
    // keyword. Write them that way and completion and signature help follow. Evaluate is given a lambda rather than a
    // method, as a delegate of a static method is slower to call.

    private static Dictionary<string, SpecialForm> TypeForms => new()
    {
        ["defrecord"] = new("(defrecord name (field...))", "Binds a constructor (name), a predicate (name?) and an accessor for each field (name-field).") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalDefrecord(form, context.KernelScope)), Example = "(defrecord book (title author))", WrittenParts = ["name", "field", "fields"], Fits = static f => f.Length == 3 && f[1] is Symbol && f[2] is List, Parts = [FormPart.Data("name"), FormPart.Data("list of fields")] },
        ["defexception"] = new("(defexception Name [:base Type] (field...))", "Makes a .NET exception class, which Name stands for. A field is a name, or (name Type).", "Type") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, context.KernelEvaluator.EvalDefexception)), Parts = [FormPart.Data("name"), FormPart.Data("[rest...]")], Arity = new(2, 4, "name", "list of fields") },
        ["defclass"] = new("(defclass Name option... member...)", "Makes a public .NET class, which Name stands for in the current scope. Methods run their bodies as functions.") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, context.KernelEvaluator.EvalDefclass)), Redefinable = Redefinition.ByModuleMacro, Parts = [.. P.WithMembers("more", FormPart.Data("name"))] },
        ["definterface"] = new("(definterface Name member...)", "Makes a public .NET interface, which Name stands for in the current scope.") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, context.KernelEvaluator.EvalDefinterface)), Parts = [.. P.WithMembers("member", FormPart.Data("name"))] },
        ["reify"] = new("(reify clause...)", "Makes one object of a class that has no name, whose methods see the variables around it.") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, context.KernelEvaluator.EvalReify)), Parts = [.. P.ReifyParts], Arity = Arity.Unchecked, Waiting = Waiting.Reify },
        ["base"] = new("(base .Method object argument...)", "In a method of a class made by defclass, calls the base class's method.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalBase(form, context.KernelScope)), Parts = [FormPart.Data(".Method"), P.Argument("object"), P.Argument("[argument...]")] },
        ["raise-event"] = new("(raise-event object Name argument...)", "In a method of a class made by defclass, raises the event Name of object.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalRaiseEvent(form, context.KernelScope)), Parts = [P.Value("object"), FormPart.Data("name of the event"), P.Argument("[argument...]")] },
        ["defgeneric"] = new("(defgeneric name (parameter...))", "Binds a generic function with no methods in the current scope.") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, EvalDefgeneric)), Parts = [FormPart.Data("name"), FormPart.Data("list of parameters"), FormPart.Data("[doc]")] },
        ["defmethod"] = new("(defmethod name (parameter...) body...)", "Adds a method to a generic function. A parameter is a name, or (name type) to specialise it.") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, EvalDefmethod)), Redefinable = Redefinition.ByModuleMacro, Parts = [FormPart.Data("name"), FormPart.Binds("list of parameters"), P.Deferred("body...")] },
        ["defprotocol"] = new("(defprotocol name (function (parameter...))...)", "Declares a generic function for each signature.") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, EvalDefprotocol)), Parts = [FormPart.Data("name"), FormPart.Data("[signature...]")] },
        ["extend"] = new("(extend type protocol (function (parameter...) body...)...)", "Adds methods of a protocol's functions, specialised on the first parameter, for a type.", "type") { Evaluate = static (context, form) => Step.Value(Reading(form, context.KernelScope, context.KernelEvaluator.EvalExtend)), Parts = [FormPart.Data("type"), P.Value("protocol"), P.Group("[method...]", FormPart.Data("name"), P.Parameters("list of parameters"), P.Deferred("[body...]"))] }
    };

    private static Dictionary<string, SpecialForm> ReflectionForms => new()
    {
        ["reflect"] = new("(reflect type [:static|:instance|:all] [option...])", "Lists the public properties, fields, events and methods of a .NET type.", "type") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalReflect(form, context.KernelScope)), CheckNames = static form => CheckOptionNames(form.Rest.Rest, "reflect", "static", "instance", "all"), Parts = [FormPart.Data("type"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "type") },
        ["namespaces"] = new("(namespaces [namespace] [:recursive] [option...])", "Lists the .NET namespaces directly inside one, or the top level ones.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalNamespaces(form, context.KernelScope)), CheckNames = static form => CheckOptionNames(form.Rest.IsEmpty || form.Rest.First is KeywordValue ? form.Rest : form.Rest.Rest, "namespaces", "recursive"), Parts = [P.NameOrValue("[namespace]"), P.Value("[option...]")], Arity = Arity.Unchecked },
        ["types"] = new("(types namespace [:recursive] [option...])", "Lists the public types in a .NET namespace, leaving out those nested in other types.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalTypes(form, context.KernelScope)), CheckNames = static form => CheckOptionNames(form.Rest.Rest, "types", "recursive"), Parts = [P.NameOrValue("namespace"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "namespace") },
        ["names"] = new("(names [:kind...] [option...])", "Lists what can be named where it is called, each as a name and its kind.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalNames(form, context.KernelScope)), CheckNames = static form => CheckOptionNames(form.Rest, "names", Kinds), Parts = [P.Value("[option...]")], Arity = Arity.Unchecked },
        ["modules"] = new("(modules)", "Lists, in order, the names of the modules that have been loaded.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalModules(form)), Parts = [] }
    };

    private static Dictionary<string, SpecialForm> CollectionForms => new()
    {
        ["new"] = new("(new Type argument...)", "Makes a .NET object.", "Type") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalNew(form, context.KernelScope)), Example = "(new System.Text.StringBuilder \"a\")", WrittenParts = ["Type", "type"], Fits = static f => f.Length >= 2 && f[1] is Symbol, Parts = [FormPart.Data("type"), P.Argument("[argument...]")] },
        ["mutable-dict"] = new("(mutable-dict [(KeyType ValueType)] (key value)...)", "Makes a .NET Dictionary. With no types written, they are those the keys and values share, or else object.", "KeyType", "ValueType") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalDict(form, context.KernelScope)), Redefinable = Redefinition.ByAnyBinding, Parts = [P.Group("[entry...]", P.Value("key"), P.Value("value"))], Arity = Arity.Unchecked, Waiting = Waiting.Dictionary },
        ["mutable-set"] = new("(mutable-set [Type] item...)", "Makes a .NET HashSet. With no type written, it is the one the items share, or else object.", "Type") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalHashSet(form, context.KernelScope)), Redefinable = Redefinition.ByAnyBinding, Parts = [P.Value("[item...]")], Arity = Arity.Unchecked, Waiting = Waiting.HashSet }
    };

    private static Dictionary<string, SpecialForm> CastForms => new()
    {
        ["cast"] = new("(cast Type value)", "Converts the value to the .NET type, and fails if it can't be.", "Type") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalCastValue(form, context.KernelScope)), WrittenParts = ["Type", "type", "value"], Parts = [FormPart.Data("type"), P.Value("value")] },
        ["as"] = new("(as Type value)", "Gives the value if it is already the .NET type, or can be passed as one unchanged, and otherwise nil.", "Type") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalCastValue(form, context.KernelScope)), WrittenParts = ["Type", "type", "value"], Parts = [FormPart.Data("type"), P.Value("value")] },
        ["typeof"] = new("(typeof Type)", "Gives the .NET type, to be passed to a function such as instance?.", "Type") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalTypeof(form, context.KernelScope)), WrittenParts = ["Type", "type"], Parts = [FormPart.Data("type")] },
        ["defunion-types"] = new("(defunion-types Name Type...)", "Makes a union of .NET types, which needs .NET 11 or later.", "Type") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalDefunionTypes(form, context.KernelScope)), Parts = [FormPart.Data("[name]"), P.AnyClause(":members", P.Method), FormPart.Data("[type...]")], Arity = Arity.Unchecked }
    };

    // The order is what completions and listings show.
    internal static FormRegistry CoreForms { get; } = new FormRegistry([]).With(
        QuotingForms,
        DefineForms,
        MacroForms,
        TypeForms,
        LambdaForms,
        AwaitForms,
        ReflectionForms,
        LazyForms.Forms,
        CollectionForms,
        WritingForms,
        CastForms,
        ExceptionForms,
        RaisingForms,
        UsingForms,
        ImportForms,
        ModuleForms,
        ControlForms.Forms);

    /// <summary>How a special form is written and what it does; null if the name is not one.</summary>
    public static SpecialForm? SpecialFormOf(string name) => CoreForms.Find(name);

    /// <summary>The names that are handled by the evaluator itself, rather than being bound to anything.</summary>
    public static IReadOnlyList<string> SpecialForms { get; } = CoreForms.Names;
}
