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
                        value.SkipWhile(p => !p.Optional).Count(p => !p.Optional), 0, "required parts after an optional one");
                    ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Count(p => p.Repeats), 1, "repeating parts");
                }

                _parts = value;
                _words = value is null ? [] : [.. value.Select(p => p.Word).OfType<string>()];
                _firstWord = value?.TakeWhile(p => p.Word is null).Count() ?? 0;
                Recount();
            }
        }

        /// <summary>
        /// How few and how many parts there are of a form that <see cref="Parts"/> cannot yet describe, as it repeats a
        /// group of them, may leave one out before another, or is written in more than one way.
        /// </summary>
        internal Arity? UndescribedArity
        {
            get => _undescribed;
            init
            {
                _undescribed = value;
                Recount();
            }
        }

        // Worked out again from whichever says, as a copy made with "with" may take either away.
        private void Recount() => (_fewest, _most) =
            _undescribed is { } said ? (said.Fewest, said.Most)
            : _parts is { } parts
                ? (parts.Count(p => !p.Optional), parts.Any(p => p.Repeats) ? int.MaxValue : parts.Count)
                : (0, int.MaxValue);

        // Worked out once, as a form is checked each time it is run.
        private readonly IReadOnlyList<FormPart>? _parts;
        private readonly Arity? _undescribed;
        private int _fewest;
        private int _most = int.MaxValue;
        private readonly string[] _words = [];
        private readonly int _firstWord;

        internal int Fewest => _fewest;

        internal int Most => _most;

        /// <summary>The words of the parts, and the place of the first part that has one.</summary>
        internal string[] Words => _words;

        internal int FirstWord => _firstWord;

        /// <summary>What to write, shown when the form is written wrongly.</summary>
        public string? Example { get; init; }

        /// <summary>Runs the form; null while it is still a case of <see cref="Eval(SExprBase, Environment)"/>.</summary>
        internal FormEvaluation? Evaluate { get; init; }

        /// <summary>
        /// Raises the error for a form that is not written as it should be, or null. It is made before the form is
        /// run, and by an editor that does not run it.
        /// </summary>
        internal FormCheck? Check { get; init; }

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
    internal sealed record Arity(int Fewest, int Most, params string[] Names);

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

    // Parts written as in a signature: "name...", any number of them; "[name]", one that may be left out.
    private static FormPart[] PartsAs(params string[] written) => [.. written.Select(w =>
    {
        var optional = w.StartsWith('[');
        var name = optional ? w[1..^1] : w;
        var repeats = name.EndsWith("...", StringComparison.Ordinal);
        return new FormPart(repeats ? name[..^3] : name) { Optional = optional, Repeats = repeats };
    })];

    // Every special form is here with its doc, and the registry is made from it, so none can be added without one. The editor
    // reads each signature (see FormHelp): a parameter written as Type, or type, offers only types, and a word written as
    // :keyword in brackets is offered as a keyword. Write them that way and completion and signature help follow.
    // Evaluate is given a lambda rather than a method, as a delegate of a static method is slower to call.
    private static readonly Dictionary<string, SpecialForm> SpecialFormTable = new()
    {
        ["quote"] = new("(quote x)", "Gives x as it is written, without evaluating it. 'x is short for it.") { Parts = PartsAs("form") },
        ["quasiquote"] = new("(quasiquote template)", "Like quote, but evaluates what is marked by unquote (,x) and splices what is marked by unquote-splicing (,@x). `template is short for it.") { Parts = PartsAs("template") },
        ["unquote"] = new("(unquote x)", "Marks x, inside a quasiquote, to be evaluated and put in its place. ,x is short for it. It is an error outside a quasiquote.") { Parts = PartsAs("form") },
        ["unquote-splicing"] = new("(unquote-splicing list)", "Marks a list, inside a quasiquote, to have its items put in its place. ,@x is short for it. It is an error outside a quasiquote."),
        ["define"] = new("(define name expr) or (define (name parameter...) [doc] body...)", "Binds name in the current scope, to the value of expr or to a function. A string before more body forms is the function's doc.") { UndescribedArity = new(2, 2, "name", "value"), Example = "(define total 0) or (define (add a b) (+ a b))", WrittenParts = ["name", "expr", "parameter", "body"], Fits = static f => f.Length == 3 && f[1] is Symbol || f.Length >= 3 && IsSymbolList(f[1]) },
        ["defmacro"] = new("(defmacro name (parameter...) [doc] body...)", "Binds a macro: it is given the unevaluated arguments of a call, and gives the code to evaluate in its place. A string before more body forms is its doc.") { Parts = PartsAs("name", "list of parameters", "body..."), Example = "(defmacro twice (x) `(do ,x ,x))", WrittenParts = ["name", "parameter", "parameters", "body"], Fits = static f => f.Length >= 4 && f[1] is Symbol && f[2] is List },
        ["macroexpand-1"] = new("(macroexpand-1 code)", "Evaluates code, which is a list that may call a macro, and expands the call once."),
        ["macroexpand"] = new("(macroexpand code)", "Evaluates code, and expands it until it is not a call of a macro."),
        ["macroexpand-all"] = new("(macroexpand-all code)", "Evaluates code, and expands the calls of macros inside it too."),
        ["defrecord"] = new("(defrecord name (field...))", "Binds a constructor (name), a predicate (name?) and an accessor for each field (name-field).") { Parts = PartsAs("name", "list of fields"), Example = "(defrecord book (title author))", WrittenParts = ["name", "field", "fields"], Fits = static f => f.Length == 3 && f[1] is Symbol && f[2] is List },
        ["defexception"] = new("(defexception Name [:base Type] (field...))", "Makes a .NET exception class, which Name stands for. A field is a name, or (name Type).", "Type") { UndescribedArity = new(2, 4, "name", "list of fields") },
        ["defclass"] = new("(defclass Name option... member...)", "Makes a public .NET class, which Name stands for in the current scope. Methods run their bodies as functions.") { Redefinable = Redefinition.ByModuleMacro, Parts = PartsAs("name", "[more...]") },
        ["definterface"] = new("(definterface Name member...)", "Makes a public .NET interface, which Name stands for in the current scope.") { Parts = PartsAs("name", "[member...]") },
        ["reify"] = new("(reify clause...)", "Makes one object of a class that has no name, whose methods see the variables around it."),
        ["base"] = new("(base .Method object argument...)", "In a method of a class made by defclass, calls the base class's method.") { Parts = PartsAs(".Method", "object", "[argument...]") },
        ["raise-event"] = new("(raise-event object Name argument...)", "In a method of a class made by defclass, raises the event Name of object.") { Parts = PartsAs("object", "name of the event", "[argument...]") },
        ["defgeneric"] = new("(defgeneric name (parameter...))", "Binds a generic function with no methods in the current scope.") { Parts = PartsAs("name", "list of parameters", "[doc]") },
        ["defmethod"] = new("(defmethod name (parameter...) body...)", "Adds a method to a generic function. A parameter is a name, or (name type) to specialise it.") { Redefinable = Redefinition.ByModuleMacro, Parts = PartsAs("name", "list of parameters", "body...") },
        ["defprotocol"] = new("(defprotocol name (function (parameter...))...)", "Declares a generic function for each signature.") { Parts = PartsAs("name", "[signature...]") },
        ["extend"] = new("(extend type protocol (function (parameter...) body...)...)", "Adds methods of a protocol's functions, specialised on the first parameter, for a type.", "type") { Parts = PartsAs("type", "protocol", "[method...]") },
        ["lambda"] = new("(lambda (parameter...) [doc] body...)", "Makes a function over the current scope. A string before more body forms is its doc.") { Parts = PartsAs("list of parameters", "body..."), Example = "(lambda (x) (+ x 1))", WrittenParts = ["parameter", "parameters", "body"], Fits = static f => f.Length >= 3 && IsSymbolList(f[1]) },
        ["async-lambda"] = new("(async-lambda (parameter...) body...)", "Makes a function that can await, and gives a task when called.") { Parts = PartsAs("list of parameters", "body..."), Example = "(async-lambda (ms) (delay-async ms))", WrittenParts = ["parameter", "parameters", "body"], Fits = static f => f.Length >= 3 && IsSymbolList(f[1]) },
        ["await"] = new("(await task)", "In an async function, waits for a task and gives its result.") { Parts = PartsAs("task") },
        ["reflect"] = new("(reflect type [:static|:instance|:all] [option...])", "Lists the public properties, fields, events and methods of a .NET type.", "type") { UndescribedArity = new(1, int.MaxValue, "type") },
        ["namespaces"] = new("(namespaces [namespace] [:recursive] [option...])", "Lists the .NET namespaces directly inside one, or the top level ones."),
        ["types"] = new("(types namespace [:recursive] [option...])", "Lists the public types in a .NET namespace, leaving out those nested in other types.") { UndescribedArity = new(1, int.MaxValue, "namespace") },
        ["names"] = new("(names [:kind...] [option...])", "Lists what can be named where it is called, each as a name and its kind."),
        ["modules"] = new("(modules)", "Lists, in order, the names of the modules that have been loaded.") { Parts = PartsAs() },
        ["lazy-seq"] = new("(lazy-seq body...)", "Makes a sequence whose body is evaluated when it is first read, not now.") { Evaluate = static (context, form) => LazyForms.LazySeq(context, form), Parts = PartsAs("body...") },
        ["new"] = new("(new Type argument...)", "Makes a .NET object.", "Type") { Parts = PartsAs("type", "[argument...]"), Example = "(new System.Text.StringBuilder \"a\")", WrittenParts = ["Type", "type"], Fits = static f => f.Length >= 2 && f[1] is Symbol },
        ["mutable-dict"] = new("(mutable-dict [(KeyType ValueType)] (key value)...)", "Makes a .NET Dictionary. With no types written, they are those the keys and values share, or else object.", "KeyType", "ValueType") { Redefinable = Redefinition.ByAnyBinding },
        ["mutable-set"] = new("(mutable-set [Type] item...)", "Makes a .NET HashSet. With no type written, it is the one the items share, or else object.", "Type") { Redefinable = Redefinition.ByAnyBinding },
        ["set!"] = new("(set! place value)", "Sets a property, field or indexer, where the place is a variable, Type:Member or (.Member object).") { Parts = PartsAs("place", "value"), WrittenParts = ["place", "value"] },
        ["add!"] = new("(add! event handler)", "Adds a handler to a .NET event, written as Type:Event or (.Event object).") { Parts = PartsAs("event", "handler"), WrittenParts = ["event", "handler"] },
        ["remove!"] = new("(remove! event handler)", "Removes a handler from a .NET event, written as Type:Event or (.Event object).") { Parts = PartsAs("event", "handler"), WrittenParts = ["event", "handler"] },
        ["cast"] = new("(cast Type value)", "Converts the value to the .NET type, and fails if it can't be.", "Type") { Parts = PartsAs("type", "value"), WrittenParts = ["Type", "type", "value"] },
        ["as"] = new("(as Type value)", "Gives the value if it is already the .NET type, or can be passed as one unchanged, and otherwise nil.", "Type") { Parts = PartsAs("type", "value"), WrittenParts = ["Type", "type", "value"] },
        ["typeof"] = new("(typeof Type)", "Gives the .NET type, to be passed to a function such as instance?.", "Type") { Parts = PartsAs("type"), WrittenParts = ["Type", "type"] },
        ["defunion-types"] = new("(defunion-types Name Type...)", "Makes a union of .NET types, which needs .NET 11 or later.", "Type"),
        ["try"] = new("(try body... (catch pattern name [:when test] body...)... (finally body...))", "Evaluates the body, and if it throws, the body of the first catch whose pattern fits. A finally is evaluated however the body is left.") { Example = "(try (risky) (catch System.Exception e (.Message e)))" },
        ["throw"] = new("(throw exception)", "Throws an exception.") { Parts = PartsAs("exception"), Example = "(throw (new System.InvalidOperationException \"no stock\"))", WrittenParts = ["exception"] },
        ["raise-error"] = new("(raise-error message [:title text] [:blame parameter] [:expected text] [:actual value] [:label text] [:hint text] [:exception exception] [:fix code] [:fixes codes] [:fix-title text] [:confidence level])", "Raises an error with the parts of a diagnostic. One that blames a parameter is shown at what the caller wrote for it.") { UndescribedArity = new(1, int.MaxValue, "message") },
        ["check-on-error"] = new("(check-on-error parameter test expected expression)", "Gives the value of the expression. If that fails and the test is false, the argument is blamed instead.") { Parts = PartsAs("parameter", "test", "expected text", "expression") },
        ["using"] = new("(using (name value...) body...)", "Like let for things that must be disposed of, which happens to each, last first, however the body is left.") { Parts = PartsAs("list of names and values", "body..."), Example = "(using (reader (new System.IO.StringReader \"a\")) (.ReadLine reader))", WrittenParts = ["name", "value", "body"], Fits = static f => f.Length >= 3 && IsBindings(f[1]) },
        ["import"] = new("(import Type :as Name), (import Namespace) or (import (Namespace Type...))", "Lets Name be written for a .NET type, or the extension methods of a namespace be called, or each type of a list be written by its name.", "Type") { UndescribedArity = new(1, int.MaxValue, "type or namespace") },
        ["require"] = new("(require \"path\" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)])", "Evaluates a file the first time it is asked for. For a module, :as lets alias/name be written for each export, and :refer lets the names themselves be written. A name that starts lispish., such as lispish.frames, is a module that ships with Lispish.") { UndescribedArity = new(1, int.MaxValue, "path"), Example = "(require \"shapes.lsp\" :as shapes)" },
        ["module"] = new("(module name (export name...))", "The first form of a file that is a module. What it exports is what it has defined by the end of the file.") { UndescribedArity = new(1, int.MaxValue, "name") },
        ["needs"] = new("(needs name...)", "The first form of a file of the core library: the files it uses, which are loaded before it."),
        ["if"] = CheckedByParts(new("(if test then [else])", "Evaluates then if test is true, and otherwise else.") { Evaluate = static (context, form) => ControlForms.If(context, form), Parts = [new("test"), new("value for when it is true") { Word = "then" }, new("value for when it is not") { Word = "else", Optional = true }], Example = "(if (> x 0) \"more\" \"none\")" }),
        ["let"] = new("(let (name value...) body...)", "Evaluates the body with each name bound to its value, in order.") { Redefinable = Redefinition.ByModuleMacro, Parts = PartsAs("list of names and values", "body..."), Example = "(let (x 1 y 2) (+ x y))", WrittenParts = ["name", "value", "body"], Fits = static f => f.Length >= 3 && IsBindings(f[1]) },
        ["cond"] = new("(cond test result...)", "Evaluates the result of the first test that is true, and gives nil if none is.") { Redefinable = Redefinition.ByModuleMacro, UndescribedArity = new(0, int.MaxValue), Example = "(cond (> x 0) :more true :none)" },
        ["and"] = new("(and expr...)", "Evaluates each expression in order, and gives the first value that is false, or else the last one.") { Evaluate = static (context, form) => ControlForms.And(context, form), Parts = PartsAs("[expr...]"), WrittenParts = ["expr"] },
        ["or"] = new("(or expr...)", "Evaluates each expression in order, and gives the first value that is true, or else the last one.") { Evaluate = static (context, form) => ControlForms.Or(context, form), Parts = PartsAs("[expr...]"), WrittenParts = ["expr"] },
        ["do"] = new("(do expr...)", "Evaluates each expression in order, and gives the last.") { Evaluate = static (context, form) => ControlForms.Do(context, form), Parts = PartsAs("[expr...]"), WrittenParts = ["expr", "body"] }
    };

    // It is after the table, which it is made from.
    internal static FormRegistry CoreForms { get; } = new(SpecialFormTable);

    /// <summary>How a special form is written and what it does; null if the name is not one.</summary>
    public static SpecialForm? SpecialFormOf(string name) => CoreForms.Find(name);

    /// <summary>The names that are handled by the evaluator itself, rather than being bound to anything.</summary>
    public static IReadOnlyList<string> SpecialForms { get; } = CoreForms.Names;
}
