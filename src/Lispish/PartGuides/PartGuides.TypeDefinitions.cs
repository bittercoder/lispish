namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of the parts of type and class definitions.
    private static IEnumerable<(string Form, PartGuide Part)> TypeDefinitions()
    {
        var typedField = new CallShape("(name :type Type)", "A value of another type is refused as the record is made.");
        var typedFields = new PartGuide("field...", "A name, or (name :type Type) to check what it holds.", typedField);
        var members = new CallShape("(:members member...)", "Members written as in a defclass, such as (method Name [this] body...).",
            new PartGuide("member...", "A method or property, or (:implements Interface member...)."));

        return
        [
            ("defrecord", new("[field...]",
                "A vector of the fields, each a name or (name :type Type), as in [title (pages :type Integer)].",
                new CallShape("[field...]", null, typedFields))),
            ("defrecord", new("(:members member...)?",
                "Methods and properties of the record, as in (:members (method Show [this] (:title this))).", members)),
            ("defunion", new("(case field...)...",
                "A case for each kind of value, as in (circle radius) (square side). A union of .NET types names them alone.",
                new CallShape("(case field...)", "The case is a record, so this also makes case? to test for it.",
                    typedFields))),
            ("defunion", new("[(:members member...)]",
                "Methods and properties that every case is given, written once after the cases.", members)),
            ("defunion-types", new("Type...", "The .NET types that the union holds, such as long and string.")),
            ("defexception", new("[field...]",
                "A vector of the fields, each a name or (name Type), as in [(Code int) Detail].",
                new CallShape("[field...]", null,
                    new PartGuide("field...", "A name, which holds anything, or (name Type).",
                        new CallShape("(name Type)", "A field that holds only values of the type."))))),
            ("defprotocol", new("(function [parameter...] :returns? type?)...",
                "A function for each, as in (show [x (indent :type Integer)] :returns String).",
                new CallShape("(function [parameter...] :returns? type?)",
                    "The first parameter chooses the method and takes no type."))),
            ("defenum", new("value...",
                "Each value is a keyword, or (keyword \"description\"), as in :red (:green \"go\").",
                new CallShape("(keyword \"description\")", "A value with words that say what it is for."))),
            ("defmeta", new("#{:function ...}",
                $"A set of targets: {string.Join(' ', Evaluator.MetaTargets.Select(t => ":" + t))}.")),
            ("mutable-dict", new("[(KeyType ValueType)]",
                "The types of the keys and values, as in (string int), written before the entries. Leave it out to have them worked out.",
                new CallShape("(KeyType ValueType)", "The types of the keys and values; without them, this is the first (key value) entry."))),
            ("mutable-dict", new("(key value)...",
                "An entry for each key, as in (:a 1) (:b 2).",
                new CallShape("(key value)", "The key and the value that it is given."))),
            ("base", new(".Method", "The base class's method, written with a dot, as in .ToString.")),
            ("constructor", new("[(:base argument...)]",
                "The arguments for the base class's constructor, written before the body, as in (:base message).",
                new CallShape("(:base argument...)", "These are given to the constructor of the base class."))),
            ("property", new("[accessor...]",
                "Accessors that compute the property, as in (get [this] (* 2 (.Side this))); init is like set.",
                new CallShape("('get [this] body...)", "The body gives the property's value.", Self),
                new CallShape("('set [this value] body...)", "The body stores the value.", SelfAndValue),
                new CallShape("('init [this value] body...)", "The body stores the value while the object is made.", SelfAndValue))),
            ("event", new("[(add [this handler] body...)]",
                "What subscribing does, written together with remove.",
                new CallShape("('add [this handler] body...)", "The body is run as a handler subscribes.", SelfAndHandler))),
            ("event", new("[(remove [this handler] body...)]",
                "What unsubscribing does, written together with add.",
                new CallShape("('remove [this handler] body...)", "The body is run as a handler unsubscribes.", SelfAndHandler))),
        ];
    }

    private static PartGuide Self =>
        Names("[this]", "A vector with the name for the object.", "The name by which the body reads the object.");

    private static PartGuide SelfAndValue => Names("[this value]", "A name for the object and one for the value.",
        "The names for the object and for the value being set.");

    private static PartGuide SelfAndHandler => Names("[this handler]", "A name for the object and one for the handler.",
        "The names for the object and for the delegate given.");

    private static PartGuide Names(string vector, string hint, string inside) =>
        new(vector, hint, new CallShape(vector, inside));
}
