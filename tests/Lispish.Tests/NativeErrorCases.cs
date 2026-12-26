using Lispish.Extension.Tests;

namespace Lispish.Tests;

public static partial class ErrorCaseRunner
{
    static partial void NativeFormsOf(Evaluator evaluator)
    {
        evaluator.DefineForm(ForRange.Form);
        evaluator.DefineForm(FaultyForm.Form);
        evaluator.DefineForm(OtherForms.WithAll);
        evaluator.DefineForm(OtherForms.TwiceOver);
    }

    static partial void ExtensionsOf(Evaluator evaluator) => evaluator.Use(new Greetings());
}
