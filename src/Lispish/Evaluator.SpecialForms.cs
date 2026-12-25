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

        /// <summary>Runs the form; null while it is still a case of <see cref="Eval(SExprBase, Environment)"/>.</summary>
        internal FormEvaluation? Evaluate { get; init; }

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

    // Every special form is here with its doc, and the registry is made from it, so none can be added without one. The editor
    // reads each signature (see FormHelp): a parameter written as Type, or type, offers only types, and a word written as
    // :keyword in brackets is offered as a keyword. Write them that way and completion and signature help follow.
    // Evaluate is given a lambda rather than a method, as a delegate of a static method is slower to call.
    private static readonly Dictionary<string, SpecialForm> SpecialFormTable = new()
    {
        ["quote"] = new("(quote x)", "Gives x as it is written, without evaluating it. 'x is short for it.") { Evaluate = static (_, form) => Step.Value(EvalQuote(form)), Parts = [FormPart.Data("form")] },
        ["quasiquote"] = new("(quasiquote template)", "Like quote, but evaluates what is marked by unquote (,x) and splices what is marked by unquote-splicing (,@x). `template is short for it.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalQuasiquote(form, context.KernelScope)), Parts = [P.Template("template")] },
        ["unquote"] = new("(unquote x)", "Marks x, inside a quasiquote, to be evaluated and put in its place. ,x is short for it. It is an error outside a quasiquote.") { Evaluate = static (_, form) => throw UnquoteOutside(form), Parts = [FormPart.Code("form")] },
        ["unquote-splicing"] = new("(unquote-splicing list)", "Marks a list, inside a quasiquote, to have its items put in its place. ,@x is short for it. It is an error outside a quasiquote.") { Evaluate = static (_, form) => throw SpliceOutside(form), Parts = [FormPart.Code("list")], Arity = Arity.Unchecked },
        ["define"] = new("(define name expr) or (define (name parameter...) [doc] body...)", "Binds name in the current scope, to the value of expr or to a function. A string before more body forms is the function's doc.") { CheckStatically = static (form, scope) => CheckSignature(form, scope), Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalDefine(form, context.KernelScope)), Example = "(define total 0) or (define (add a b) (+ a b))", WrittenParts = ["name", "expr", "parameter", "body"], Fits = static f => f.Length == 3 && f[1] is Symbol || f.Length >= 3 && IsSymbolList(f[1]), Parts = [FormPart.Binds("name"), P.Value("value")], Arity = new(2, 2, "name", "value"), SignatureParts = [P.Parameters("signature"), P.Deferred("body...")], Waiting = Waiting.Define },
        ["defmacro"] = new("(defmacro name (parameter...) [doc] body...)", "Binds a macro: it is given the unevaluated arguments of a call, and gives the code to evaluate in its place. A string before more body forms is its doc.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalDefmacro(form, context.KernelScope)), Example = "(defmacro twice (x) `(do ,x ,x))", WrittenParts = ["name", "parameter", "parameters", "body"], Fits = static f => f.Length >= 4 && f[1] is Symbol && f[2] is List, Parts = [FormPart.Data("name"), FormPart.Binds("list of parameters"), P.Deferred("body...")], MayWait = true },
        ["macroexpand-1"] = new("(macroexpand-1 code)", "Evaluates code, which is a list that may call a macro, and expands the call once.") { Parts = [P.Value("code")], Arity = Arity.Unchecked },
        ["macroexpand"] = new("(macroexpand code)", "Evaluates code, and expands it until it is not a call of a macro.") { Parts = [P.Value("code")], Arity = Arity.Unchecked },
        ["macroexpand-all"] = new("(macroexpand-all code)", "Evaluates code, and expands the calls of macros inside it too.") { Parts = [P.Value("code")], Arity = Arity.Unchecked },
        ["defrecord"] = new("(defrecord name (field...))", "Binds a constructor (name), a predicate (name?) and an accessor for each field (name-field).") { Example = "(defrecord book (title author))", WrittenParts = ["name", "field", "fields"], Fits = static f => f.Length == 3 && f[1] is Symbol && f[2] is List, Parts = [FormPart.Data("name"), FormPart.Data("list of fields")] },
        ["defexception"] = new("(defexception Name [:base Type] (field...))", "Makes a .NET exception class, which Name stands for. A field is a name, or (name Type).", "Type") { Parts = [FormPart.Data("name"), FormPart.Data("[rest...]")], Arity = new(2, 4, "name", "list of fields") },
        ["defclass"] = new("(defclass Name option... member...)", "Makes a public .NET class, which Name stands for in the current scope. Methods run their bodies as functions.") { Redefinable = Redefinition.ByModuleMacro, Parts = [.. P.WithMembers("more", FormPart.Data("name"))] },
        ["definterface"] = new("(definterface Name member...)", "Makes a public .NET interface, which Name stands for in the current scope.") { Parts = [.. P.WithMembers("member", FormPart.Data("name"))] },
        ["reify"] = new("(reify clause...)", "Makes one object of a class that has no name, whose methods see the variables around it.") { Parts = [.. P.ReifyParts], Arity = Arity.Unchecked, Waiting = Waiting.Reify },
        ["base"] = new("(base .Method object argument...)", "In a method of a class made by defclass, calls the base class's method.") { Parts = [FormPart.Data(".Method"), P.Argument("object"), P.Argument("[argument...]")] },
        ["raise-event"] = new("(raise-event object Name argument...)", "In a method of a class made by defclass, raises the event Name of object.") { Parts = [P.Value("object"), FormPart.Data("name of the event"), P.Argument("[argument...]")] },
        ["defgeneric"] = new("(defgeneric name (parameter...))", "Binds a generic function with no methods in the current scope.") { Parts = [FormPart.Data("name"), FormPart.Data("list of parameters"), FormPart.Data("[doc]")] },
        ["defmethod"] = new("(defmethod name (parameter...) body...)", "Adds a method to a generic function. A parameter is a name, or (name type) to specialise it.") { Redefinable = Redefinition.ByModuleMacro, Parts = [FormPart.Data("name"), FormPart.Binds("list of parameters"), P.Deferred("body...")] },
        ["defprotocol"] = new("(defprotocol name (function (parameter...))...)", "Declares a generic function for each signature.") { Parts = [FormPart.Data("name"), FormPart.Data("[signature...]")] },
        ["extend"] = new("(extend type protocol (function (parameter...) body...)...)", "Adds methods of a protocol's functions, specialised on the first parameter, for a type.", "type") { Parts = [FormPart.Data("type"), P.Value("protocol"), P.Group("[method...]", FormPart.Data("name"), P.Parameters("list of parameters"), P.Deferred("[body...]"))] },
        ["lambda"] = new("(lambda (parameter...) [doc] body...)", "Makes a function over the current scope. A string before more body forms is its doc.") { CheckStatically = static (form, scope) => EvalLambda(form, scope), Evaluate = static (context, form) => Step.Value(EvalLambda(form, context.KernelScope)), Example = "(lambda (x) (+ x 1))", WrittenParts = ["parameter", "parameters", "body"], Fits = static f => f.Length >= 3 && IsSymbolList(f[1]), Parts = [P.Parameters("list of parameters"), P.Deferred("body...")], MakesFunction = true },
        ["async-lambda"] = new("(async-lambda (parameter...) body...)", "Makes a function that can await, and gives a task when called.") { CheckStatically = static (form, scope) => EvalLambda(form, scope), Example = "(async-lambda (ms) (delay-async ms))", WrittenParts = ["parameter", "parameters", "body"], Fits = static f => f.Length >= 3 && IsSymbolList(f[1]), Parts = [P.Parameters("list of parameters"), P.Deferred("body...")], MakesFunction = true },
        ["await"] = new("(await task)", "In an async function, waits for a task and gives its result.") { Evaluate = static (_, form) => throw AwaitOutsideAsync(form), Parts = [P.Value("task")], Waiting = Waiting.Await },
        ["reflect"] = new("(reflect type [:static|:instance|:all] [option...])", "Lists the public properties, fields, events and methods of a .NET type.", "type") { CheckNames = static form => CheckOptionNames(form.Rest.Rest, "reflect", "static", "instance", "all"), Parts = [FormPart.Data("type"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "type") },
        ["namespaces"] = new("(namespaces [namespace] [:recursive] [option...])", "Lists the .NET namespaces directly inside one, or the top level ones.") { CheckNames = static form => CheckOptionNames(form.Rest.IsEmpty || form.Rest.First is KeywordValue ? form.Rest : form.Rest.Rest, "namespaces", "recursive"), Parts = [P.NameOrValue("[namespace]"), P.Value("[option...]")], Arity = Arity.Unchecked },
        ["types"] = new("(types namespace [:recursive] [option...])", "Lists the public types in a .NET namespace, leaving out those nested in other types.") { CheckNames = static form => CheckOptionNames(form.Rest.Rest, "types", "recursive"), Parts = [P.NameOrValue("namespace"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "namespace") },
        ["names"] = new("(names [:kind...] [option...])", "Lists what can be named where it is called, each as a name and its kind.") { CheckNames = static form => CheckOptionNames(form.Rest, "names", Kinds), Parts = [P.Value("[option...]")], Arity = Arity.Unchecked },
        ["modules"] = new("(modules)", "Lists, in order, the names of the modules that have been loaded.") { Parts = [] },
        ["lazy-seq"] = new("(lazy-seq body...)", "Makes a sequence whose body is evaluated when it is first read, not now.") { CheckStatically = static (form, _) => LazyForms.RequireBody(form), Evaluate = static (context, form) => LazyForms.LazySeq(context, form), Parts = [P.Deferred("body...")] },
        ["new"] = new("(new Type argument...)", "Makes a .NET object.", "Type") { Example = "(new System.Text.StringBuilder \"a\")", WrittenParts = ["Type", "type"], Fits = static f => f.Length >= 2 && f[1] is Symbol, Parts = [FormPart.Data("type"), P.Argument("[argument...]")] },
        ["mutable-dict"] = new("(mutable-dict [(KeyType ValueType)] (key value)...)", "Makes a .NET Dictionary. With no types written, they are those the keys and values share, or else object.", "KeyType", "ValueType") { Redefinable = Redefinition.ByAnyBinding, Parts = [P.Group("[entry...]", P.Value("key"), P.Value("value"))], Arity = Arity.Unchecked, Waiting = Waiting.Dictionary },
        ["mutable-set"] = new("(mutable-set [Type] item...)", "Makes a .NET HashSet. With no type written, it is the one the items share, or else object.", "Type") { Redefinable = Redefinition.ByAnyBinding, Parts = [P.Value("[item...]")], Arity = Arity.Unchecked, Waiting = Waiting.HashSet },
        ["set!"] = new("(set! place value)", "Sets a property, field or indexer, where the place is a variable, Type:Member or (.Member object).") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalSet(form, context.KernelScope)), WrittenParts = ["place", "value"], Parts = [P.Place("place") with { MemberIsWritten = true }, P.Value("value")] },
        ["add!"] = new("(add! event handler)", "Adds a handler to a .NET event, written as Type:Event or (.Event object).") { WrittenParts = ["event", "handler"], Parts = [P.Place("event"), P.Value("handler")] },
        ["remove!"] = new("(remove! event handler)", "Removes a handler from a .NET event, written as Type:Event or (.Event object).") { WrittenParts = ["event", "handler"], Parts = [P.Place("event"), P.Value("handler")] },
        ["cast"] = new("(cast Type value)", "Converts the value to the .NET type, and fails if it can't be.", "Type") { WrittenParts = ["Type", "type", "value"], Parts = [FormPart.Data("type"), P.Value("value")] },
        ["as"] = new("(as Type value)", "Gives the value if it is already the .NET type, or can be passed as one unchanged, and otherwise nil.", "Type") { WrittenParts = ["Type", "type", "value"], Parts = [FormPart.Data("type"), P.Value("value")] },
        ["typeof"] = new("(typeof Type)", "Gives the .NET type, to be passed to a function such as instance?.", "Type") { WrittenParts = ["Type", "type"], Parts = [FormPart.Data("type")] },
        ["defunion-types"] = new("(defunion-types Name Type...)", "Makes a union of .NET types, which needs .NET 11 or later.", "Type") { Parts = [FormPart.Data("[name]"), P.AnyClause(":members", P.Method), FormPart.Data("[type...]")], Arity = Arity.Unchecked },
        ["try"] = new("(try body... (catch pattern name [:when test] body...)... (finally body...))", "Evaluates the body, and if it throws, the body of the first catch whose pattern fits. A finally is evaluated however the body is left.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalTry(form, context.KernelScope)), Example = "(try (risky) (catch System.Exception e (.Message e)))", Parts = [P.Catch, P.Finally, FormPart.Code("[body...]")], Arity = Arity.Unchecked, Waiting = Waiting.Try },
        ["throw"] = new("(throw exception)", "Throws an exception.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalThrow(form, context.KernelScope)), Example = "(throw (new System.InvalidOperationException \"no stock\"))", WrittenParts = ["exception"], Parts = [P.Value("exception")] },
        ["raise-error"] = new("(raise-error message [:title text] [:blame parameter] [:expected text] [:actual value] [:explanation text] [:label text] [:hint text] [:exception exception] [:fix code] [:fixes codes] [:fix-title text] [:confidence level])", "Raises an error with the parts of a diagnostic. One that blames a parameter is shown at what the caller wrote for it.") { Parts = [P.Value("message"), P.Option(":blame"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "message") },
        ["check-on-error"] = new("(check-on-error parameter test expected expression)", "Gives the value of the expression. If that fails and the test is false, the argument is blamed instead.") { Parts = [FormPart.Data("parameter"), FormPart.Code("test"), FormPart.Code("expected text"), FormPart.Code("expression")], Waiting = Waiting.CheckOnError },
        ["using"] = new("(using (name value...) body...)", "Like let for things that must be disposed of, which happens to each, last first, however the body is left.") { Example = "(using (reader (new System.IO.StringReader \"a\")) (.ReadLine reader))", WrittenParts = ["name", "value", "body"], Fits = static f => f.Length >= 3 && IsBindings(f[1]), Parts = [P.Bindings(P.Value("value")), FormPart.Code("body...")], Waiting = Waiting.Using, MayWait = true },
        ["import"] = new("(import Type :as Name), (import Namespace) or (import (Namespace Type...))", "Lets Name be written for a .NET type, or the extension methods of a namespace be called, or each type of a list be written by its name.", "Type") { Evaluate = static (context, form) => Step.Value(EvalImport(form, context.KernelScope)), Parts = [FormPart.Data("[type or namespace...]")], Arity = new(1, int.MaxValue, "type or namespace") },
        ["require"] = new("(require \"path\" [:as alias] [:refer (name...)] [:reload true] [:rename ((name other)...)])", "Evaluates a file the first time it is asked for. For a module, :as lets alias/name be written for each export, and :refer lets the names themselves be written. A name that starts lispish., such as lispish.frames, is a module that ships with Lispish.") { Evaluate = static (context, form) => Step.Value(context.KernelEvaluator.EvalRequire(form, context.KernelScope)), CheckNames = static form => CheckRequireNames(form), Example = "(require \"shapes.lsp\" :as shapes)", Parts = [P.NameOrValue("path"), P.Option(":as"), P.Option(":refer"), P.Option(":rename"), P.Value("[option...]")], Arity = new(1, int.MaxValue, "path"), Waiting = Waiting.Require, MayWait = true },
        ["module"] = new("(module name (export name...))", "The first form of a file that is a module. What it exports is what it has defined by the end of the file.") { Evaluate = static (_, form) => throw ModuleNotFirst(form), Parts = [FormPart.Data("[name...]")], Arity = new(1, int.MaxValue, "name") },
        ["needs"] = new("(needs name...)", "The first form of a file of the core library: the files it uses, which are loaded before it.") { Evaluate = static (_, form) => throw NeedsNotFirst(form), Parts = [FormPart.Data("[name...]")], Arity = Arity.Unchecked },
        ["if"] = CheckedByParts(new("(if test then [else])", "Evaluates then if test is true, and otherwise else.") { Evaluate = static (context, form) => ControlForms.If(context, form), Example = "(if (> x 0) \"more\" \"none\")", Parts = [P.Value("test"), FormPart.Code("value for when it is true") with { Word = "then" }, FormPart.Code("[value for when it is not]") with { Word = "else" }], Waiting = Waiting.If }),
        ["let"] = new("(let (name value...) body...)", "Evaluates the body with each name bound to its value, in order.") { CheckStatically = static (form, scope) => CheckLet(form, scope), Redefinable = Redefinition.ByModuleMacro, Example = "(let (x 1 y 2) (+ x y))", WrittenParts = ["name", "value", "body"], Fits = static f => f.Length >= 3 && IsBindings(f[1]), Parts = [P.Bindings(FormPart.Code("value")), FormPart.Code("body...")], Waiting = Waiting.Let },
        ["cond"] = new("(cond test result...)", "Evaluates the result of the first test that is true, and gives nil if none is.") { CheckStatically = static (form, scope) => CheckCond(form, scope), Redefinable = Redefinition.ByModuleMacro, Example = "(cond (> x 0) :more true :none)", Parts = [FormPart.Code("[test and result...]")], Arity = Arity.Unchecked, Waiting = Waiting.Cond },
        ["and"] = new("(and expr...)", "Evaluates each expression in order, and gives the first value that is false, or else the last one.") { Evaluate = static (context, form) => ControlForms.And(context, form), WrittenParts = ["expr"], Parts = [FormPart.Code("[expr...]")], Waiting = Waiting.And },
        ["or"] = new("(or expr...)", "Evaluates each expression in order, and gives the first value that is true, or else the last one.") { Evaluate = static (context, form) => ControlForms.Or(context, form), WrittenParts = ["expr"], Parts = [FormPart.Code("[expr...]")], Waiting = Waiting.Or },
        ["do"] = new("(do expr...)", "Evaluates each expression in order, and gives the last.") { Evaluate = static (context, form) => ControlForms.Do(context, form), WrittenParts = ["expr", "body"], Parts = [P.Value("[expr...]")], Waiting = Waiting.Do }
    };

    // It is after the table, which it is made from.
    internal static FormRegistry CoreForms { get; } = new(SpecialFormTable);

    /// <summary>How a special form is written and what it does; null if the name is not one.</summary>
    public static SpecialForm? SpecialFormOf(string name) => CoreForms.Find(name);

    /// <summary>The names that are handled by the evaluator itself, rather than being bound to anything.</summary>
    public static IReadOnlyList<string> SpecialForms { get; } = CoreForms.Names;
}
