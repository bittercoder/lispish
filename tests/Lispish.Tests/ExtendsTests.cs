using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class ExtendsTests
{
    [Fact]
    public void AbstractMembersAreImplemented() =>
        Assert.Equal("(\"ab\" \"ab\")", Eval("""
            (defclass Letters
              (:extends System.IO.TextWriter
                (property Encoding (get [this] System.Text.Encoding:UTF8))
                (Write [this (value char)] (set! (.Text this) (System.String:Concat (.Text this) (.ToString value)))))
              (property Text string)
              (method ToString [this] string (.Text this)))
            (def w (new Letters))
            (set! (.Text w) "")
            (.Write (cast System.IO.TextWriter w) "ab")
            (list (.Text w) (.ToString (cast System.Object w)))
            """));

    [Fact]
    public void BaseMethodsCanBeCalled() =>
        // The .NET name of the class depends on what else has been defined, so it is not written here.
        Assert.Equal("true", Eval("""
            (defclass Plain
              (method ToString [this] string (System.String:Concat "> " (base .ToString this))))
            (= (.ToString (new Plain)) (System.String:Concat "> " (.FullName (.GetType (new Plain)))))
            """));

    [Fact]
    public void ConstructorsPassArgumentsToTheBase() =>
        Assert.Equal("(\"no disk!\" 7)", Eval("""
            (defclass Trouble
              (:extends System.Exception)
              (property Code int)
              (constructor [this (what string) (code int)]
                (:base (System.String:Concat what "!"))
                (set! (.Code this) code)))
            (def t (new Trouble "no disk" 7))
            (list (.Message t) (.Code t))
            """));

    [Fact]
    public void TheBaseConstructorsArePassedOn() =>
        Assert.Equal("10", Eval("""
            (defclass Buffer (:extends System.IO.MemoryStream))
            (.Capacity (new Buffer 10))
            """));

    [Fact]
    public void PropertiesAreOverriddenAndCallTheirBase() =>
        Assert.Equal("\"<boom>\"", Eval("""
            (defclass Wrapped
              (:extends System.Exception
                (property Message (get [this] (System.String:Concat "<" (base .Message this) ">"))))
              (constructor [this] (:base "boom")))
            (.Message (cast System.Exception (new Wrapped)))
            """));

    [Fact]
    public void ProtectedMethodsAreOverriddenForDotNetToCall() =>
        Assert.Equal("2", Eval("""
            (defclass Items
              (:extends System.Collections.ObjectModel.Collection<int>
                (InsertItem [this index item] (base .InsertItem this index (* item 2)))))
            (def items (new Items))
            (.Add items 1)
            (.Item items 0)
            """));

    [Fact]
    public void AClassThatOverridesNothingHasNoBaseMethods() =>
        Assert.Equal("0", Eval("""
            (defclass Bare (property A int))
            (defn count [items] (if (empty? items) 0 (+ 1 (count (rest items)))))
            (count (filter (fn [m] (.StartsWith (.Name m) "__")) (map (fn [m] m) (.GetMethods (.GetType (new Bare))))))
            """));

    [Theory]
    [InlineData("(defclass A (:extends System.String))", "defclass: System.String is sealed, so it cannot be extended")]
    [InlineData("(defclass A (:extends System.IDisposable))",
        "defclass: System.IDisposable is an interface, so it cannot be extended")]
    [InlineData("(defclass A (:extends System.Exception) (:extends System.Exception))",
        "defclass: a class extends one class")]
    [InlineData("(defclass A (:extends System.Exception) (constructor [this] (:base 1 2 3 4 5)))",
        "defclass: System.Exception has no constructor that takes these")]
    public void Mistakes(string source, string message) => Fails(message, source);
}
