using Lispish;

namespace Lispish.Tests;

public class DotNetImportTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    private const string Day = "(import System.DayOfWeek :as Day) ";
    private const string List = "(import System.Collections.Generic.List<> :as List) ";

    [Theory]
    [InlineData("(import System.DayOfWeek :as Day)", "Day")]
    [InlineData("(import System.Linq)", "System.Linq")]
    [InlineData("(import System.Collections) 1", "1")]
    [InlineData(Day + "Day:Friday", "#<System.DayOfWeek>")]
    [InlineData(Day + "(System.Enum:TryParse<Day> \"Friday\")", "(true #<System.DayOfWeek>)")]
    [InlineData("(import System.Text.StringBuilder :as Builder) (.ToString (new Builder \"a\"))", "\"a\"")]
    [InlineData(List + "(new List<System.Int32>)", "#<System.Collections.Generic.List<System.Int32>>")]
    [InlineData(List + Day + "(new List<List<Day>>)",
        "#<System.Collections.Generic.List<System.Collections.Generic.List<System.DayOfWeek>>>")]
    [InlineData(Day + "(import Day :as D) D:Friday", "#<System.DayOfWeek>")]
    [InlineData("(import System.Console :as C) (set! C:Title \"x\") 1", "1")]
    [InlineData("(import System.Math :as M) (M:Max 1 2)", "2")]
    [InlineData("(import System.Math :as M) (first (reflect M :match \"Tau\"))", "#<field Tau System.Double>")]
    [InlineData("(define (f) (import System.Math :as M) (M:Abs -1)) (f)", "1")]
    [InlineData(Day + "(names :type-alias)", "(#<type-alias Day> #<type-alias FlowFailed> #<type-alias FlowInvalid> #<type-alias NoMatchingClause>)")]
    public void Imports(string source, string expected)
    {
        if (source.Contains("Title") && !OperatingSystem.IsWindows()) return; // only Windows lets a title be set
        Assert.Equal(expected, Eval(source));
    }

    [Theory]
    [InlineData("import expects (import Type :as Name), (import Namespace) or (import (Namespace Type...))", "(import System.Math)")]
    [InlineData("Unknown .NET namespace: No.Such", "(import No.Such)")]
    [InlineData("import expects (import Type :as Name), (import Namespace) or (import (Namespace Type...))", "(import System.Math :as a.b)")]
    [InlineData("Unknown .NET type: No.Such", "(import No.Such :as N)")]
    [InlineData("Unknown .NET type: M", "(define (f) (import System.Math :as M) 1) (f) M:PI")]
    public void Errors(string message, string source) => Fails(message, source);

    [Fact]
    public void MembersOfAnAliasAreCompleted()
    {
        using var evaluator = new Evaluator();
        evaluator.Eval(Parser.ParseAll("(import System.Math :as M)")[0]);
        Assert.Equal(["Sqrt"], new Completer(evaluator).Complete("(M:Sq", 5).Items);
    }
}

public class DotNetMethodAliasTests
{
    private static string Eval(string source)
    {
        using var evaluator = new Evaluator();
        SExprBase result = NilValue.Instance;
        foreach (var expression in Parser.ParseAll(source)) result = evaluator.Eval(expression);
        return result.ToSyntax();
    }

    private static void Fails(string message, string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Equal(message, error.Detail);
        Assert.True(error.Position.IsKnown);
    }

    private const string Parse = "(define EnumParse System.Enum:TryParse) ";

    [Theory]
    [InlineData(Parse + "(EnumParse<System.DayOfWeek> \"Friday\")", "(true #<System.DayOfWeek>)")]
    [InlineData(Parse + "(import System.DayOfWeek :as Day) (EnumParse<Day> \"Friday\")",
        "(true #<System.DayOfWeek>)")]
    [InlineData(Parse + "EnumParse<System.DayOfWeek>", "#<builtin System.Enum:TryParse<System.DayOfWeek>>")]
    [InlineData("(define name Lispish.Tests.GenericFixture:Name) (name<System.Int32> 1)", "\"Int32\"")]
    [InlineData("(define make .Make) (make<System.Int32> (new Lispish.Tests.GenericFixture))", "0")]
    [InlineData("(define (f g) (g<System.Int32>)) (.Length (f System.Array:Empty))", "0")] // a parameter
    [InlineData("(define x<y> 1) x<y>", "1")] // a definition of the whole name comes first
    public void TypeArgumentsCanBeGivenToAnAlias(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("abs takes no type arguments", "(define abs System.Math:Abs) abs<System.Int32>")]
    [InlineData("x takes no type arguments", "(define x 1) x<System.Int32>")]
    [InlineData("Unbound symbol: nothing<System.Int32>", "nothing<System.Int32>")]
    [InlineData("Unknown .NET type: No.Such", Parse + "EnumParse<No.Such>")]
    public void Errors(string message, string source) => Fails(message, source);
}

// A type alias in a macro's template means what it does in the macro's module, wherever the macro is used.
public sealed class DotNetTemplateAliasTests : IDisposable
{
    private readonly ScriptFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("(import System.Text.StringBuilder :as SB)", "`(first (reflect SB :instance :match \"Capacity\"))")]
    [InlineData("(import System.Text.StringBuilder :as SB)", "`(do (import SB :as Builder) (new Builder \"a\"))")]
    public void AnAliasOfTheModuleIsUsed(string import, string body)
    {
        _folder.Write("m.lsp", $"(module m (export f))\n{import}\n(defmacro f () {body})");
        _folder.Write("main.lsp", "(require \"m.lsp\" :as m)\n(m/f)");

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal("", errors);
        Assert.Equal(0, code);
    }
}

// A name that a macro's expansion defines where it is used is found there, when the macro's scope has no such alias.
public sealed class DotNetExpansionAliasTests : IDisposable
{
    private const string Import = "(import System.Text.StringBuilder :as SB)";
    private const string Class = "(defclass ,'Thing (property A string))";
    private readonly ScriptFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData(Import, "(reflect SB :instance :match \"Capacity\")")]
    [InlineData(Import, "(import SB :as Other)")]
    [InlineData(Class, "(reflect Thing :instance)")]
    [InlineData(Class, "(import Thing :as Other)")]
    public void TheCallingScopeIsRead(string defines, string uses)
    {
        var macro = $"(defmacro m () `(do {defines} {uses}))";
        _folder.Write("lib.lsp", $"(module lib (export m))\n{macro}");
        _folder.Write("here.lsp", $"{macro}\n(define (f) (m))\n(f)");
        _folder.Write("there.lsp", "(require \"lib.lsp\" :as l)\n(define (f) (l/m))\n(f)");

        foreach (var file in new[] { "here.lsp", "there.lsp" })
        {
            var (code, _, errors) = _folder.Run(file);

            Assert.Equal("", errors);
            Assert.Equal(0, code);
        }
    }

    private const string Lower = "(import System.Text.StringBuilder :as builder)";

    [Theory]
    [InlineData(Import, "(.ToString (new SB \"a\"))")]
    [InlineData(Import, "(cast SB (new System.Text.StringBuilder))")]
    [InlineData(Import, "(as SB 1)")]
    [InlineData(Import, "(typeof SB)")]
    [InlineData(Import, "(System.String:Concat (cast SB (new SB \"z\")) \"!\")")]
    [InlineData(Lower, "(new builder)")]
    [InlineData(Class, "(.A (new Thing \"a\"))")]
    [InlineData(Class, "(.A (cast Thing (new ,'Thing \"a\")))")]
    [InlineData(Class, "(as Thing 1)")]
    [InlineData(Class, "(typeof Thing)")]
    [InlineData(Class, "(System.Object:ReferenceEquals (cast Thing nil) nil)")]
    public void ATypeTheExpansionDefinesCanBeMade(string defines, string uses)
    {
        var sync = $"(defmacro m () `(do {defines} {uses}))";
        // Awaiting first, so that what follows is run by the async evaluator, the argument of a member among it.
        var waits = $"(defmacro m () `(do {defines} (await (System.Threading.Tasks.Task:FromResult 0)) {uses}))";
        _folder.Write("lib.lsp", $"(module lib (export m))\n{sync}");
        _folder.Write("here.lsp", $"{sync}\n(define (f) (m))\n(f)");
        _folder.Write("there.lsp", "(require \"lib.lsp\" :as l)\n(define (f) (l/m))\n(f)");
        _folder.Write("async.lsp", $"{waits}\n(define-async (f) (m))\n(.Result (f))");

        foreach (var file in new[] { "here.lsp", "there.lsp", "async.lsp" })
        {
            var (code, _, errors) = _folder.Run(file);

            Assert.Equal("", errors);
            Assert.Equal(0, code);
        }
    }

    [Theory]
    // A name the template writes that is a type's own where the macro is written is not for the caller's alias to take.
    [InlineData("(define (f) (import System.Math :as string) (l/m))\n(f)")]
    [InlineData("(define (f) (import System.Math :as string) (define x (l/m)) x)\n(f)")]
    public void ATypesOwnNameInATemplateStaysThatType(string uses)
    {
        _folder.Write("lib.lsp", "(module lib (export m))\n(defmacro m () `(string:Concat \"a\" \"b\"))");
        _folder.Write("main.lsp", $"(require \"lib.lsp\" :as l)\n{uses}");

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal("", errors);
        Assert.Equal(0, code);
    }

    [Fact]
    public void AnAttributeATemplateWritesIsFoundWithTheImportsWhereItIsWritten()
    {
        _folder.Write("lib.lsp", "(module lib (export m))\n(import System.ComponentModel)\n"
            + "(defmacro m () `(defclass ,'Thing (:attributes (Description \"x\"))))");
        _folder.Write("main.lsp", "(require \"lib.lsp\" :as l)\n(l/m)");

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal("", errors);
        Assert.Equal(0, code);
    }

    [Fact]
    public void ACastThatAwaitsItsValueIsReadTheSameWayAsAnArgument()
    {
        _folder.Write("main.lsp",
            $"(defmacro m () `(do {Import} (System.String:Concat (cast SB (await (System.Threading.Tasks.Task:FromResult "
            + "(new SB \"w\")))) \"!\")))\n(define-async (f) (m))\n(.Result (f))");

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal("", errors);
        Assert.Equal(0, code);
    }

    // A column expression is made into a function, which looks the name up as any code does.
    [Theory]
    [InlineData(Import, "(.Length (new SB \"c\"))")]
    [InlineData(Class, "(.A (new Thing \"c\"))")]
    public void AColumnExpressionFindsATypeTheExpansionDefines(string defines, string column)
    {
        _folder.Write("main.lsp", $"(require lispish.frames :as f)\n"
            + $"(defmacro m () `(do {defines} (f/column (f/with (f/columns :n (list 1)) :x {column}) :x)))\n"
            + "(define (g) (m))\n(g)");

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal("", errors);
        Assert.Equal(0, code);
    }

    [Theory]
    [InlineData("(new Nope)")]
    [InlineData("(cast Nope 1)")]
    [InlineData("(as Nope 1)")]
    [InlineData("(typeof Nope)")]
    public void ANameThatIsNoTypeInEitherScopeIsStillUnknown(string uses)
    {
        _folder.Write("main.lsp", $"(defmacro m () `(do {Import} {uses}))\n(define (f) (m))\n(f)");

        var (_, _, errors) = _folder.Run("main.lsp");

        Assert.Contains("Unknown .NET type", errors);
        Assert.Contains("Nope", errors);
    }

    [Fact]
    public void TheAliasWhereTheTemplateIsWrittenComesFirst()
    {
        _folder.Write("lib.lsp", "(module lib (export m))\n(import System.Text.StringBuilder :as Made)\n"
            + "(defmacro m () `(do (import System.Version :as Made) (.Name (typeof Made))))");
        _folder.Write("main.lsp", "(require \"lib.lsp\" :as l)\n(define (f) (l/m))\n"
            + "(if (not= (f) \"StringBuilder\") (raise-error (f)))");

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal("", errors);
        Assert.Equal(0, code);
    }

    private const string Maths = "(import System.Math :as M)";
    private const string Fails = "(import System.FormatException :as F)";
    private const string Days = "(import System.DayOfWeek :as D)";
    private const string Disposes = "(import System.IDisposable :as D)";
    private const string Number = "(import System.Int32 :as N)";

    // Every other place that a type's name is written looks for it as new does.
    [Theory]
    [InlineData(Maths, "M:PI")]
    [InlineData(Maths, "(M:Abs -1)")]
    [InlineData(Maths, "M.PI")]
    [InlineData(Maths, "(M.Abs -1)")]
    [InlineData(Maths, "M:PI.ToString")]
    [InlineData(Maths, "(M.PI.ToString)")]
    [InlineData("(import System.Globalization.CultureInfo :as C)", "(set! C:CurrentCulture C:CurrentCulture)")]
    [InlineData("(import System.Console :as C)",
        "(let (h# (lambda (s# e#) 1)) (add! C:CancelKeyPress h#) (remove! C.CancelKeyPress h#))")]
    [InlineData(Fails, "(try (System.Int32:Parse \"x\") (catch F e# 1))")]
    [InlineData(Fails, "(try (System.Int32:Parse \"x\") (catch (or F System.ArgumentException) e# 1))")]
    [InlineData(Fails, "(try (System.Int32:Parse \"x\") (catch (F :HResult -2146233033) e# 1))")]
    [InlineData(Days, "(mutable-set D)")]
    [InlineData(Days, "(mutable-set D D:Monday)")]
    [InlineData(Days, "(mutable-dict (D int))")]
    [InlineData(Disposes, "(defclass C# (:implements D (method Dispose (this) System.Void nil)))")]
    [InlineData(Disposes, "(reify (:implements D (Dispose (this) nil)))")]
    [InlineData(Disposes, "(definterface I# (:extends D))")]
    [InlineData(Number, "(definterface I# (Go (this) N))")]
    [InlineData(Number, "(defclass C# (field x N))")]
    [InlineData("(import System.Exception :as X)", "(defexception boom# :base X ((n X)))")]
    [InlineData("(import System.ObsoleteAttribute :as Old)", "(defclass C# (:attributes (Old \"o\")))")]
    [InlineData(Number, "(System.Linq.Enumerable:Empty<N>)")]
    [InlineData(Number, "(.OfType<N> (list 1 2))")]
    [InlineData(Number, "(define e# System.Linq.Enumerable:Empty<N>) (e#)")]
    [InlineData("(import System.Linq)", "(.First (System.Linq.Enumerable:Range 0 3))")]
    [InlineData("(definterface ,'IG (Get (this) int))", "(defclass C# (:implements IG (method Get (this) int 1)))")]
    [InlineData("(defrecord ,'rec (a))", "(defgeneric ,'g (,'x)) (defmethod ,'g ((,'x rec)) 1) (,'g (,'rec 1))")]
    [InlineData("(defrecord ,'rec (a))", "(match (,'rec 1) (rec a#) a#)")]
    public void EveryPlaceThatNamesATypeFindsOneTheExpansionDefines(string defines, string uses) =>
        ATypeTheExpansionDefinesCanBeMade(defines, uses);

#if NET11_0_OR_GREATER
    [Fact]
    public void AUnionFindsACaseTypeTheExpansionDefines() =>
        ATypeTheExpansionDefinesCanBeMade(Number, "(defunion U# N System.String)");
#endif

    // The name is the one where the template is written, which the code that uses the macro does not know.
    [Theory]
    [InlineData("M:PI")]
    [InlineData("M.PI")]
    [InlineData("(M.Abs -1)")]
    [InlineData("M.PI.GetType")]
    [InlineData("(M:PI.ToString)")]
    [InlineData("(try (System.Int32:Parse \"x\") (catch F e# 1))")]
    [InlineData("(mutable-set D)")]
    [InlineData("(defclass C# (:implements I (method Dispose (this) System.Void nil)))")]
    [InlineData("(System.Linq.Enumerable:Empty<N>)")]
    [InlineData("(.OfType<N> (list 1 2))")]
    public void ATemplatesNameIsReadWhereTheTemplateIsWritten(string uses)
    {
        _folder.Write("lib.lsp", "(module lib (export m))\n"
            + $"{Maths}\n{Fails}\n{Days}\n{Number}\n(import System.IDisposable :as I)\n"
            + $"(defmacro m () `{uses})");
        _folder.Write("main.lsp", "(require \"lib.lsp\" :as l)\n(define (f) (l/m))\n(f)");

        var (code, _, errors) = _folder.Run("main.lsp");

        Assert.Equal("", errors);
        Assert.Equal(0, code);
    }
}
