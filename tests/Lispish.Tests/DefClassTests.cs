using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DefClassTests
{
    [Fact]
    public void PropertiesAreReadAndSet() =>
        Assert.Equal("(\"Bo\" 3)", Eval("""
            (defclass Person (property Name string) (property Age int))
            (define p (new Person))
            (set! (.Name p) "Bo")
            (set! (.Age p) 3)
            (list (.Name p) (.Age p))
            """));

    [Fact]
    public void ConstructorTakesEveryProperty() =>
        Assert.Equal("7", Eval("""
            (defclass Point (property X int) (property Y int))
            (define p (new Point 3 4))
            (+ (.X p) (.Y p))
            """));

    [Theory]
    [InlineData("(defclass Calc (static Add ((a int) (b int)) int (+ a b))) (Calc:Add 2 3)", "5")]
    [InlineData("(defclass Greeter (static Hi ((name string)) string (System.String:Concat \"Hi \" name))) (Greeter:Hi \"Al\")", "\"Hi Al\"")]
    [InlineData("(defclass Twice (static Run ((f object)) object (f 4))) (Twice:Run (lambda (x) (* x 2)))", "8")]
    [InlineData("(defclass Flag (static Is ((n int)) bool (> n 1))) (list (Flag:Is 0) (Flag:Is 2))", "(false true)")]
    [InlineData("(defclass Nothing (static Run () void 1)) (Nothing:Run)", "nil")]
    public void StaticMethodsRunLispishCode(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Fact]
    public void StaticMethodsCanReturnTasks() =>
        Assert.Equal("5", Eval("""
            (defclass Later (static Run () System.Threading.Tasks.Task<System.Int32> 5))
            (.Result (Later:Run))
            """));

    [Fact]
    public void ClassesCanUseEarlierOnes() =>
        Assert.Equal("2", Eval("""
            (defclass Box (property Size int))
            (defclass Holder (property Inner Box))
            (define h (new Holder))
            (set! (.Inner h) (new Box 2))
            (.Size (.Inner h))
            """));

    [Fact]
    public void ADefinitionCanBeReplaced() =>
        Assert.Equal("2", Eval("""
            (defclass Version (static N () int 1))
            (defclass Version (static N () int 2))
            (Version:N)
            """));

    private const string Reflect = "(define (attributes x) (.GetCustomAttributes x false)) ";

    [Fact]
    public void ClassAttributes() =>
        Assert.Equal("\"old\"", Eval(Reflect + """
            (defclass Legacy (:attributes (Obsolete "old")) (property A int))
            (.Message (cast System.ObsoleteAttribute (first (attributes (.GetType (new Legacy))))))
            """));

    [Fact]
    public void AttributesTakeNamedValues() =>
        Assert.Equal("true", Eval(Reflect + """
            (defclass Marker (:attributes (AttributeUsage System.AttributeTargets:Class :AllowMultiple true)) (property A int))
            (.AllowMultiple (cast System.AttributeUsageAttribute (first (attributes (.GetType (new Marker))))))
            """));

    [Fact]
    public void AttributesCanTakeParams() =>
        Assert.Equal("(\"a\" \"b\")", Eval(Reflect + """
            (defclass Many
              (static Run () int
                (:attributes (System.Diagnostics.CodeAnalysis.MemberNotNull "a" "b"))
                1))
            (list-of (.Members (cast System.Diagnostics.CodeAnalysis.MemberNotNullAttribute
                                      (first (attributes (.GetMethod (.GetType (new Many)) "Run"))))))
            """.Replace("list-of", "map (lambda (x) x)")));

    [Fact]
    public void AttributesCanBeWrittenInFull() =>
        Assert.Equal("\"old\"", Eval(Reflect + """
            (defclass Legacy (:attributes (System.ObsoleteAttribute "old")) (property A int))
            (.Message (cast System.ObsoleteAttribute (first (attributes (.GetType (new Legacy))))))
            """));

    [Fact]
    public void PropertyAndMethodAttributes() =>
        Assert.Equal("(\"m\" \"p\" \"x\")", Eval(Reflect + """
            (defclass Tagged
              (property Name string (:attributes (System.ComponentModel.Description "p")))
              (static Run ((x int (:attributes (System.ComponentModel.Description "x")))) int
                (:attributes (System.ComponentModel.Description "m"))
                x))
            (define type (.GetType (new Tagged)))
            (define (described member) (.Description (cast System.ComponentModel.DescriptionAttribute (first (attributes member)))))
            (list (described (.GetMethod type "Run"))
                  (described (.GetProperty type "Name"))
                  (described (first (.GetParameters (.GetMethod type "Run")))))
            """));

    [Theory]
    [InlineData("(defclass A (property B Nonsense))", "defclass: unknown type Nonsense")]
    [InlineData("(defclass A (property B int) (property B int))", "defclass: duplicate member: B")]
    [InlineData("(defclass A (:attributes (NoSuchThing)))", "defclass: unknown attribute NoSuchThing")]
    [InlineData("(defclass 5 (property B int))", "defclass expects (defclass Name option... member...)")]
    [InlineData("(defclass A (wat B))", "defclass: unknown member (wat B)")]
    public void Mistakes(string source, string message) => Fails(message, source);
}
