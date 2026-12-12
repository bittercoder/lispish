using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class ImplementsTests
{
    private const string ByLength = """
        (defclass ByLength
          (:implements System.Collections.Generic.IComparer<string>
            (Compare (this a b) (- (.Length a) (.Length b)))))
        """;

    [Fact]
    public void DotNetCallsAnImplementedMethod() =>
        Assert.Equal("(\"a\" \"bb\" \"ccc\")", Eval(ByLength + """
            (define words (new System.Collections.Generic.List<System.String>))
            (.Add words "ccc") (.Add words "a") (.Add words "bb")
            (.Sort words (new ByLength))
            (map (lambda (x) x) words)
            """));

    [Fact]
    public void StateIsKeptInProperties() =>
        Assert.Equal("2", Eval("""
            (defclass Closing
              (property Count int)
              (:implements System.IDisposable
                (Dispose (this) (set! (.Count this) (+ 1 (.Count this))))))
            (define c (new Closing))
            (.Dispose (cast System.IDisposable c))
            (.Dispose c)
            (.Count c)
            """));

    [Fact]
    public void ClassesCanHaveMethodsOfTheirOwn() =>
        Assert.Equal("(7 \"x=1\")", Eval("""
            (defclass Sum
              (property Base int)
              (method Add (this (n int)) int (+ n (.Base this)))
              (method ToString (this) string "x=1"))
            (define s (new Sum 3))
            (list (.Add s 4) (System.Convert:ToString (cast System.Object s)))
            """));

    [Fact]
    public void InterfacesFromDefinterface() =>
        Assert.Equal("(\"hi Al\" \"bye\" \"HI\" 4)", Eval("""
            (definterface IGreeter
              (Greet (this (name string)) string)
              (Bye (this) string "bye")
              (property Loud string get)
              (property Size int))
            (defclass Greeter
              (property Size int)
              (:implements IGreeter
                (Greet (this name) (System.String:Concat "hi " name))
                (property Loud (get (this) "HI"))))
            (define g (new Greeter 4))
            (list (.Greet g "Al") (.Bye g) (.Loud g) (.Size (cast IGreeter g)))
            """));

    [Fact]
    public void ATopLevelPropertySatisfiesAnInterface() =>
        Assert.Equal("5", Eval("""
            (definterface ISized (property Size int get))
            (defclass Sized (property Size int) (:implements ISized))
            (.Size (cast ISized (new Sized 5)))
            """));

    [Fact]
    public void EnumerableNeedsOnlyOneGetEnumerator() =>
        Assert.Equal("(1 2)", Eval("""
            (defclass Numbers
              (:implements System.Collections.Generic.IEnumerable<int>
                (GetEnumerator (this)
                  (define l (new System.Collections.Generic.List<System.Int32>))
                  (.Add l 1) (.Add l 2)
                  (cast System.Collections.Generic.IEnumerator<System.Int32>
                        (.GetEnumerator (cast System.Collections.Generic.IEnumerable<System.Int32> l))))))
            (map (lambda (x) x) (new Numbers))
            """));

    [Fact]
    public void Indexers() =>
        Assert.Equal("6", Eval("""
            (definterface IDoubles (property Item int (get (this (i int)))))
            (defclass Doubles (:implements IDoubles (property Item (get (this i) (* i 2)))))
            (.Item (cast IDoubles (new Doubles)) 3)
            """));

    [Fact]
    public void OutParameters() =>
        Assert.Equal("(true 3)", Eval("""
            (definterface ILookupThing (Find (this (key string)) bool))
            (defclass Bag
              (:implements System.Collections.Generic.IReadOnlyDictionary<string,int>
                (TryGetValue (this key) (list true (.Length key)))
                (ContainsKey (this key) true)
                (property Item (get (this key) 0))
                (property Keys (get (this) nil))
                (property Values (get (this) nil))
                (property Count (get (this) 0))
                (GetEnumerator (this) nil)))
            (.TryGetValue (cast System.Collections.Generic.IReadOnlyDictionary<System.String,System.Int32> (new Bag)) "abc")
            """));

    [Fact]
    public void StoredEventsCanBeRaised() =>
        Assert.Equal("\"Name\"", Eval("""
            (defclass Person
              (property Last string)
              (:implements System.ComponentModel.INotifyPropertyChanged
                (event PropertyChanged))
              (method Touch (this) void
                (raise-event this PropertyChanged this (new System.ComponentModel.PropertyChangedEventArgs "Name"))))
            (define p (new Person))
            (add! (.PropertyChanged p) (lambda (sender e) (set! (.Last p) (.PropertyName e))))
            (.Touch p)
            (.Last p)
            """));

    [Fact]
    public void CustomEventAccessors() =>
        Assert.Equal("2", Eval("""
            (defclass Counting
              (property Count int)
              (event Changed System.EventHandler
                (add (this h) (set! (.Count this) (+ (.Count this) 1)))
                (remove (this h) (set! (.Count this) (- (.Count this) 1)))))
            (define c (new Counting))
            (define (ignore a b) nil)
            (add! (.Changed c) ignore) (add! (.Changed c) ignore)
            (.Count c)
            """));

    [Fact]
    public void GenericMethods() =>
        Assert.Equal("5", Eval("""
            (definterface IEcho (Echo<T> (this (value T)) T))
            (defclass Echo (:implements IEcho (Echo (this value) value)))
            (.Echo (cast IEcho (new Echo)) 5)
            """));

    [Fact]
    public void GenericInterfacesOfTheClassItself() =>
        Assert.Equal("true", Eval("""
            (defclass Id
              (property N int)
              (:implements System.IEquatable<Id>
                (Equals (this other) (equals (.N this) (.N other)))))
            (.Equals (cast System.IEquatable<Id> (new Id 1)) (new Id 1))
            """));

    [Fact]
    public void Tasks() =>
        Assert.Equal("5", Eval("""
            (definterface ILater
              (Get (this) System.Threading.Tasks.Task<int>)
              (Now (this) System.Threading.Tasks.ValueTask<int>))
            (defclass Later (:implements ILater (Get (this) 2) (Now (this) 3)))
            (+ (.Result (.Get (new Later))) (.Result (.Now (new Later))))
            """));

    [Fact]
    public void Attributes() =>
        Assert.Equal("(\"c\" \"m\" \"p\" \"a\")", Eval("""
            (definterface IThing (Do (this (x int)) int))
            (defclass Thing
              (:attributes (System.ComponentModel.Description "c"))
              (:implements IThing
                (Do (this (x (:attributes (System.ComponentModel.Description "a"))))
                  (:attributes (System.ComponentModel.Description "m"))
                  x))
              (property P int (:attributes (System.ComponentModel.Description "p"))))
            (define (described m)
              (.Description (cast System.ComponentModel.DescriptionAttribute (first (.GetCustomAttributes m false)))))
            (define t (.GetType (new Thing)))
            (list (described t) (described (.GetMethod t "Do")) (described (.GetProperty t "P"))
                  (described (first (.GetParameters (.GetMethod t "Do")))))
            """));

    [Fact]
    public void GenericInterfacesFromDefinterface() =>
        Assert.Equal("(1 \"x\" 0)", Eval("""
            (definterface IBox<T>
              (Get (this) T)
              (Name<U> (this (u U)) U (System.Console:Write "") u)
              (static Zero () int 0))
            (defclass IntBox (:implements IBox<int> (Get (this) 1)))
            (define b (cast IBox<System.Int32> (new IntBox)))
            (list (.Get b) (.Name b "x") (IBox<System.Int32>:Zero))
            """));

    [Theory]
    [InlineData("(defclass A (:implements System.IDisposable))",
        "defclass: A does not implement System.IDisposable.Dispose")]
    [InlineData("(defclass A (:implements string))", "defclass: System.String is not an interface")]
    [InlineData("(defclass A (:implements System.IDisposable (Nope (this) 1)))",
        "defclass: System.IDisposable has no member Nope that takes these")]
    [InlineData("(defclass A (:implements System.IDisposable (Dispose (this))))", "defclass: Dispose has no body")]
    [InlineData("(defclass A (method M () int 1))", "defclass: M needs a parameter for the object itself")]
    public void Mistakes(string source, string message) => Fails(message, source);
}
