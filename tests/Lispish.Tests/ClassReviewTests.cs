using static Lispish.Tests.Interop;

namespace Lispish.Tests;

// Faults found in review of defclass, definterface and reify.
public class ClassReviewTests
{
    [Fact]
    public void ARedefinedClassMentionsItself()
    {
        const string id = """
            (defclass Id
              (property N int)
              (:implements System.IEquatable<Id> (Equals (this other) (equals (.N this) (.N other)))))
            """;
        Assert.Equal("true", Eval(id + id + "(.Equals (cast System.IEquatable<Id> (new Id 1)) (new Id 1))"));
    }

    [Fact]
    public void ReifyRunsTheBodiesOfItsOwnForm() =>
        Assert.Equal("(1 2)", Eval("""
            (define (helper) 1)
            (defmacro one () `(reify (method Get (this) int (helper))))
            (define a (one))
            (define two
              (let (helper (lambda () 2))
                (defmacro make () `(reify (method Get (this) int (helper))))
                (make)))
            (list (.Get a) (.Get two))
            """));

    [Fact]
    public void OutParametersOfTheClassItself() =>
        Assert.Equal("(true 7)", Eval("""
            (defclass Node
              (property N int)
              (:implements System.Collections.Generic.IReadOnlyDictionary<string,Node>
                (TryGetValue (this key) (list true this))
                (ContainsKey (this key) true)
                (property Item (get (this key) this))
                (property Keys (get (this) nil))
                (property Values (get (this) nil))
                (property Count (get (this) 0))
                (GetEnumerator (this) nil)))
            (define found (.TryGetValue (cast System.Collections.Generic.IReadOnlyDictionary<System.String,Node> (new Node 7)) "a"))
            (list (first found) (.N (first (rest found))))
            """));

    [Fact]
    public void AGenericBaseOfTheClassItself() =>
        Assert.Equal("(1 1)", Eval("""
            (defclass Node
              (:extends System.Collections.ObjectModel.Collection<Node>
                (InsertItem (this index item) (base .InsertItem this index item))))
            (define n (new Node))
            (.Add n (new Node))
            (list (.Count n) (.Count (new Node (cast System.Collections.Generic.IList<Node> (new System.Collections.Generic.List<Node> n)))))
            """));

    [Theory]
    [InlineData("(defclass A (property Item int (get (this i) i)))")]
    [InlineData("(definterface I (property Item int (get (this i))))")]
    public void AnIndexNeedsAType(string source) =>
        Assert.Contains("a parameter is (name Type)", Assert.Throws<EvalException>(() => Eval(source)).Message);

    [Fact]
    public void AValueTaskWaitsForTheTaskItIsGiven() =>
        Assert.Equal("(false false)", Eval("""
            (define source (new System.Threading.Tasks.TaskCompletionSource<System.Int32>))
            (definterface ILater
              (Done (this) System.Threading.Tasks.ValueTask)
              (Get (this) System.Threading.Tasks.ValueTask<int>))
            (defclass Later (:implements ILater (Done (this) (.Task source)) (Get (this) (.Task source))))
            (list (.IsCompleted (.Done (new Later))) (.IsCompleted (.Get (new Later))))
            """));

    [Fact]
    public void ABaseConstructorTakesASubtype() =>
        Assert.Equal("(\"m\" \"gone\")", Eval("""
            (defclass Trouble
              (:extends System.Exception)
              (constructor (this (what string) (why System.IO.IOException)) (:base what why)))
            (define t (new Trouble "m" (new System.IO.IOException "gone")))
            (list (.Message t) (.Message (.InnerException t)))
            """));

    [Fact]
    public void ALiteralChoosesABaseConstructor() =>
        Assert.Equal("\"size\"", Eval("""
            (defclass Trouble (:extends System.ArgumentException) (constructor (this) (:base "bad" "size")))
            (.ParamName (new Trouble))
            """));

    [Fact]
    public void ANonVirtualBaseMemberImplementsAnInterface() =>
        Assert.Equal("true", Eval("""
            (definterface IHasCode (property HResult int get))
            (defclass E (:extends System.Exception) (:implements IHasCode))
            (define e (new E))
            (equals (.HResult e) (.HResult (cast IHasCode e)))
            """));

    [Fact]
    public void AnIndexerIsTheDefaultMember() =>
        Assert.Equal("(1 1)", Eval("""
            (definterface IDoubles (property Item int (get (this (i int)))))
            (defclass Table (property Item int (get (this (i int)) i)))
            (define (members t) (.Length (.GetDefaultMembers t)))
            (list (members (first (.GetInterfaces (.GetType (reify (:implements IDoubles (property Item (get (this i) i))))))))
                  (members (.GetType (new Table))))
            """));

    [Fact]
    public void ObjectMethodsCanBeCalledOnBase() =>
        Assert.Equal("true", Eval("""
            (defclass Same (method ToString (this) string (.ToString (base .GetHashCode this))))
            (define s (new Same))
            (equals (.ToString s) (.ToString (.GetHashCode (cast System.Object s))))
            """));
}
