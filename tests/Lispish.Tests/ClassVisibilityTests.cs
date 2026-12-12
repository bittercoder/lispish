using static Lispish.Tests.Interop;

namespace Lispish.Tests;

// base and raise-event follow C#: only a class's own methods can use them.
public class ClassVisibilityTests
{
    private const string Items = """
        (defclass Items
          (:extends System.Collections.ObjectModel.Collection<int>
            (InsertItem (this index item) (base .InsertItem this index item))))
        (define items (new Items))
        """;

    private const string Person = """
        (defclass Person
          (:implements System.ComponentModel.INotifyPropertyChanged (event PropertyChanged))
          (method Touch (this) void
            (raise-event this PropertyChanged this (new System.ComponentModel.PropertyChangedEventArgs "Name"))))
        (define p (new Person))
        """;

    // The start of the message, as a class's name has a number if the name was used before.
    private static void Refused(string message, string source) =>
        Assert.StartsWith(message, Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Fact]
    public void BaseCannotBeUsedOutsideAClass() =>
        Fails("base can only be used in the methods of a class", Items + "(base .InsertItem items 0 1)");

    [Fact]
    public void AnotherClassCannotCallBase() =>
        Refused("base can only be used on an object of LispishDefined.Thief", Items + """
            (defclass Thief (method Steal (this other) void (base .InsertItem other 0 1)))
            (.Steal (new Thief) items)
            """.Replace("(this other)", "(this (other object))"));

    [Fact]
    public void BaseMethodsAreNotPublicMembers() =>
        Assert.Equal("0", Eval(Items + """
            (define (size items) (if (empty? items) 0 (+ 1 (size (rest items)))))
            (size (filter (lambda (m) (.StartsWith (.Name m) "__")) (map (lambda (m) m) (.GetMethods (.GetType items)))))
            """));

    [Fact]
    public void RaiseEventCannotBeUsedOutsideAClass() =>
        Fails("raise-event can only be used in the methods of a class", Person + "(raise-event p PropertyChanged p nil)");

    [Fact]
    public void AnotherClassCannotRaiseTheEvent() =>
        Refused("raise-event can only be used on an object of LispishDefined.Thief", Person + """
            (defclass Thief (method Fake (this (other object)) void (raise-event other PropertyChanged other nil)))
            (.Fake (new Thief) p)
            """);

    [Fact]
    public void ALambdaInAMethodCanUseThem() =>
        Assert.Equal("\"x\"", Eval("""
            (defclass Holder
              (method ToString (this) string
                (define (old) (base .ToString this))
                (old)
                "x"))
            (.ToString (new Holder))
            """));

    [Fact]
    public void BaseIsThatOfTheClassTheMethodIsIn() =>
        Assert.Equal("\"b(a)\"", Eval("""
            (defclass A (method ToString (this) string "a"))
            (defclass B (:extends A (ToString (this) (System.String:Concat "b(" (base .ToString this) ")"))))
            (defclass C (:extends B))
            (.ToString (new C))
            """));

    [Fact]
    public void ReifyCanCallItsBase() =>
        Assert.Equal("\"<boom>\"", Eval("""
            (.Message (cast System.Exception
              (reify (:extends System.Exception
                       (:args "boom")
                       (property Message (get (this) (System.String:Concat "<" (base .Message this) ">")))))))
            """));
}
