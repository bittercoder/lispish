namespace Lispish;

internal sealed partial class PartGuides
{
    // The guides of the parameter lists of definitions.
    private static IEnumerable<(string Form, PartGuide Part)> ParameterLists()
    {
        const string constraintCheck = "(fn [value parameter...] ...)";
        var typed = new CallShape("[parameter ...]", null, new PartGuide("parameter",
            "A name and its type, as in (x Int32).",
            new CallShape("(name Type)", "A .NET attribute list, (:meta ...), may follow the type.")));
        var check = new CallShape("(fn [value parameter...] body...)", null, new PartGuide("[value parameter...]",
            "A name for the value, and then one for each parameter.",
            new CallShape("[value parameter ...]", "The value that is checked comes first, then the parameters.")));

        CallShape Member(string head) => new($"{head} name [parameter...] [:effect effect])",
            "An effect is :pure, :reads or :effects, or (of f) for that of the parameter f.",
            new PartGuide("[parameter...]", "Picks one overload by its parameters, as in [(value :type Int32)].",
                new CallShape("[parameter ...]", null, new PartGuide("parameter",
                    "A name, or (name :type Type).",
                    new CallShape("(name :type Type)", "The type that the overload takes here.")))));

        PartGuide WithObject(string self) => new("[this parameter...]",
            $"{self}, then each parameter, as in [this (x Int32)]; inherited types are left out.",
            new CallShape("[this parameter...]", "First a name for the object itself.",
                new PartGuide("parameter...", "A name, or (name Type); the type is needed unless the class inherits it.",
                    new CallShape("(name Type)", "A .NET attribute list, (:meta ...), may follow the type."))));

        return
        [
            ("defgeneric", new("[parameter...]",
                "A vector of the parameters that each method takes, as in [x y].", CallShape.ParameterList)),
            ("defpattern", new("[parameter...]",
                "A vector of parameters, which are given the parts of the pattern, as in [head tail].",
                CallShape.ParameterList)),
            ("defmeta", new("[parameter...]",
                "A vector of what the key is given, typed as a function's are, as in [(team :type String)].",
                CallShape.ParameterList)),
            ("defmethod", new("[parameter...]",
                "One for each parameter of the generic function, as in [(shape Circle) scale].",
                new CallShape("[parameter ...]", null, new PartGuide("parameter",
                    "A name, or (name type) to take only that type.",
                    new CallShape("(name type)", "The method is chosen for arguments of this type."))))),
            ("defconversion", new("[(name :type From)]",
                "A vector of the one value to convert and its type, as in [(c :type Celsius)].",
                new CallShape("[(name :type From)]", null, new PartGuide("(name :type From)",
                    "The name that the body gives the value, and the type to convert from.",
                    new CallShape("(name :type From)", "From is a record, a union, a class or a built-in type."))))),
            ("defconstraint", new("[parameter...]",
                "What follows the keyword where the constraint is used, as in [(n :type Integer)].",
                new CallShape("[parameter ...]", null, new PartGuide("parameter",
                    "A name, or (name :type Type).",
                    new CallShape("(name :type Type)", "What is given here has to be of this type."))))),
            ("defconstraint", new(constraintCheck,
                "A function of the value and the parameters that says whether the value fits.", check)),
            ("defconstraint", new("(fn [value parameter...] message)",
                "A function of the value and the parameters that gives the text of the error.", check)),
            ("defprotocol", new("(function [parameter...] :returns? type?)...",
                "Each function of the protocol and its parameters, as in (area [shape]).",
                new CallShape("(function [parameter...] [\"doc\"] :returns? type?)", "A string after the parameters says what the function does.",
                    new PartGuide("[parameter...]", "A vector of names, the first being the value dispatched on.",
                        new CallShape("[parameter ...]", "A name; the first is the value that picks the method."))))),
            ("extend", new("(function [parameter...] body...)...",
                "A method for each function of the protocol, as in (area [shape] 1).",
                new CallShape("(function [parameter...] body...)", null,
                    new PartGuide("[parameter...]", "A vector of names, as many as the protocol's function takes.",
                        new CallShape("[parameter ...]", "Each parameter is a name."))))),
            ("declare-dotnet", new("(member name [parameter...] :effect effect)...",
                "What one member does, as in (member NewGuid :effect :effects).",
                Member("('member"), Member("(member"))),
            ("method", WithObject("The object itself")),
            ("constructor", WithObject("The object being made")),
            ("static", new("[parameter...]",
                "A vector of parameters, each written (name Type), as in [(x Int32)].", typed)),
        ];
    }
}
