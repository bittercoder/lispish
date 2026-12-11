using static Lispish.Tests.Interop;

namespace Lispish.Tests;

public class DotNetMacroTests
{
    // An error from code that a macro made still says what .NET threw, so it can be caught as that.
    [Theory]
    [InlineData("(try (when true (/ 1 0)) (catch System.DivideByZeroException e 1))", "1")]
    [InlineData("(defmacro parse () `(System.Int32:Parse \"x\")) "
        + "(try (parse) (catch System.FormatException e 2))", "2")]
    // A template's .NET type names mean what they did where the template is written.
    [InlineData("(import System.Int16 :as Short) (defmacro small (x) `(cast Short ,x)) "
        + "(let (a 1) (import System.String :as Short) (.Name (.GetType (small a))))", "\"Int16\"")]
    [InlineData("(import System.FormatException :as Bad) "
        + "(defmacro safely (x) `(try ,x (catch Bad e# 3))) "
        + "(let (a 1) (import System.String :as Bad) (safely (System.Int32:Parse \"x\")))", "3")]
    // What using and catch bind hides a macro of the same name, so it is not expanded.
    [InlineData("(defmacro m () 1) (macroexpand-all '(using (m nil) (m)))", "(using (m nil) (m))")]
    [InlineData("(defmacro m () 1) (macroexpand-all '(try (m) (catch System.Exception m (m)) (finally (m))))",
        "(try 1 (catch System.Exception m (m)) (finally 1))")]
    public void Work_together(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("(defmacro u () `(using (x nil) x)) (u)")]
    [InlineData("(defmacro t () `(try 1 (catch System.Exception x x))) (t)")]
    public void A_template_cannot_bind_its_own_names(string source)
    {
        var error = Assert.Throws<EvalException>(() => Eval(source));
        Assert.StartsWith("Cannot bind x", error.Detail);
    }
}
