namespace Lispish;

/// <summary>
/// Thrown to leave a form from any depth of the code in it, as Common Lisp's <c>(return)</c> leaves a loop. It is not an
/// error, so a <c>catch</c> takes one only if it names this class or one derived from it, not <c>System.Exception</c>.
/// </summary>
public class ControlTransfer : Exception
{
    public ControlTransfer(string message) : base(message)
    {
    }

    public ControlTransfer(string message, Exception inner) : base(message, inner)
    {
    }
}
