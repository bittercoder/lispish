using Lispish;

namespace Lispish.Tests;

/// <summary>What a frame error says, and what it underlines in the program.</summary>
internal static class FrameErrors
{
    /// <summary>The message of the error that running the source gives, and the text its caret is under.</summary>
    public static (string Message, string Underlined) Of(string source)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        var shown = DiagnosticRenderer.Render(error).Split('\n');
        Assert.DoesNotContain(shown, line => line.Contains('%') || line.Contains("lispish-lib"));

        for (var i = 1; i < shown.Length; i++)
        {
            var at = shown[i].IndexOf('^');
            if (at < 0) continue;
            var length = shown[i].Skip(at).TakeWhile(c => c == '^').Count();
            return (error.Message, shown[i - 1].Substring(at, length));
        }

        return (error.Message, "");
    }
}
