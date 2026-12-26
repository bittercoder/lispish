namespace Lispish.Extension.Tests;

/// <summary>
/// <c>(faulty :how)</c>: a native form with the mistakes that the code of one can have, to see what a program's author
/// is shown of each.
/// </summary>
public static class FaultyForm
{
    public static NativeForm Form { get; } = new()
    {
        Signature = "(faulty how [:note text] [(with x)])",
        Doc = "Goes wrong in the way asked.",
        Example = "(faulty :throws)",
        Parts =
        [
            FormPart.Data("how"), FormPart.Option(":note", PartRole.Value), FormPart.Clause("with", FormPart.Code("x"))
        ],
        Run = static (context, call) => Step.Value(((KeywordValue)call["how"].Code).Name switch
        {
            "throws" => throw new InvalidOperationException("the disk is full"),
            // Calling what is not a function, and was not written in the form.
            "calls" => context.Call(new IntValue(5)),
            // Asking for a part and for a clause that were not written.
            "takes-note" => call[":note"].Value,
            "takes-with" => call.Inside("with")["x"].Code,
            // Asking for the value of a part that is data.
            _ => call["how"].Value
        })
    };
}
