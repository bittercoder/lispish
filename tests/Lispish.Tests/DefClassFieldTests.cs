using static Lispish.Tests.Interop;

namespace Lispish.Tests;

// (field Name Type [:static]) declares a public .NET field, which is read and set as a property is.
public class DefClassFieldTests
{
    [Fact]
    public void AFieldIsReadAndSet() =>
        Assert.Equal("(\"Bo\" 3 0)", Eval("""
            (defclass Person (field Name string) (field Age int) (field Visits int))
            (define p (new Person))
            (set! (.Name p) "Bo")
            (set! (.Age p) 3)
            (list (.Name p) (.Age p) (.Visits p))
            """));

    [Fact]
    public void ItIsAPublicFieldAndNotAProperty() =>
        Assert.Equal("(true true false)", Eval("""
            (defclass Person (field Name string))
            (define t (typeof Person))
            (list (.IsPublic (.GetField t "Name"))
                  (= (.FieldType (.GetField t "Name")) (typeof System.String))
                  (not (nil? (.GetProperty t "Name"))))
            """));

    [Fact]
    public void ADotReadsAndSetsIt() =>
        Assert.Equal("(\"Bo\" 4)", Eval("""
            (defclass Person (field Name string) (field Age int))
            (define p (new Person))
            (set! p.Name "Bo")
            (set! p.Age 4)
            (list p.Name p.Age)
            """));

    [Fact]
    public void AStaticFieldBelongsToTheClass() =>
        Assert.Equal("(3 4)", Eval("""
            (defclass Config (field Level int :static))
            (set! Config:Level 3)
            (define first Config:Level)
            (set! Config.Level 4)
            (list first Config.Level)
            """));

    [Fact]
    public void AFieldCanHaveTheTypeOfItsOwnClassAndBeChained() =>
        Assert.Equal("(7 nil)", Eval("""
            (defclass Node (field Next Node) (field Value int))
            (define n (new Node))
            (list (do (set! n.Next (new Node))
                      (set! n.Next.Value 7)
                      n.Next.Value)
                  n.Next.Next)
            """));

    [Fact]
    public void ANilSafeChainPassesThroughANilField() =>
        Assert.Equal("nil", Eval("""
            (defclass Node (field Next Node) (field Value int))
            (define n (new Node))
            n.Next?.Value
            """));

    [Fact]
    public void AConstructorCanSetFieldsAndMethodsCanUseThem() =>
        Assert.Equal("(\"Al\" \"Hi Al\")", Eval("""
            (defclass Person
              (field Name string)
              (constructor (this (n string)) (set! (.Name this) n))
              (method Greet (this) string (System.String:Concat "Hi " (.Name this))))
            (define p (new Person "Al"))
            (list p.Name (.Greet p))
            """));

    [Fact]
    public void AFieldIsInheritedByAClassThatExtendsIt() =>
        Assert.Equal("5", Eval("""
            (defclass Base (field Size int))
            (defclass Derived (:extends Base) (property Label string))
            (define d (new Derived))
            (set! d.Size 5)
            d.Size
            """));

    [Fact]
    public void AFieldIsListedByReflect() =>
        Assert.Contains("instance field Name System.String", Eval("""
            (defclass Person (field Name string))
            (reflect Person :instance :match "Name")
            """));

    [Theory]
    [InlineData("(defclass A (field X int) (property X int))", "duplicate member: X")]
    [InlineData("(defclass A (field X int) (field X string))", "duplicate member: X")]
    [InlineData("(defclass A (field X))", "defclass: a field is (field Name Type) or (field Name Type :static), got (field X)")]
    [InlineData("(defclass A (field X int :bogus))", "defclass: a field is (field Name Type) or (field Name Type :static), got (field X int :bogus)")]
    [InlineData("(definterface I (field X int))", "definterface: an interface cannot have a field")]
    [InlineData("(define o (reify (:extends System.Object) (field X int)))", "reify: an object cannot declare a field; use defclass")]
    public void AFieldThatIsNotWrittenWellSaysHow(string source, string message)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.Contains(message, error.Detail);
    }

    [Fact]
    public void ANameThatIsNotAnIdentifierIsRefused() =>
        Assert.Throws<EvalException>(() => Eval("(defclass A (field 1x int))"));

    [Fact]
    public void TheDocumentedExampleGivesWhatItSays() =>
        Assert.Equal("(1 2 nil 2)", Eval("""
            (defclass Node
              (field Value int)
              (field Next Node)
              (field Count int :static))

            (define head (new Node))
            (set! head.Value 1)
            (set! head.Next (new Node))
            (set! head.Next.Value 2)
            (set! Node:Count 2)
            (list head.Value head.Next.Value head.Next?.Next?.Value Node.Count)
            """));
}
