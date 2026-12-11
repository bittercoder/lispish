using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class TryTests
{
    private const string Parse = "(System.Int32:Parse \"x\")";

    [Theory]
    [InlineData("(try 1 2)", "2")]
    [InlineData("(try)", "nil")]
    [InlineData("(try " + Parse + " (catch System.FormatException e :caught))", ":caught")]
    [InlineData("(try 1 (catch System.Exception e :caught))", "1")]
    [InlineData("(try " + Parse + " (catch System.OverflowException e 1) (catch System.FormatException e 2))", "2")]
    [InlineData("(try " + Parse + " (catch System.SystemException e 1) (catch System.FormatException e 2))", "1")]
    [InlineData("(try (/ 1 0) (catch System.DivideByZeroException e :zero))", ":zero")]
    [InlineData("(try (+ 1 (/ 1 0)) (catch System.ArithmeticException e (.GetType e)))",
        "#<System.Reflection.TypeInfo>")]
    [InlineData("(try (nope) (catch System.Exception e (.Detail e)))", "\"Unbound symbol: nope\"")]
    [InlineData("(try (.Substring \"a\" 5) (catch System.ArgumentOutOfRangeException e (.ParamName e)))",
        "\"startIndex\"")]
    // Several types in one clause
    [InlineData("(try " + Parse + " (catch (or System.OverflowException System.FormatException) e :either))",
        ":either")]
    // A condition, as with C#'s when
    [InlineData("(try " + Parse + " (catch System.Exception e :when false 1) (catch System.Exception e 2))", "2")]
    [InlineData("(try " + Parse + " (catch System.Exception e :when (.Contains (.Message e) \"x\") 1))", "1")]
    // Properties, as with C#'s property patterns
    [InlineData("(try (throw (new System.ArgumentException \"m\" \"p\")) "
        + "(catch (System.ArgumentException :ParamName \"q\") e 1) "
        + "(catch (System.ArgumentException :ParamName \"p\") e 2))", "2")]
    [InlineData("(try (throw (new System.ArgumentException \"m\" \"p\")) "
        + "(catch (or System.FormatException (System.ArgumentException :ParamName \"p\")) _ 3))", "3")]
    [InlineData("(try (throw (new System.InvalidOperationException \"boom\")) "
        + "(catch System.InvalidOperationException e (.Message e)))", "\"boom\"")]
    // finally runs either way, and its value is not used
    [InlineData("(define log (new System.Collections.Generic.List<System.Int32>)) "
        + "(try 1 (finally (.Add log 1))) (try " + Parse + " (catch System.Exception e 2) (finally (.Add log 2))) "
        + "(map (lambda (x) x) log)", "(1 2)")]
    [InlineData("(try 1 (finally 2))", "1")]
    // Thrown by a function that .NET called
    [InlineData("(define l (new System.Collections.Generic.List<System.Int32> '(1 2))) "
        + "(try (.Sort l (lambda (a b) (throw (new System.TimeoutException \"slow\")))) "
        + "(catch System.TimeoutException e (.Message e)))", "\"slow\"")]
    [InlineData("(try (try " + Parse + " (catch System.FormatException e (throw e))) "
        + "(catch System.FormatException e :again))", ":again")]
    public void Catches(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("boom", "(throw (new System.Exception \"boom\"))")]
    [InlineData("boom", "(try (throw (new System.Exception \"boom\")) (catch System.FormatException e 1))")]
    [InlineData("throw expects an exception, got 1", "(throw 1)")]
    [InlineData("throw expects (throw exception)", "(throw)")]
    [InlineData("System.String is not a type of exception", "(try 1 (catch System.String e 1))")]
    [InlineData("catch expects (catch pattern name body...)", "(try 1 (catch System.Exception))")]
    [InlineData("Only catch and finally clauses can follow a catch", "(try 1 (catch System.Exception e 1) 2)")]
    [InlineData("Only catch and finally clauses can follow a catch", "(try 1 (finally 1) (catch System.Exception e 1))")]
    [InlineData("System.FormatException has no property or field named Nope",
        "(try " + Parse + " (catch (System.FormatException :Nope 1) e 1))")]
    public void Errors(string message, string source) => Fails(message, source);
}
