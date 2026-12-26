using Lispish.Web;

namespace Lispish.Tests;

public static partial class ErrorCaseRunner
{
    // lispish-web's forms, for the cases that go wrong in them without serving anything.
    static partial void WebFormsOf(Evaluator evaluator) => evaluator.Use(new LispishWebExtension());
}
