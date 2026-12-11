using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DefExceptionTests
{
    private const string Order = "(defexception OrderError (OrderId)) ";
    private const string Stock = Order + "(defexception OutOfStock :base OrderError ((Quantity System.Int32))) ";

    [Theory]
    [InlineData("(defexception Plain ())", "Plain")]
    [InlineData("(defexception Plain ()) (try (throw (new Plain \"boom\")) (catch Plain e (.Message e)))", "\"boom\"")]
    [InlineData("(defexception Plain ()) (.Name (.GetType (new Plain)))", "\"Plain\"")]
    [InlineData("(defexception Plain ()) (.Name (.BaseType (.GetType (new Plain))))", "\"Exception\"")]
    [InlineData("(defexception Plain ()) (.Message (.InnerException (new Plain \"a\" (new System.Exception \"b\"))))",
        "\"b\"")]
    // Fields are read-only properties, given after the message
    [InlineData(Order + "(.OrderId (new OrderError \"m\" 7))", "7")]
    [InlineData(Order + "(.OrderId (new OrderError \"m\" '(1 2)))", "(1 2)")]
    [InlineData(Order + "(.Message (.InnerException (new OrderError \"m\" 7 (new System.Exception \"in\"))))",
        "\"in\"")]
    [InlineData("(defexception Typed ((At System.DateTime))) "
        + "(.Year (.At (new Typed \"m\" (new System.DateTime 2020 1 2))))", "2020")]
    // Catching, by the type, a base type or a property
    [InlineData(Order + "(try (throw (new OrderError \"m\" 7)) (catch (OrderError :OrderId 8) e 1) "
        + "(catch (OrderError :OrderId 7) e 2))", "2")]
    [InlineData(Stock + "(try (throw (new OutOfStock \"m\" 7 3)) "
        + "(catch OrderError e (list (.OrderId e) (.Message e))))", "(7 \"m\")")]
    [InlineData(Stock + "(.Quantity (new OutOfStock \"m\" 7 3))", "3")]
    // A .NET exception as the base
    [InlineData("(defexception BadArg :base System.ArgumentException ()) "
        + "(try (throw (new BadArg \"m\")) (catch System.ArgumentException e (.Message e)))", "\"m\"")]
    // A name with a namespace, and an imported one
    [InlineData("(defexception Shop.Closed ()) (.FullName (.GetType (new Shop.Closed)))", "\"Shop.Closed\"")]
    [InlineData(Order + "(import OrderError :as Bad) (.OrderId (new Bad \"m\" 1))", "1")]
    // Usable wherever a .NET type is
    [InlineData(Order + "(define l (new System.Collections.Generic.List<OrderError>)) "
        + "(.Add l (new OrderError \"m\" 1)) (.Count l)", "1")]
    // Defining it again makes a new type
    [InlineData("(defexception A ()) (define old (new A)) (defexception A (X)) "
        + "(try (throw old) (catch A e 1) (catch System.Exception e 2))", "2")]
    [InlineData("(defmacro deferror (name) `(defexception ,name ())) (deferror Made) (.Name (.GetType (new Made)))",
        "\"Made\"")]
    [InlineData("(macroexpand-all '(defexception A :base B (x (y System.Int32))))",
        "(defexception A :base B (x (y System.Int32)))")]
    public void Defines(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void IsKnownOnlyWhereItWasDefined()
    {
        Eval("(defexception OnlyHere ())");
        Fails("Unknown .NET type: OnlyHere", "(new OnlyHere)");
        Fails("Unknown .NET type: Local", "(define f (lambda () (defexception Local ()))) (f) (new Local)");
    }

    private const string Usage = "defexception expects (defexception Name [:base Type] (field...))";

    [Theory]
    [InlineData(Usage, "(defexception A)")]
    [InlineData(Usage, "(defexception A :base ())")]
    [InlineData(Usage, "(defexception \"A\" ())")]
    [InlineData("defexception: order-id is not a valid C# name", "(defexception A (order-id))")]
    [InlineData("defexception: a-b is not a valid C# name", "(defexception a-b ())")]
    [InlineData("defexception: duplicate field: X", "(defexception A (X X))")]
    [InlineData("defexception: System.Exception already has a member named Message", "(defexception A (Message))")]
    [InlineData("System.String is not a type of exception", "(defexception A :base System.String ())")]
    [InlineData("Unknown .NET type: Nope", "(defexception A ((x Nope)))")]
    [InlineData("defexception: a field is a name or (name Type), got 1", "(defexception A (1))")]
    public void Errors(string message, string source) => Fails(message, source);
}
