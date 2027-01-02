namespace Lispish;

public sealed partial class Evaluator
{
    internal const string DefconversionUsage = "(defconversion :explicit? [(name :type From)] :returns To body...)";

    private const string DefconversionExample =
        "Write it as (defconversion [(c :type Celsius)] :returns Fahrenheit (Fahrenheit (+ 32.0 (* 1.8 (:degrees c))))).";

    private readonly Conversions _conversions = new();

    // A copy, for what adds to it the conversions of text that has not run.
    internal Conversions ConversionsInSession() => _conversions.Copy();

    internal sealed record ConversionSource(
        bool Explicit, Symbol Parameter, Symbol From, Symbol To, SExprBase Vector, List Body);

    /// <summary>The parts of <c>defconversion</c>, checked as far as they can be without running it.</summary>
    internal static ConversionSource ReadDefconversion(List form)
    {
        var items = form.ToArray();
        var at = 1;
        var isExplicit = false;
        if (items.Length > 1 && items[1] is KeywordValue flag)
        {
            if (flag.Name != "explicit")
                throw BadConversion($"defconversion takes :explicit, got :{flag.Name}", flag, "this is not :explicit",
                    "Write :explicit for a conversion that only cast and :accepts use, or nothing.");
            (isExplicit, at) = (true, 2);
        }

        SExprBase Part(int i) => i < items.Length ? items[i] : form;

        if (at >= items.Length || BindingList.Items(items[at])?.ToArray() is not { } parameters)
            throw BadConversion($"defconversion expects {DefconversionUsage}", Part(at),
                "this is not a vector of one parameter", DefconversionExample);
        if (parameters is not [List annotated] || !TypeSyntax.IsAnnotated(annotated))
            throw OneParameter(items[at]);
        RefuseAdmission(annotated, "the parameter of a conversion");
        var (name, from) = TypeSyntax.Split(annotated);
        if (name is not Symbol parameter) throw OneParameter(annotated);

        static EvalException OneParameter(SExprBase at) => BadConversion("defconversion takes one parameter with a type", at,
            "this is not one typed parameter", "Write the type to convert from, as in [(c :type Celsius)].");

        if (at + 2 >= items.Length || items[at + 1] is not KeywordValue { Name: "returns" })
            throw BadConversion("defconversion needs :returns and the type to convert to", Part(at + 1),
                ":returns was expected here", "Write :returns after the parameter, as in :returns Fahrenheit.");
        if (from is not Symbol source)
            throw BadConversion($"defconversion converts from a type with a name, got {from!.ToSyntax()}", from,
                "this is not the name of a type", "Name a record, a union, a class or a built-in type.");
        if (items[at + 2] is not Symbol target)
            throw BadConversion($"defconversion converts to a type with a name, got {items[at + 2].ToSyntax()}", items[at + 2],
                "this is not the name of a type", "Name a record, a union, a class or a built-in type.");
        if (at + 3 >= items.Length)
            throw BadConversion("defconversion has no body", items[at + 2], "nothing follows the type",
                "Write how to make the new value after the type.");

        var body = form;
        for (var i = 0; i <= at; i++) body = body.Rest;
        return new ConversionSource(isExplicit, parameter, source, target, items[at], body);
    }

    private static EvalException BadConversion(string message, SExprBase at, string label, string hint) =>
        new(message, at.Position)
        {
            Explain = _ => new Diagnostic("Bad conversion")
            {
                Primary = new Label(default, label),
                Hint = hint
            }
        };

    internal SExprBase EvalDefconversion(List form, Environment env)
    {
        var source = ReadDefconversion(form);
        var from = ReadType(source.From, env);
        var to = ReadType(source.To, env);
        var fromKey = ConvertibleKey(from, source.From, source: true);
        var toKey = ConvertibleKey(to, source.To, source: false);
        if (!IsOwn(from, env) && !IsOwn(to, env))
            throw BadConversion(
                $"defconversion: neither {source.From.Name} nor {source.To.Name} is defined here", source.To,
                env.ModuleName is { } module ? $"neither type is from the module {module}" : "neither type is this program's",
                "Write the conversion in the module that defines one of the two types.");
        if (AlreadyFits(fromKey, toKey))
            throw BadConversion($"defconversion: {source.From.Name} to {source.To.Name} needs no conversion", source.To,
                "a value of the one type fits the other already", "Take the conversion out.");

        var pair = $"{source.From.Name} to {source.To.Name}";
        var text = form.ToSyntax();
        if (_conversions.Between(fromKey, toKey) is { } declared)
        {
            if (declared.Written == text) return NilValue.Instance;
            if (!IsLaterReading(form.Position, declared.At))
                throw new EvalException($"defconversion: there is a conversion from {pair} already", form.Position)
                {
                    Explain = _ => new Diagnostic("Bad conversion")
                    {
                        Primary = new Label(default, "this is a second one"),
                        Secondary = declared.At.IsKnown ? [new Label(declared.At, "the first one")] : [],
                        Hint = "Keep one conversion for each pair of types."
                    }
                };
        }

        var named = $"the conversion from {pair}";
        var closure = MakeClosure(named, BindingList.Of(source.Vector, "defconversion")!, source.Body, env,
            form.Position);
        // A conversion is one step, so what it gives is not converted again.
        closure = closure with { Returns = closure.Returns! with { Admission = new Admission(true, true, false) } };
        if (!source.Explicit)
            RequirePureAt(closure, source.To, $"The conversion from {pair}", _ => true, "a conversion cannot do this",
                "Take the call out, or write (defconversion :explicit ...), which only cast and :accepts use.",
                "Bad conversion");

        _conversions.Add(new UserConversion(ImplicitConversion.NameOf(from), ImplicitConversion.NameOf(to), source.Explicit)
        {
            FromKey = fromKey, ToKey = toKey, FromModule = ModuleOf(from), ToModule = ModuleOf(to), Function = closure, Written = text, At = form.Position
        });
        return NilValue.Instance;
    }

    private static readonly string[] Unconvertible = ["Any", "Object", "Number", "Seq", "Function", "nil", "System.Object"];

    private object ConvertibleKey(TypeExpr type, Symbol written, bool source)
    {
        var key = type is NamedType named && Unconvertible.Contains(named.Name) ? null : Conversions.KeyOf(type);
        // Every whole number arrives as an Integer, so nothing arrives as a sized type.
        var sized = source && key is Type whole && whole != typeof(long) && whole != typeof(byte)
                    && whole != typeof(decimal) && DotNet.WholeTypes.Contains(whole);
        // A value is converted from its own type, which an abstract class never is.
        var abstracted = source && key is Type { IsAbstract: true, IsInterface: false };
        if (abstracted || key is null or Type { IsInterface: true } || key is Type found && found == typeof(object) || sized)
            throw BadConversion(
                $"defconversion cannot convert {(source ? "from" : "to")} {written.Name}", written,
                sized || abstracted ? "no value arrives as this type" : "this is not a type of its own",
                sized ? "Convert from Integer." : abstracted ? "Name the class that the values have." : "Name a record, a union, a class or a built-in type.");
        return key;
    }

    // Whether the one form was read after the other was changed: entered at the REPL, or in a file that has been saved
    // since. Two in one reading are two conversions.
    private static bool IsLaterReading(SourcePosition now, SourcePosition before) =>
        now.Entry != before.Entry && (now.Entry > 0 || before.Entry > 0)
        || now.SourceId is { } file && file == before.SourceId && !ReferenceEquals(now.FileSource, before.FileSource);

    private static string? ModuleOf(TypeExpr type) => type switch
    {
        RunRecord record => record.Record.Space ?? "",
        DeclaredUnion union => union.Module,
        _ => null
    };

    // Whether the module that is being read declares the type.
    private bool IsOwn(TypeExpr type, Environment env) => type switch
    {
        RunRecord record => record.Record.Space == env.ModuleName,
        DeclaredUnion union => union.Module == (env.ModuleName ?? ""),
        // A class of defclass, as last defined in this module.
        _ => Conversions.KeyOf(type) is Type made
             && _latestClasses.TryGetValue($"{env.ModuleName}.{made.Name}", out var assembly) && assembly == made.Assembly
    };

    private static bool AlreadyFits(object from, object to) =>
        from.Equals(to)
        || from is RecordType { Union: { } union } && to.Equals(Conversions.UnionKey(union.Space, union.Name))
        || to is RecordType { Union: { } other } && from.Equals(Conversions.UnionKey(other.Space, other.Name))
        || from is Type source && to is Type target
        && (source.IsAssignableFrom(target) || target.IsAssignableFrom(source));

    private SExprBase Convert(UserConversion conversion, SExprBase value, SourcePosition at) =>
        Called(conversion.Function!, [value], at, (_, thrown, called) =>
        {
            var message = $"The conversion from {conversion.From} to {conversion.To} failed: {thrown.Message}";
            return new EvalException(message, called.IsKnown ? called : thrown.Position, thrown)
            {
                Explain = _ => new Diagnostic("Conversion failed")
                {
                    Primary = new Label(default, "this value was being converted"),
                    Secondary = conversion.At.IsKnown ? [new Label(conversion.At, "by this conversion")] : [],
                    Text = message,
                    Hint = "Give a value that the conversion accepts."
                }
            };
        }, "");

    // What cast makes of a value with the program's own conversion, implicit or not; false where there is none.
    internal bool TryOwnConversion(Symbol type, SExprBase value, Environment env, SourcePosition at, out SExprBase made)
    {
        made = value;
        // Resolving the type costs more than this, and most casts are to a type that no conversion leads to.
        if (!_conversions.LeadsTo(type.Name)) return false;
        TypeExpr read;
        try
        {
            read = ReadType(type, env);
        }
        catch (EvalException)
        {
            return false;
        }

        if (_conversions.For(value, read, explicitToo: true) is not { } own)
            return false;
        made = Convert(own, value, at);
        return true;
    }

    // :accepts with a type alone, which takes a conversion that is there already.
    private Acceptance Explicitly(DeclaredParameter declared, Acceptance acceptance)
    {
        var from = Conversions.KeyOf(acceptance.Type);
        var exists = from is not null && ImplicitConversion.Choices(declared.Type).Select(Conversions.KeyOf).Any(to =>
            to is not null && (_conversions.Between(from, to) is not null || HasOperator(from, to)));
        return exists ? acceptance : throw NoConversion(declared.Name, declared.Type, acceptance);
    }

    private static bool HasOperator(object from, object? to) =>
        from is Type source && to is Type target && DotNet.HasOperator(source, target);

    private static EvalException NoConversion(string parameter, TypeExpr wanted, Acceptance acceptance) => Admission.Bad(
        $":accepts {acceptance.Type}: {parameter} has no conversion from {acceptance.Type} to {wanted}",
        acceptance.Written, "there is no conversion from this type",
        "Define it first with defconversion, or write (:type T :converter f).");

    // The same of :accepts with a type alone, as far as the text tells. A type that is named any other way, as by a
    // deftype or from another module, is left to running.
    internal static IEnumerable<EvalException> MissingConversions(SExprBase code, Conversions conversions,
        IReadOnlySet<string> declaredHere, IReadOnlySet<string> namedElsewhere)
    {
        if (code is not List { IsEmpty: false } list) yield break;
        if (list.First is Symbol { Name: "quote" or "quasiquote" or "defmacro" }) yield break;
        if (TypeSyntax.IsAnnotated(list) && list.Any(part => part is KeywordValue { Name: "accepts" }))
        {
            if (Unpassable(list) is { } missing) yield return missing;
            yield break;
        }

        foreach (var part in list)
            foreach (var inner in part is VectorValue vector ? vector.Items : [part])
                foreach (var found in MissingConversions(inner, conversions, declaredHere, namedElsewhere))
                    yield return found;

        EvalException? Unpassable(List annotated)
        {
            try
            {
                var (name, written) = TypeSyntax.Split(annotated);
                if (name is not Symbol parameter || Admission.Of(annotated) is not { } admission) return null;
                var wanted = TypeSyntax.Read(written!);
                var choices = ImplicitConversion.Choices(wanted).Where(c => !c.Equals(TypeExpr.Nil)).ToList();
                if (!choices.All(Known)) return null;
                foreach (var acceptance in admission.Accepts)
                {
                    // No conversion is from a collection of one kind of item, whatever the text declares.
                    var collection = acceptance.Type is NamedType
                        { Arguments.Count: > 0, Name: "List" or "Vector" or "Set" or "LazySeq" or "Array" or "Seq" or "Map" };
                    if (acceptance.Converter is not null || !collection && !Known(acceptance.Type)) continue;
                    var from = Conversions.KeyOf(acceptance.Type);
                    var exists = choices.Any(to =>
                        conversions.Declares((ImplicitConversion.NameOf(acceptance.Type), null),
                            (ImplicitConversion.NameOf(to), null), explicitToo: true)
                        || from is Type source && (conversions.DeclaresFrom(source, ImplicitConversion.NameOf(to))
                            || HasOperator(source, Conversions.KeyOf(to))));
                    if (!exists) return NoConversion(parameter.Name, wanted, acceptance);
                }
            }
            catch (EvalException)
            {
                // How it is written is said by the form's own check.
            }

            return null;
        }

        bool Known(TypeExpr type) => declaredHere.Contains(type.ToString())
            || !namedElsewhere.Contains(type.ToString()) && Conversions.KeyOf(type) is not null;
    }
}
