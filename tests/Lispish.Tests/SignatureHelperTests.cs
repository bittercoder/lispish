using Lispish;

namespace Lispish.Tests;

public class SignatureHelperTests
{
    private static SignatureLine? Help(string source, string setup = "")
    {
        using var evaluator = new Evaluator();
        foreach (var expression in Parser.ParseAll(setup)) evaluator.Eval(expression);
        var cursor = source.IndexOf('|');
        if (cursor < 0) cursor = source.Length;
        else source = source.Remove(cursor, 1);
        return new SignatureHelper(evaluator).At(source, cursor);
    }

    [Fact]
    public void ABuiltInFunctionShowsItsParametersAndTheOneBeingWritten()
    {
        var help = Help("(map ")!;
        Assert.Equal("(map f coll & colls)", help.Label);
        Assert.Equal(0, help.Active);
        Assert.Equal(["f", "coll", "& colls"], help.Parameters.Select(p => help.Label[p.Start..p.End]));
        Assert.Equal(1, Help("(map inc ")!.Active);
        Assert.Equal(2, Help("(map inc xs ys zs ")!.Active); // the rest stays the one in use
        Assert.Equal(-1, Help("(map|")!.Active);
    }

    [Fact]
    public void OutsideACallThereIsNoHelp()
    {
        Assert.Null(Help(""));
        Assert.Null(Help("(def x 1) "));
        Assert.Null(Help("(map 1) ; (map |"));
    }

    [Theory]
    [InlineData("(ma|p 1)", "map", -1)]
    [InlineData("(|map 1)", "map", -1)]
    [InlineData("(map \"a b |\")", "map", 0)]
    [InlineData("(map inc ; why |\n)", "map", 1)]
    [InlineData("(let [dog 5] ($| \"test {dog}\"))", "$", -1)]
    [InlineData("(let [dog 5] ($ |\"test {dog}\"))", "$", 0)]
    [InlineData("(let [dog 5] ($ \"te|st {dog}\"))", "$", 0)]
    [InlineData("(let [dog 5] ($ \"test {do|g}\"))", "$", 0)]
    [InlineData("(let [dog 5] ($ \"test {dog:N|2}\"))", "$", 0)]
    [InlineData("(let [dog 5] ($ \"test {(inc |dog)}\"))", "inc", 0)]
    [InlineData("(let [dog| 5] dog)", "let", 0)]
    [InlineData("(map (zzz 1 |", "map", 0)]
    [InlineData("(map (|) xs)", "map", 0)]
    [InlineData("(map ((comp inc) |) xs)", "map", 0)]
    public void EveryPlaceInAFormHasTheHelpOfTheNearestKnownCall(string source, string name, int active)
    {
        var help = Help(source)!;
        Assert.Equal(name, help.Name);
        Assert.Equal(active, help.Active);
    }

    [Fact]
    public void ASpecialFormShowsHowItIsWritten()
    {
        var help = Help("(if true ")!;
        Assert.Equal("(if test then [else])", help.Label);
        Assert.Equal(1, help.Active);
        Assert.Equal("(defn name [doc] [parameter...] [:returns type] body...)", Help("(defn f [a] ")!.Label);
        Assert.Equal("(def name value)", Help("(def x ")!.Label);
    }

    [Fact]
    public void AFunctionTheSessionDefinedShowsItsParameters() =>
        Assert.Equal("(area r h)", Help("(area 1 ", "(defn area [r h] (* r h))")!.Label);

    [Fact]
    public void AFunctionTheTextDefinesShowsItsParameters()
    {
        Assert.Equal("(sq x)", Help("(defn sq [x] x)\n(sq ")!.Label);
        Assert.Equal("(twice f x)", Help("(defmacro twice [f x] x)\n(twice ")!.Label);
    }

    [Fact]
    public void AMemberFormShowsHowItIsWritten()
    {
        var help = Help("(defclass C (method Foo ")!;
        Assert.Equal("(method Name [this parameter...] ReturnType body...)", help.Label);
        Assert.Equal(1, help.Active);
    }

    [Fact]
    public void AnUnknownCallLeavesTheCallAroundIt() =>
        Assert.Equal("(map f coll & colls)", Help("(map (zzz 1 |")!.Label);

    [Fact]
    public void ANameBoundAroundTheCursorIsNotTheNameOfTheBuiltIn() =>
        Assert.Equal("defn", Help("(defn f [map] (map ")!.Name);

    [Fact]
    public void AClassBodySaysWhatCanBeWrittenInIt()
    {
        var hint = Help("(defclass C ")!.Hint!;
        Assert.Equal("options: :extends :implements :meta; members: constructor event field method property static", hint);
        Assert.Equal("options: :extends :meta; members: event property static", Help("(definterface I ")!.Hint);
        Assert.Contains("method", Help("(reify ")!.Hint!);
        Assert.Contains("property", hint);
        Assert.Contains("method", hint);
        Assert.Contains(":implements", hint);
        Assert.DoesNotContain("constructor", Help("(definterface I ")!.Hint!);
        Assert.Contains("method", Help("(defclass C (property P int)\n  ")!.Hint!);
        Assert.Null(Help("(if true ")!.Hint);
        Assert.Null(Help("(defclass ")?.Hint); // the name comes first
    }

    // .NET methods: the parameters of the overload that fits what has been written, as name:Type.
    [Fact]
    public void AMethodOfAChainShowsItsParameters()
    {
        var help = Help("(System.Math.PI.TryFormat ")!;
        Assert.StartsWith("(TryFormat destination:Span<Char> charsWritten:Int32& format:ReadOnlySpan<Char> provider:IFormatProvider", help.Label);
        Assert.Equal(0, help.Active);
        Assert.Equal("destination:Span<Char>", help.Label[help.Parameters[0].Start..help.Parameters[0].End]);
        Assert.Equal(1, Help("(System.Math.PI.TryFormat dest ")!.Active);
    }

    [Theory]
    [InlineData("(System.Math.Max ")]
    [InlineData("(System.Math:Max ")]
    public void AStaticMethodShowsItsParametersWhicheverWayItIsWritten(string source)
    {
        var help = Help(source)!;
        Assert.StartsWith("(Max ", help.Label);
        Assert.Contains("overloads", help.Hint);
        Assert.Equal(1, Help(source + "1 ")!.Active);
    }

    [Theory]
    [InlineData("(?System.Environment.CurrentDirectory.Replace \"a\" ", 1)]
    [InlineData("(System.Environment.CurrentDirectory?.Replace ", 0)]
    [InlineData("(let [s \"abc\"] (s?.Substring 1 ", 1)]
    [InlineData("(let [s \"abc\"] (?s.Substring ", 0)]
    public void ANilSafeChainShowsTheMethodAtItsEnd(string source, int active)
    {
        var help = Help(source)!;
        Assert.Equal(active, help.Active);
        Assert.DoesNotContain("this", help.Label);
    }

    [Fact]
    public void TheOverloadThatTakesWhatIsWrittenIsShown()
    {
        Assert.Equal("(Substring startIndex:Int32)", Help("(let [s \"abc\"] (s.Substring ")!.Label);
        Assert.Equal("(Substring startIndex:Int32 length:Int32)", Help("(let [s \"abc\"] (s.Substring 1 ")!.Label);
    }

    [Fact]
    public void AnInstanceMemberWrittenWithADotFirstSkipsTheObject()
    {
        Assert.Equal("(.Substring startIndex:Int32 length:Int32)", Help("(let [s \"abc\"] (.Substring s 1 ")!.Label);
        Assert.Equal(1, Help("(let [s \"abc\"] (.Substring s 1 ")!.Active);
    }

    [Fact]
    public void ACallInTheBracesOfATemplateIsHelpedToo() =>
        Assert.StartsWith("(Substring ", Help("(let [s \"abc\"] ($ \"{(s.Substring ")!.Label);

    [Fact]
    public void WhatIsNotAMethodHasNoHelp()
    {
        Assert.Null(Help("(System.Math.PI "));
        Assert.Null(Help("(System.Math.NoSuch "));
        Assert.Null(Help("(No.Such.Thing "));
    }

    [Theory]
    [InlineData("(?System.Math:Max ")]
    [InlineData("(System.Environment:CurrentDirectory.Replace ")]
    [InlineData("(?System.Environment:CurrentDirectory?.Replace ")]
    public void AColonFormWithAQuestionMarkOrAChainShowsItsMethod(string source) =>
        Assert.NotNull(Help(source));

    [Fact]
    public void AMethodThatNeedsArgumentsIsNotChainedFromSoItsNextPartHasNoHelp() =>
        Assert.Null(Help("(System.Math.CopySign.TryFormat "));

    [Fact]
    public void EnclosingGivesEveryCallAroundTheCursorInnermostFirst()
    {
        var source = "(defn f [x]\n  (when x (inc ";
        var calls = new SignatureHelper(new Evaluator()).Enclosing(source, source.Length);
        Assert.Equal(["inc", "when", "defn"], calls.Select(c => c.Name));
        Assert.Equal([source.IndexOf("(inc"), source.IndexOf("(when"), 0], calls.Select(c => c.Start));
        Assert.Equal(1, calls[1].Active);
    }

    [Fact]
    public void EnclosingGoesOnFromATemplateToTheCallsAroundIt()
    {
        var source = "(println ($ \"n {(inc ";
        var calls = new SignatureHelper(new Evaluator()).Enclosing(source, source.Length);
        Assert.Equal(["inc", "$", "println"], calls.Select(c => c.Name));
        Assert.Equal(source.IndexOf("(inc"), calls[0].Start);
    }

    [Fact]
    public void EnclosingIsEmptyOutsideACall() => Assert.Empty(new SignatureHelper(new Evaluator()).Enclosing("(inc 1) ", 8));

    [Theory]
    [InlineData("(defn greet [name] (str |", "body...")]
    [InlineData("(defn greet [name] |", "body...")]
    [InlineData("(defn greet [na|me] 1)", "[parameter...]")]
    [InlineData("(defn greet \"Hi.\" [name] (str |", "body...")]
    [InlineData("(defn greet \"Hi|", "[doc]")]
    [InlineData("(defn greet [name]\n  \"Hi| there.\"\n  (str name))", "[doc]")]
    [InlineData("(defn greet [name] \"Hi.\" (str |", "body...")]
    [InlineData("(defn greet [name] \"Hi|\")", "body...")]
    [InlineData("(defn greet \"Hi.\" [name] \"a|\" (str name))", "body...")]
    [InlineData("(fn [x] \"a|\")", "body...")]
    [InlineData("(lambda [x] \"a|\")", "body...")]
    [InlineData("(defmacro m [x] \"a|\")", "body...")]
    [InlineData("(fn [x] \"Says.|\" x)", "[doc]")]
    [InlineData("(defn greet \"Says.|\"", "[doc]")]
    [InlineData("(fn [x] (inc |", "body...")]
    [InlineData("(defmacro m [x] (list |", "body...")]
    [InlineData("($ [x 1] \"a|\")", "template")]
    [InlineData("($ [x 1] :culture |", "[:culture culture]")]
    [InlineData("(raise-error \"no\" :hint |", "[:hint text]")]
    public void AnOptionalPartThatIsNotWrittenIsPassedOver(string marked, string part)
    {
        var cursor = marked.IndexOf('|');
        var calls = new SignatureHelper(new Evaluator()).Enclosing(marked.Remove(cursor, 1), cursor);
        var call = calls.First(c => c.Name is "defn" or "fn" or "lambda" or "defmacro" or "$" or "raise-error");
        var (start, end) = call.Parameters[call.Active];
        Assert.Equal(part, call.Label[start..end]);
    }

    [Theory]
    [InlineData("(defn f [|", "[parameter... [&optional parameter...] [&key parameter...] [& rest]]", "parameter...")]
    [InlineData("(defn f [a &optional |", "[parameter... [&optional parameter...] [&key parameter...] [& rest]]", "[&optional parameter...]")]
    [InlineData("(fn [a &key |", "[parameter... [&optional parameter...] [&key parameter...] [& rest]]", "[&key parameter...]")]
    [InlineData("(defn f [& |", "[parameter... [&optional parameter...] [&key parameter...] [& rest]]", "[& rest]")]
    [InlineData("(defn greet [(name :type| String)]", "(name [:type type])", "[:type type]")]
    [InlineData("(defn greet [(na|me :type String)]", "(name [:type type])", "name")]
    [InlineData("(defn greet [(name :type St|", "(name [:type type])", "[:type type]")]
    [InlineData("(defn f [&optional (x 1|", "(name [default] [:type type])", "[default]")]
    [InlineData("(defn f [&key (port 80 \"the |", "(name [default] [\"description\"] [:type type])", "[\"description\"]")]
    public void AParameterListShowsHowAParameterIsWritten(string source, string label, string current)
    {
        var help = Help(source)!;
        Assert.Equal(label, help.Label);
        var (start, end) = help.Parameters[help.Active];
        Assert.Equal(current, help.Label[start..end]);
        Assert.NotNull(help.Hint);
    }

    [Fact]
    public void TheDefinitionStaysAroundTheLineForItsParameters()
    {
        using var evaluator = new Evaluator();
        var lines = new SignatureHelper(evaluator).Enclosing("(defn f [(x ", 12);
        Assert.StartsWith("(name", lines[0].Label);
        Assert.StartsWith("(defn name", lines[1].Label);
    }
}
