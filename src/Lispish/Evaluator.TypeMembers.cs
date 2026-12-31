namespace Lispish;

// Which sort of member each item of defclass, definterface and reify is, told from how it is written alone, so that
// running them and checking them without running agree.
public sealed partial class Evaluator
{
    private enum MemberList { Class, Interface, Object, Clause, PropertyAccessor, EventAccessor }

    private enum MemberKind
    {
        Unknown, SuperclassList, Meta, Extends, Implements, Closed, ClosedMisused, BaseArguments, Property, Event,
        Field, Method, Static, Constructor, Signature
    }

    private static MemberList ListOf(string what) => what switch
    {
        "definterface" => MemberList.Interface,
        "reify" => MemberList.Object,
        _ => MemberList.Class
    };

    private static MemberKind KindOf(SExprBase member, string what, MemberList place, bool extends = false)
    {
        OldForms.RefuseAttributesMember(member, what);
        var inClass = place is MemberList.Class or MemberList.Object;
        if (member is not List list) return MemberKind.Unknown;
        if (list.IsEmpty) return what == "defclass" && inClass ? MemberKind.SuperclassList : MemberKind.Unknown;

        switch (list.First)
        {
            case KeywordValue { Name: "args" } when place == MemberList.Clause && extends && what == "reify":
                return MemberKind.BaseArguments;
            case KeywordValue { Name: "meta" } when place != MemberList.Clause:
                return MemberKind.Meta;
            case KeywordValue { Name: "extends" } when place != MemberList.Clause && list.Count >= 2:
                return MemberKind.Extends;
            case KeywordValue { Name: "implements" } when inClass && list.Count >= 2:
                return MemberKind.Implements;
            case KeywordValue { Name: "closed" } when inClass:
                return list.Count == 1 && what == "defclass" ? MemberKind.Closed : MemberKind.ClosedMisused;
            case Symbol { Name: "property" }:
                return MemberKind.Property;
            case Symbol { Name: "event" }:
                return MemberKind.Event;
            case Symbol { Name: "field" } when place != MemberList.Clause:
                return MemberKind.Field;
            case Symbol { Name: "method" } when place != MemberList.Interface && list.Count >= 4
                && list[1] is Symbol { Package: null } && BindingList.Of(list[2], what) is not null && list[3] is Symbol:
                return MemberKind.Method;
            case Symbol { Name: "static" } when place != MemberList.Clause && list.Count >= 5:
                return what != "reify" && list[1] is Symbol { Package: null } && BindingList.Of(list[2], what) is not null
                    && list[3] is Symbol ? MemberKind.Static : MemberKind.Unknown;
            case Symbol { Name: "constructor" } when inClass && what != "reify" && list.Count >= 3
                && BindingList.Of(list[1], what) is not null:
                return MemberKind.Constructor;
        }

        if (list.First is not Symbol { Package: null }) return MemberKind.Unknown;
        return place switch
        {
            MemberList.Interface when list.Count >= 3 && BindingList.Of(list[1], what) is not null && list[2] is Symbol
                => MemberKind.Signature,
            MemberList.Clause when list.Count >= 2 && BindingList.Of(list[1], what) is not null => MemberKind.Signature,
            _ => MemberKind.Unknown
        };
    }

    // The type and the clause that may follow a property's or event's name, and the accessors after them.
    private static (Symbol? Type, List? Option, List Accessors) Heading(List form, string what)
    {
        var rest = form.Rest.Rest;
        Symbol? type = null;
        if (!rest.IsEmpty && rest.First is Symbol { Name: not ("get" or "set" or "init") } written)
        {
            type = written;
            rest = rest.Rest;
        }

        if (rest.IsEmpty || rest.First is not List { IsEmpty: false, First: KeywordValue } option) return (type, null, rest);
        OldForms.RefuseAttributesMember(option, what);
        return (type, option, rest.Rest);
    }

    // What can be told without running of the members of a type: those that are not members, wherever they are.
    private static void CheckMembers(string what, IEnumerable<SExprBase> members)
    {
        var place = ListOf(what);
        var extends = false;
        foreach (var member in members)
        {
            var kind = KindOf(member, what, place);
            switch (kind)
            {
                case MemberKind.Unknown:
                    throw UnknownMember(what, member, place);
                case MemberKind.SuperclassList:
                    throw SuperclassList(what, member);
                case MemberKind.ClosedMisused:
                    throw ClosedMisused(what, member);
                case MemberKind.Field when place != MemberList.Class:
                    throw NoField(what, member);
                case MemberKind.Extends or MemberKind.Implements when place != MemberList.Interface:
                    if (kind == MemberKind.Extends)
                    {
                        if (extends) throw ExtendsTwice(what, member);
                        extends = true;
                    }

                    foreach (var inner in ((List)member).Rest.Rest)
                    {
                        var of = KindOf(inner, what, MemberList.Clause, kind == MemberKind.Extends);
                        if (of == MemberKind.Unknown) throw UnknownMember(what, inner, MemberList.Clause);
                        CheckInside(what, (List)inner, of, place);
                    }

                    break;
                default:
                    CheckInside(what, (List)member, kind, place);
                    break;
            }
        }
    }

    private static EvalException ExtendsTwice(string what, SExprBase at) => Misused(
        $"{what}: a class extends one class", at, "Second base class", "this class is already extending one",
        "Keep one :extends. Interfaces are named in :implements clauses.");

    private static EvalException NoField(string what, SExprBase at) => what == "reify"
        ? Misused("reify: an object cannot declare a field; use defclass", at, "Field not allowed",
            "an object has no fields", "Keep the value in a local variable around the reify, or write a defclass.")
        : Misused($"{what}: an interface cannot have a field", at, "Field not allowed", "an interface has no fields",
            "Declare a property instead, as in (property Name long).");

    private static EvalException ClosedMisused(string what, SExprBase at) => what == "defclass"
        ? Misused("defclass: a closed class is written (:closed)", at, "Wrong part", ":closed takes nothing after it",
            "Write (:closed).")
        : Misused($"{what}: only defclass can be closed", at, "Clause not allowed", "this cannot be closed",
            "Take out :closed.");

    private static EvalException Misused(string message, SExprBase at, string title, string label, string hint) =>
        new(message, at.Position)
        {
            Explain = _ => new Diagnostic(title) { Primary = new Label(default, label), Hint = hint }
        };

    // What someone from Common Lisp writes first.
    private static EvalException SuperclassList(string what, SExprBase written) =>
        new($"{what}: unknown member ()", written.Position)
        {
            Explain = _ => new Diagnostic("Unknown member")
            {
                Primary = new Label(default, "defclass has no () member"),
                Hint = "A class has no list of superclasses. Leave it out, or write (:extends Type) to extend one."
            }
        };

    private static bool IsPropertyAccessor(SExprBase accessor, bool inInterface) =>
        accessor is Symbol { Name: "get" or "set" or "init" } && inInterface
        || accessor is List { Count: >= 2, First: Symbol { Name: "get" or "set" or "init" } } written
        && BindingList.Items(written[1]) is not null;

    private static bool IsEventAccessor(SExprBase accessor, bool inInterface) =>
        !inInterface && accessor is List { Count: >= 3, First: Symbol { Name: "add" or "remove" } } written
        && BindingList.Items(written[1]) is not null;

    private static void RefuseFieldAttributes(List field, string what)
    {
        if (field.Count > 3) OldForms.RefuseAttributes(field.Rest.Rest.Rest, what, optionalBody: true);
    }

    private static void CheckInside(string what, List member, MemberKind kind, MemberList place)
    {
        var inInterface = place == MemberList.Interface;
        switch (kind)
        {
            case MemberKind.Field:
                RefuseFieldAttributes(member, what);
                break;
            case MemberKind.Method or MemberKind.Static:
                CheckFunction(what, member, 2, 4);
                break;
            case MemberKind.Signature:
                // In an interface the return type comes before the body.
                CheckFunction(what, member, 1, inInterface ? 3 : 2, optionalBody: inInterface);
                break;
            case MemberKind.Constructor:
                CheckFunction(what, member, 1, 2, optionalBody: true);
                break;
            case MemberKind.Property or MemberKind.Event when member.Count >= 2 && member[1] is Symbol:
                var events = kind == MemberKind.Event;
                foreach (var accessor in Heading(member, what).Accessors)
                    if (!(events ? IsEventAccessor(accessor, inInterface) : IsPropertyAccessor(accessor, inInterface)))
                        throw UnknownMember(what, accessor,
                            events ? MemberList.EventAccessor : MemberList.PropertyAccessor);
                break;
        }
    }

    private static void CheckFunction(string what, List member, int parameters, int body, bool optionalBody = false)
    {
        foreach (var parameter in BindingList.Of(member[parameters], what)!)
            OldForms.RefuseParameterAttributes(parameter, what);
        var rest = member;
        for (var i = 0; i < body && !rest.IsEmpty; i++) rest = rest.Rest;
        OldForms.RefuseAttributes(rest, what, optionalBody);
    }

    // How a member that starts with a word is written, for one that has the word and not the rest.
    private static string? ShapeOf(string word) => word switch
    {
        "method" => "(method Name [this (parameter Type)...] ReturnType body...)",
        "static" => "(static Name [(parameter Type)...] ReturnType body...)",
        "constructor" => "(constructor [this (parameter Type)...] body...)",
        ":extends" => "(:extends Type member...)",
        ":implements" => "(:implements Interface member...)",
        _ => null
    };

    // The words that a member may start with, where it is written.
    private static string[] MemberWords(MemberList place) => place switch
    {
        MemberList.Class => [":meta", ":extends", ":implements", ":closed", "property", "event", "field", "method", "static", "constructor"],
        MemberList.Interface => [":meta", ":extends", "property", "event", "static"],
        MemberList.Object => [":extends", ":implements", "property", "event", "method"],
        MemberList.Clause => ["property", "event", "method"],
        MemberList.PropertyAccessor => ["get", "set", "init"],
        _ => ["add", "remove"]
    };

    private static EvalException UnknownMember(string what, SExprBase member, MemberList place)
    {
        if (what == "reify" && member is Symbol type) return BareInterface(type);
        if (place == MemberList.Interface && member is List { Count: >= 4, First: Symbol { Name: "method" } } method
            && method[1] is Symbol name && BindingList.Items(method[2]) is { } parameters && method[3] is Symbol)
            return MethodInInterface(method, name, parameters);

        var head = member is List { IsEmpty: false } list ? list.First : member;
        var word = head is Symbol or KeywordValue ? head.ToSyntax() : null;
        return new($"{what}: unknown member {member.ToSyntax()}", member.Position)
        {
            Explain = _ =>
            {
                var words = MemberWords(place);
                // A word that is known here is written wrongly rather than misspelled.
                var known = word is not null && words.Contains(word);
                var similar = word is null || known ? [] : Suggest.Similar(word, words);
                return new Diagnostic("Unknown member")
                {
                    Primary = new Label(default, word is null || word.Contains('.') || known
                        ? "this is not a member as it is written"
                        : $"{what} has no {word} member here"),
                    Hint = known && ShapeOf(word!) is { } shape ? $"Write it as {shape}."
                        : Suggest.DidYouMean(similar) ?? (known && place == MemberList.PropertyAccessor
                        ? "Write each accessor with its body, as in (get [this] value), or none to have the value stored."
                        : $"A member here starts with {Suggest.Join(words, "or")}."),
                    Fixes = word is null ? [] : FixEdits.Renames(head.Position, word, similar)
                };
            }
        };
    }

    // A method as defclass has it, where an interface writes only its name, parameters and what it returns.
    private static EvalException MethodInInterface(List method, Symbol name, List parameters)
    {
        var hasThis = parameters is { IsEmpty: false, First: Symbol { Name: "this" } };
        var withThis = hasThis ? parameters : new List([new Symbol("this"), .. parameters]);
        var signature = new List([name, withThis, .. method.Rest.Rest.Rest]);
        return new($"definterface: unknown member {method.ToSyntax()}", method.Position)
        {
            Explain = _ =>
            {
                // Where this is missing too, the hint shows it, and there is no edit, as more than one thing is wrong.
                var fix = hasThis
                    ? FixEdits.Rewrite(method.Position, method, signature, "Write it without method", Confidence.Likely)
                    : null;
                return new Diagnostic("Unknown member")
                {
                    Primary = new Label(default, "an interface's method is written without the word method"),
                    Hint = $"Write its name, parameters and return type, as in {signature.ToSyntax()}.",
                    Fixes = fix is null ? [] : [fix]
                };
            }
        };
    }

    // (reify IThing (M (this) 1)), as Clojure has it.
    private static EvalException BareInterface(Symbol written) =>
        new($"reify: unknown member {written.ToSyntax()}", written.Position)
        {
            Explain = _ => new Diagnostic("Unknown member")
            {
                Primary = new Label(default, "an interface is named in an :implements clause"),
                Hint = $"Put its members inside the clause, as in (reify (:implements {written.ToSyntax()} (Member [this] ...)))."
            }
        };

    internal static void CheckClassMembers(List form) =>
        CheckMembers("defclass", TakeLoadContext(form.Rest.Rest, "defclass").Item2);

    internal static void CheckInterfaceMembers(List form) =>
        CheckMembers("definterface", TakeLoadContext(form.Rest.Rest, "definterface").Item2);

    internal static void CheckRecord(List form, Environment env)
    {
        var members = ReadDefrecord(form, env).Members;
        CheckRecordMetadata(form);
        if (members is not null) CheckMembers("defrecord", members.Rest);
    }

    internal static void CheckObjectMembers(List form) => CheckMembers("reify", form.Rest);
}
