namespace Lispish.Extension.Tests;

/// <summary>Two more forms written with the public surface: one of names and values, and one that calls a function.</summary>
public static class OtherForms
{
    /// <summary>
    /// <c>(with-all (name value...) body...)</c> binds every name at once: each value is evaluated before any name is
    /// bound, as in Scheme's let.
    /// </summary>
    public static NativeForm WithAll { get; } = new()
    {
        Signature = "(with-all (name value...) body...)",
        Doc = "Evaluates the body with every name bound to its value. No value sees any of the names.",
        Example = "(with-all (x 1 y 2) (+ x y))",
        Parts = [FormPart.Tuples("pairs", FormPart.Binds("name"), FormPart.Value("value")), FormPart.Code("body...")],
        Run = static (context, call) =>
        {
            var inner = context.Child();
            foreach (var pair in call.EachInside("pairs")) inner.Bind(pair["name"], pair["value"].Value);
            return inner.TailBody(call.All("body"));
        }
    };

    /// <summary><c>(twice-over function x)</c> calls the function with x, and then with what that gave.</summary>
    public static NativeForm TwiceOver { get; } = new()
    {
        Signature = "(twice-over function x)",
        Doc = "Calls the function with x, and then calls it with the result.",
        Example = "(twice-over (lambda (n) (* n n)) 3)",
        Parts = [FormPart.Value("function"), FormPart.Value("x")],
        Run = static (context, call) =>
        {
            var function = context.Eval(call["function"]);
            return Step.Value(context.Call(function, context.Call(function, call["x"].Value)));
        }
    };
}
