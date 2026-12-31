using Lispish;

namespace Lispish.Tests;

public class CompleterTests
{
    // The cursor is where the | is, or at the end.
    private static (string Replaced, IReadOnlyList<string> Items) Complete(string source, string setup = "")
    {
        using var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(setup)) evaluator.Eval(expression);
        var cursor = source.IndexOf('|');
        if (cursor < 0) cursor = source.Length;
        else source = source.Remove(cursor, 1);
        var found = new Completer(evaluator).Complete(source, cursor);
        return (source[found.Start..cursor], found.Items);
    }

    // As for an import written at the top level: once the call has run, the alias is there to complete after. One that a
    // call inside a function defines is only the call's.
    [Fact]
    public void TheMembersOfAnAliasThatAMacroDefinedAtTheTopLevelAreCompleted()
    {
        const string setup = "(defmacro m [] `(import System.Math :as sums)) (m)";
        Assert.Contains("Max", Complete("(sums:Ma", setup).Items);
    }

    [Theory]
    [InlineData("(names :fun|", ":function")]
    [InlineData("(names :fun|)", ":function")]
    [InlineData("(types :en|", ":enum")]
    [InlineData("(types :en|)", ":enum")]
    [InlineData("(types :rec|)", ":record")]
    [InlineData("(reflect System.String :mat|)", ":match")]
    [InlineData("(meta-keys :enum-v|", ":enum-value")]
    [InlineData("(meta-keys :enum-v|)", ":enum-value")]
    public void TheOptionsOfAQueryAreCompleted(string source, string option) => Assert.Contains(option, Complete(source).Items);

    [Theory]
    [InlineData("(names :k|)", ":kind")]
    [InlineData("(types System.IO :en|)", ":enum")]
    public void AnOptionThatAQueryDoesNotTakeIsNotOffered(string source, string option) =>
        Assert.DoesNotContain(option, Complete(source).Items);

    [Theory]
    [InlineData("(my/")]
    [InlineData("(my/th")]
    public void ANameWithASlash_IsStillMatchedOnceTheSlashIsTyped(string source)
    {
        var (replaced, items) = Complete(source, "(defn my/thing [] 1) (defn my/other [] 2)");
        Assert.Equal(source[1..], replaced);
        Assert.Contains("my/thing", items);
        Assert.DoesNotContain("my/other", Complete("(my/th", "(defn my/thing [] 1) (defn my/other [] 2)").Items);
    }

    // What each suggestion is said to be, by name.
    [Fact]
    public void TheHelpersWhoseNamesStartWithPercent_ComeAfterEverythingElse()
    {
        using var evaluator = new Evaluator();
        var everything = new Completer(evaluator).Complete("(", 1, all: true).Items;
        var first = everything.TakeWhile(name => !name.StartsWith('%')).Count();
        Assert.Contains("map", everything.Take(first));
        Assert.NotEmpty(everything.Skip(first));
        Assert.All(everything.Skip(first), name => Assert.StartsWith("%", name));
        Assert.NotEmpty(Complete("(%").Items);
    }

    private static Dictionary<string, string?> Details(string source, string setup = "")
    {
        using var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(setup)) evaluator.Eval(expression);
        var found = new Completer(evaluator).Complete(source, source.Length);
        return found.Items.Select((item, i) => (item, found.Detail(i))).ToDictionary(p => p.item, p => p.Item2);
    }

    [Fact]
    public void ADefinedFunction_IsDescribedByItsParameters() => Assert.Equal(
        "(area-of r)", Details("(area", "(defn area-of [r] r)")["area-of"]);

    [Fact]
    public void ABuiltInFunction_IsDescribedByItsParameters() => Assert.StartsWith("(map f coll & colls) - Gives a lazy sequence of f called", Details("(ma")["map"]);

    [Fact]
    public void WhatHasNoParameters_IsDescribedByWhatItIs()
    {
        Assert.Equal("(quote x) - Gives x as it is written, without evaluating it. 'x is short for it.", Details("(quot")["quote"]);
        Assert.StartsWith("(case x value result... [default]) - Compares x with each value", Details("(cas")["case"]);
        Assert.Equal("(mac x)", Details("(m", "(defmacro mac [x] x)")["mac"]);
        Assert.Equal("value", Details("(pi", "(def pie 3)")["pie"]);
        Assert.Equal("REPL command", Details("(in-m")["in-module"]);
    }

    [Fact]
    public void AMacroThatDeclaresItsShape_IsDescribedByIt() => Assert.Equal(
        "(when test [body...]) - Evaluates the body if test is true, and gives nil if not.", Details("(whe")["when"]);

    [Fact]
    public void WhatTheTextDefines_IsOffered_ThoughNothingHasBeenEvaluated()
    {
        Assert.Contains("squarer", Complete("(defn squarer [x] x)\n(def total 3)\n(defrecord point [x y])\n(squ").Items);
        Assert.Contains("squarer", Complete("(defn squarer [x\n(squa").Items); // even where the text does not parse
        Assert.Contains("total", Complete("(def total 3)\n(tot").Items);
        Assert.Contains("point", Complete("(defrecord point [x y])\n(poi").Items);
    }

    [Fact]
    public void WhatTheTextDefines_IsDescribedByItsFirstLine() =>
        Assert.Equal("(defn squarer [x]", Details("(defn squarer [x]\n  (* x x))\n(squa")["squarer"]);

    // What each suggestion is, by name.
    private static Dictionary<string, string?> Kinds(string source, string setup = "")
    {
        using var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(setup)) evaluator.Eval(expression);
        var found = new Completer(evaluator).Complete(source, source.Length);
        return found.Items.Select((item, i) => (item, found.Kind(i))).ToDictionary(p => p.item, p => p.Item2);
    }

    [Fact]
    public void EachNameHasAKind()
    {
        Assert.Equal("function", Kinds("(ma")["map"]);
        Assert.Equal("macro", Kinds("(whe")["when"]);
        Assert.Equal("special-form", Kinds("(quot")["quote"]);
        Assert.Equal("value", Kinds("(pi", "(def pie 3)")["pie"]);
        Assert.Equal("command", Kinds("(in-m")["in-module"]);
        Assert.Equal("function", Kinds("(defn sq [x] x)\n(s")["sq"]);
        Assert.Equal("value", Kinds("(def total 3)\n(to")["total"]);
        Assert.Equal("record-type", Kinds("(defrecord point [x y])\n(poi")["point"]);
        Assert.Equal("class", Kinds("(defclass shape)\n(sha")["shape"]);
        Assert.Equal("member", Kinds("(System.Math:Ab")["Abs"]);
    }

    [Fact]
    public void ADotNetName_HasNoKindButNamespaceOrType() => Assert.Equal("namespace", Kinds("(System.Collections.Gen")["Generic"]);

    [Fact]
    public void TheNamesBoundAroundTheCursor_AreOffered()
    {
        Assert.Equal("local", Kinds("(defn area [radius] (* ra")["radius"]);
        Assert.Equal("parameter", Details("(defn area [radius] (* ra")["radius"]);
        Assert.Equal("let name", Details("(let [total 0] (to")["total"]);
        Assert.DoesNotContain("radius", Complete("(defn area [radius] radius)\n(ra").Items);
        Assert.Equal("local", Kinds("(defn f [map] (ma")["map"]); // hiding the built-in
    }

    [Fact]
    public void Keywords_AreOfferedFromTheFormsAroundTheCursorAndFromTheText()
    {
        Assert.Equal(":ref", Complete("(require \"lib.lsp\" :ref").Replaced);
        Assert.Contains(":refer", Complete("(require \"lib.lsp\" :ref").Items);
        Assert.Contains(":implements", Complete("(defclass shape (:imp").Items);
        Assert.Contains(":priority", Complete("(def job (list :priority 1))\n(get job :pri").Items);
        Assert.Equal("keyword", Kinds("(match x :el")[":else"]);
        Assert.DoesNotContain(Complete("(re").Items, i => i.StartsWith(':'));
    }

    [Fact]
    public void WhatIsNearerComesFirst_ThenWhatMatchesInCase()
    {
        var (_, items) = Complete("(def max-width 1)\n(defn f [maxi] (ma");
        Assert.Equal(["maxi", "max-width"], items.Take(2));
        Assert.True(items.ToList().IndexOf("map") > 1);
    }

    [Theory]
    [InlineData("(defn area [radius]\n  (* rad|))", "radius", "A parameter.", "(defn area [radius]", 1)]
    [InlineData("(let [x 1]\n  (let [x 2]\n    x|))", "x", "A let name.", "(let [x 2]", 2)]
    [InlineData("(let [dog 5] ($ \"{dog|}\"))", "dog", "A let name.", "(let [dog 5] ($ \"{dog}\"))", 1)]
    [InlineData("(defn f [map] ma|)", "map", "A parameter.", "(defn f [map] ma)", 1)]
    public void HelpForALocal_ShowsTheLineThatBindsIt(string source, string name, string doc, string declared, int line)
    {
        using var evaluator = new Evaluator();
        var help = new Completer(evaluator).Help(name, source.Replace("|", ""), source.IndexOf('|'))!;

        Assert.Equal("local", help.Kind);
        Assert.Equal(doc, help.Doc);
        Assert.Equal(declared, help.Example);
        Assert.Equal(line, help.Line);
    }

    [Fact]
    public void WhatAProgramDefines_IsNotShownTheLibrarysExamples()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn join [x] x) (defmacro when [x] x)");
        var completer = new Completer(evaluator);

        Assert.Null(completer.Help("join")!.Example);
        Assert.Null(completer.Help("when")!.Example);
    }

    [Fact]
    public void HelpForAName_HasEachPartOfIt()
    {
        var completer = new Completer(new Evaluator());

        var loop = completer.Help("when")!;
        var condition = completer.Help("if")!;
        var send = completer.Help("spawn")!;

        Assert.Equal("macro", loop.Kind);
        Assert.StartsWith("(when test", loop.Signature);
        Assert.StartsWith("Evaluates the body if test is true", loop.Doc);
        Assert.Contains("(when false 2)", loop.Example);
        Assert.Equal("special-form", condition.Kind);
        Assert.EndsWith(";=> nil", condition.Example);
        Assert.Equal("(spawn worker 5)", send.Example);
        Assert.Null(completer.Help("not-a-name"));
    }

    [Fact]
    public void ANameCanBeDocumentedInFull()
    {
        using var evaluator = new Evaluator();
        var completer = new Completer(evaluator);
        var map = completer.Documentation("map")!;
        Assert.StartsWith("(map f coll & colls)", map);
        Assert.Contains("function", map.Split('\n')[1]);
        Assert.Contains("Gives a lazy sequence of f called", map);
        Assert.Contains("(if test then [else])", completer.Documentation("if"));
        Assert.Null(completer.Documentation("not-a-name"));
        Assert.Equal("(defn squarer [x]", completer.Documentation("squarer", "(defn squarer [x]\n  (* x x))")?.Split('\n')[0]);
    }

    [Fact]
    public void AClassOfTheTextOffersItsStaticMembers()
    {
        var (replaced, items) = Complete("(defclass Counter (static Make [n] Counter 1) (static Zero [] Counter 0) (method Bump [this] void 1))\n(Counter:");
        Assert.Equal("", replaced);
        Assert.Equal(["Make", "Zero"], items);
    }

    [Fact]
    public void AClassBodyOffersItsFormsBeforeABracketIsTyped()
    {
        var (replaced, items) = Complete("(defclass C ", "");
        Assert.Equal("", replaced);
        Assert.Contains("(method", items);
        Assert.Contains("(property", items);
        Assert.Contains("(:implements", items);
        Assert.Equal("(method Name [this parameter...] ReturnType body...)", Details("(defclass C ")["(method"]);
        Assert.Contains("(method", Complete("(defclass C (property P int)\n  ").Items);
        Assert.DoesNotContain("(method", Complete("(defclass ").Items); // the name comes first
        Assert.Empty(Complete("(if true ").Items);
    }

    [Fact]
    public void WhereATypeIsWritten_OnlyTypesAreOffered()
    {
        var (replaced, items) = Complete("(defclass C (property P ");
        Assert.Equal("", replaced);
        Assert.Contains("int", items);
        Assert.Contains("string", items);
        Assert.Contains("System", items); // to go on to a type of a namespace
        Assert.DoesNotContain("map", items);
        Assert.DoesNotContain("if", items);
        Assert.Contains("int", Complete("(defclass C (property P in").Items);
        Assert.DoesNotContain("inc", Complete("(defclass C (property P in").Items);
    }

    [Fact]
    public void TheTypesTheTextDefinesAreOfferedFirst()
    {
        var text = "(defclass Person (property Name string))\n(definterface IShape (property Area double get))\n(defrecord point [x y])\n(defclass C (property P ";
        var (_, items) = Complete(text);
        Assert.Equal(["C", "IShape", "Person", "point"], items.Take(4).Order(StringComparer.Ordinal)); // C is the class being written, which may name itself
        Assert.Equal("class", Kinds(text)["Person"]);
        Assert.Equal("int", items.Single(i => i == "int"));
    }

    [Fact]
    public void ACallInATypesPlace_IsCompletedAsAnyCallIs()
    {
        Assert.Contains("map", Complete("(defclass C (property P (ma").Items);
        Assert.Contains("typeof", Complete("(new (type").Items);
    }

    [Fact]
    public void ABaseIsOnlyAClass_AndAnInterfaceOnlyAnInterface()
    {
        var setup = "(defclass Animal)\n(definterface IShape)\n";
        var bases = Complete(setup + "(defclass C (:extends ").Items;
        Assert.Contains("Animal", bases);
        Assert.DoesNotContain("IShape", bases);
        var interfaces = Complete(setup + "(defclass C (:implements ").Items;
        Assert.Contains("IShape", interfaces);
        Assert.DoesNotContain("Animal", interfaces);
        Assert.Contains("IShape", Complete(setup + "(definterface J (:extends ").Items);
        Assert.DoesNotContain("Animal", Complete(setup + "(definterface J (:extends ").Items);
    }

    [Fact]
    public void ATypeAfterAKeywordOfAForm_IsCompletedWithTypes()
    {
        var items = Complete("(defexception MyError :base ").Items;
        Assert.Contains("int", items);
        Assert.DoesNotContain("map", items);
        Assert.Contains("map", Complete("(defexception MyError [ma").Items);
    }

    [Fact]
    public void TheTypesOfAMutableDictAreCompletedWithTypes()
    {
        Assert.Contains("int", Complete("(mutable-dict (string ").Items);
        Assert.DoesNotContain("map", Complete("(mutable-dict (string ").Items);
        Assert.Contains("map", Complete("(mutable-dict (\"a\" (ma").Items);
    }

    [Fact]
    public void ATypesNamespacesAreDrilledInto() => Assert.Contains("Generic", Complete("(defclass C (property P System.Collections.Gen").Items);

    [Fact]
    public void TypesAreWrittenAfterTheNameOfAMethodsReturnAndOfAParameter()
    {
        Assert.Contains("void", Complete("(defclass C (method M [this] ").Items);
        Assert.Contains("int", Complete("(defclass C (method M [this (n ").Items);
        Assert.Contains("int", Complete("(defclass C (static S [(n ").Items);
        Assert.Contains("string", Complete("(defclass C (event E ").Items);
        Assert.Contains("string", Complete("(defclass C (:extends ").Items);
        Assert.DoesNotContain("map", Complete("(defclass C (method M [this (n ").Items);
    }

    [Fact]
    public void ThingsThatAreNotTypesStayNormal()
    {
        Assert.DoesNotContain("int", Complete("(defclass C (property ").Items); // a name
        Assert.DoesNotContain("int", Complete("(defclass C (method M [this] void ").Items); // a body
        Assert.Contains("map", Complete("(defclass C (method M [this] void (ma").Items);
        Assert.Contains("string", Complete("(new str").Items);
        Assert.Contains("string", Complete("(cast str").Items);
        Assert.DoesNotContain("map", Complete("(cast ").Items);
    }

    [Fact]
    public void EveryTypePlaceInASignatureIsCompletedWithTypes()
    {
        // Any parameter written as Type, ReturnType, Base or the like in a signature takes only types, so that a form
        // that is added with one is held to it.
        var cases = Evaluator.SpecialForms.Select(n => (Prefix: "", Name: n, Signature: Evaluator.SpecialFormOf(n)!.Signature, Types: Evaluator.SpecialFormOf(n)!.Types))
            .Concat(FormHelp.Bodies.SelectMany(b => b.Value.Where(m => !m.Head.StartsWith(':')).Select(m => (Prefix: $"({b.Key} X ", Name: m.Head, m.Signature, m.Types))));
        var checkedAny = 0;
        foreach (var (prefix, name, signature, types) in cases)
        foreach (var way in FormHelp.Alternatives(signature))
        {
            var parameters = FormHelp.Parse(way).Parameters;
            for (var i = 0; i < parameters.Count; i++)
            {
                if (!FormHelp.IsTypeParameter(parameters[i], types)) continue;
                var text = $"{prefix}({name} {string.Concat(parameters.Take(i).Select(_ => "x "))}";
                var items = Complete(text).Items;
                Assert.True(items.Contains("int") && !items.Contains("map"), $"Only types are offered for '{parameters[i]}' in {way}: {text}");
                checkedAny++;
            }
        }

        Assert.True(checkedAny > 8);
    }

    // Parameters that are named like a type but are not written as one: none yet. A form that has one says so here.
    private static readonly HashSet<(string Form, string Parameter)> NotATypeAfterAll = [];

    [Fact]
    public void EveryDeclaredTypeIsInTheSignature_AndEveryParameterLikeATypeIsDeclared()
    {
        var forms = Evaluator.SpecialForms.Select(n => (Name: n, Signature: Evaluator.SpecialFormOf(n)!.Signature, Types: Evaluator.SpecialFormOf(n)!.Types))
            .Concat(FormHelp.Bodies.SelectMany(b => b.Value.Select(m => (Name: $"{b.Key}/{m.Head}", m.Signature, m.Types))));
        foreach (var (name, signature, types) in forms)
        {
            var parameters = FormHelp.Alternatives(signature).SelectMany(w => FormHelp.Parse(w).Parameters)
                .Select(p => p.EndsWith("...", StringComparison.Ordinal) ? p[..^3] : p).ToHashSet();
            var words = System.Text.RegularExpressions.Regex.Split(signature, @"[^A-Za-z]+").ToHashSet();
            foreach (var type in types.Select(FormHelp.NameOf)) Assert.True(words.Contains(type), $"{name} declares '{type}', which its signature does not have: {signature}");
            foreach (var parameter in parameters.Where(FormHelp.LooksLikeAType))
                Assert.True(types.Select(FormHelp.NameOf).Contains(parameter) || NotATypeAfterAll.Contains((name, parameter)), $"{name} has '{parameter}', which looks like a type: declare it, or list it as not one: {signature}");
        }
    }

    [Fact]
    public void ADotNetName_HasNoDescription() => Assert.Null(Details("(System.Collections.Gen")["Generic"]);

    [Fact]
    public void WhenAskedForAll_NamesAreOfferedBeforeAnythingIsTyped()
    {
        using var evaluator = new Evaluator();
        var completer = new Completer(evaluator);
        Assert.Empty(completer.Complete("(", 1).Items);
        var found = completer.Complete("(", 1, all: true);
        Assert.Equal(1, found.Start);
        Assert.Contains("map", found.Items);
        Assert.Contains("if", found.Items);
        Assert.Contains("in-module", found.Items); // a REPL command, as the line is only a bracket
        Assert.Equal(found.Items.Count, found.Items.Distinct().Count());
    }

    [Fact]
    public void WhenAskedForAll_NothingIsOfferedInAStringOrAComment()
    {
        using var own = new Evaluator();
        var completer = new Completer(own);
        Assert.Empty(completer.Complete("(str \"a ", 8, all: true).Items);
        Assert.Empty(completer.Complete("; ", 2, all: true).Items);
    }

    [Fact]
    public void SuggestsSpecialForms()
    {
        var (replaced, items) = Complete("(def");
        Assert.Equal("def", replaced);
        Assert.Equal(["def", "defclass", "defconstraint", "defenum", "defexception", "defgeneric", "definterface", "defmacro", "defmeta", "defmethod", "defn", "defn-async", "defpattern", "defprotocol", "defrecord", "defserver", "defstage", "deftype", "defunion", "defunion-types"], items);
    }

    [Fact]
    public void SuggestsWhatHasBeenDefined() => Assert.Equal(
        ["area-of-circle", "area-of-square"],
        Complete("(+ 1 (area-", "(defn area-of-circle [r] r) (def area-of-square 1)").Items);

    [Fact]
    public void SuggestsRecordTypesOnceEvenWhenAFunctionSharesTheName() => Assert.Equal(
        ["point", "point?"], Complete("(poi", "(defrecord point [x])").Items);

    [Theory]
    [InlineData("(defn-a", "defn-async")]
    [InlineData("(fn-a", "fn-async")]
    [InlineData("(list (awa", "await")]
    public void SuggestsTheAsyncForms(string source, string name) => Assert.Contains(name, Complete(source).Items);

    [Theory]
    [InlineData("(define-a")]
    [InlineData("(lam")]
    [InlineData("(async-l")]
    public void DoesNotSuggestARemovedName(string source) => Assert.Empty(Complete(source).Items);

    [Fact]
    public void SuggestsBuiltInTypes() => Assert.Contains("bigint", Complete("(defmethod area [(x big").Items);

    [Fact]
    public void IgnoresCase() => Assert.Contains("defmacro", Complete("(DEFM").Items);

    [Fact]
    public void ReplacesOnlyWhatIsBeforeTheCursor() => Assert.Equal("fn-", Complete("(fn-|xyz)").Replaced);

    [Theory]
    [InlineData("(ex", "exit")]
    [InlineData("(cle", "clear")]
    [InlineData("(mo", "more")]
    public void SuggestsReplCommandsAtTheStart(string source, string command) =>
        Assert.Contains(command, Complete(source).Items);

    [Fact]
    public void ReplCommandsAreNotSuggestedElsewhere() => Assert.DoesNotContain("quit", Complete("(list (qu").Items);

    [Theory]
    [InlineData("")]
    [InlineData("(")]
    [InlineData("(list ")]
    [InlineData("\"def")]
    [InlineData("; def")]
    [InlineData("#| def")]
    [InlineData(":def")]
    [InlineData("12")]
    [InlineData("\\d")]
    [InlineData("(defmacro")] // the only suggestion would be what is already there
    [InlineData("(zzz")]
    public void SuggestsNothing(string source) => Assert.Empty(Complete(source).Items);

    [Fact]
    public void SuggestsTopLevelNamespaces() => Assert.Contains("System", Complete("(types Sys").Items);

    [Fact]
    public void SuggestsNamespacesAndTypesInsideANamespace()
    {
        var (replaced, items) = Complete("(types System.T");
        Assert.Equal("T", replaced);
        Assert.Contains("Text", items);
        Assert.Contains("TimeSpan", items);
        Assert.Contains("Tuple<,>", items);
        Assert.All(items, i => Assert.StartsWith("T", i, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SuggestsEverythingInsideAfterADot()
    {
        var (replaced, items) = Complete("Lispish.Tests.Sample.");
        Assert.Equal("", replaced);
        Assert.Equal(["Box<>", "Callback", "Colour", "Deep", "IShape", "Other", "Point"], items);
    }

    [Fact]
    public void FiltersWithoutRegardToCase() => Assert.Contains("Encoding", Complete("System.Text.e").Items);

    [Theory]
    [InlineData("Nowhere.At.")]
    [InlineData("System..")]
    [InlineData("1.")]
    public void SuggestsNothingForUnknownNamespaces(string source) => Assert.Empty(Complete(source).Items);

    [Fact]
    public void SuggestsStaticMembersAfterAColon()
    {
        var (replaced, items) = Complete("(list System.Math:");
        Assert.Equal("", replaced);
        Assert.Superset(new HashSet<string> { "Abs", "E", "Max", "PI", "Tau" }, items.ToHashSet());
        Assert.DoesNotContain("ReferenceEquals", items); // every type has it
    }

    [Fact]
    public void FiltersMembers()
    {
        var (replaced, items) = Complete("System.Text.Encoding:u");
        Assert.Equal("u", replaced);
        Assert.Contains("UTF8", items);
        Assert.All(items, i => Assert.StartsWith("U", i, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("System.Math:Abs")] // already typed in full
    [InlineData("System.Math::")]
    [InlineData("Nothing:")]
    [InlineData("System.Math[]:")]
    [InlineData("a:b:")]
    public void SuggestsNoMembers(string source) => Assert.Empty(Complete(source).Items);

    [Fact]
    public void SuggestsNoMembersOfAGenericTypeWithNoTypeArguments() =>
        Assert.Empty(Complete("System.Collections.Generic.Comparer<>:").Items);

    [Fact]
    public void MembersOfAGenericTypeWithNoTypeArgumentsCannotBeRead()
    {
        using var own = new Evaluator();
        var error = Assert.Throws<EvalException>(
            () => own.Eval(Parser.ParseAll("System.Collections.Generic.Comparer<>:Default")[0]));
        Assert.Contains("needs type arguments", error.Message);
    }

    [Fact]
    public void KeepsTheCommasOfAGenericTypeInTheName()
    {
        Assert.Empty(Complete("(types System.Tuple<,>").Items);
        Assert.Empty(Complete("System.Collections.Generic.Dictionary<,>.").Items);
        Assert.Empty(Complete("System.Collections.Immutable.ImmutableDictionary<,>:").Items);
    }

    [Fact]
    public void AnUnquoteStillEndsAName() => Assert.Equal("def", Complete("<,def").Replaced);

    [Theory]
    [InlineData("(+ config.")]
    [InlineData("(+ config.po")]
    public void SuggestsDefinedNamesThatHaveADot(string source)
    {
        var (replaced, items) = Complete(source, "(def config.port 80)");
        Assert.Equal(source[3..], replaced);
        Assert.Equal(["config.port"], items);
    }

    [Fact]
    public void SuggestsWhatAModuleExportsAfterItsAlias()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cmod-{Guid.NewGuid():N}.lsp");
        File.WriteAllText(path, "(module cmod.test (export shout shush)) (defn shout [] 1) (defn shush [] 2) (defn hidden [] 3)");
        try
        {
            var (replaced, items) = Complete("(sx/sh", $"(require \"{path}\" :as sx)");
            Assert.Equal("sh", replaced);
            Assert.Equal(["shout", "shush"], items);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("(defn f\n  \"Says.\"\n  [x] x)")]
    [InlineData("(defn f [x]\n  \"Says.\"\n  x)")]
    [InlineData("(defmacro f [x]\n  \"Says.\"\n  x)")]
    [InlineData("(define (f x)\n  \"Says.\"\n  x)")]
    public void HelpForADefinitionInTheTextGivesItsDocstring(string definition) =>
        Assert.Equal("Says.", new Completer(new Evaluator()).Help("f", definition + "\n(f ", definition.Length + 4)!.Doc);

    [Fact]
    public void HelpForADefinitionInTheTextSaysItsLine() =>
        Assert.Equal(2, new Completer(new Evaluator()).Help("f", "; one\n(defn f [x] x)\n(f ", 22)!.Line);

    [Fact]
    public void AStringThatIsTheWholeBodyIsNotADocstring() =>
        Assert.Null(new Completer(new Evaluator()).Help("f", "(defn f [x] \"x\")\n(f ", 20)!.Doc);

    [Theory]
    [InlineData("define", "`def`", "`defn`")]
    [InlineData("lambda", "`fn`", null)]
    [InlineData("async-lambda", "`fn-async`", null)]
    public void HelpForAnOldFormSaysItIsObsoleteAndWhatToWrite(string name, string instead, string? also)
    {
        var help = new Completer(new Evaluator()).Help(name)!;

        Assert.Equal("obsolete", help.Retired!.Status);
        Assert.Contains(instead, help.Retired.Advice);
        if (also is not null) Assert.Contains(also, help.Retired.Advice);
    }

    [Theory]
    [InlineData("def")]
    [InlineData("when")]
    public void HelpForACurrentNameDoesNotSayItIsRetired(string name) =>
        Assert.Null(new Completer(new Evaluator()).Help(name)!.Retired);

    [Fact]
    public void HelpForAFunctionThatTheTextDeprecatesSaysSo()
    {
        const string text = "(defn old [] 1)\n(deprecate old :since \"0.2\" :use new)\n(old";

        var retired = new Completer(new Evaluator()).Help("old", text, text.Length)!.Retired!;

        Assert.Equal(new Retirement("deprecated", "Deprecated since 0.2. Use `new` instead."), retired);
    }

    [Fact]
    public void HelpForAFunctionThatTheSessionDeprecatedSaysSo()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn old [] 1) (deprecate old :since \"0.2\" :use \"a list\")");

        var retired = new Completer(evaluator).Help("old")!.Retired;

        Assert.Equal(new Retirement("deprecated", "Deprecated since 0.2. Use a list instead."), retired);
    }

    [Fact]
    public void DeprecatedNamesAreSuggestedLastButForHelpers()
    {
        using var evaluator = new Evaluator();
        evaluator.EvalAll("(defn aa-old [] 1) (deprecate aa-old :since \"0.2\")");
        const string text = "(defn aa-mine [] 1)\n(deprecate aa-mine :since \"0.2\")\n(";

        var items = new Completer(evaluator).Complete(text, text.Length, all: true).Items.ToList();

        var firstHelper = items.FindIndex(n => n.StartsWith('%'));
        Assert.Equal(["aa-mine", "aa-old"], items[(firstHelper - 2)..firstHelper]);
        Assert.DoesNotContain("define", items);
    }

    [Theory]
    [InlineData("(defrecord book [title (pages :type Integer)])\n(:|")] // records written and not yet run, code open
    [InlineData("(defrecord book [title (pages :type Integer)])\n(:| b)")]
    [InlineData("(defunion item (book title pages) (film))\n(:|")]
    [InlineData("(defrecord book [title pages])\n(with b :|")]
    public void TheFieldsOfRecordsAreCompletedAfterAColon(string source)
    {
        var items = Complete(source).Items;
        Assert.Contains(":title", items);
        Assert.Contains(":pages", items);
    }

    [Fact]
    public void TheFieldsOfRecordsThatHaveBeenDefinedAreCompleted() =>
        Assert.Contains(":title", Complete("(:ti", "(defrecord book [title])").Items);
}
