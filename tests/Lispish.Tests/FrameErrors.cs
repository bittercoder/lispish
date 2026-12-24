using Lispish;

namespace Lispish.Tests;

/// <summary>What a frame error says, and what it underlines in the program.</summary>
internal static class FrameErrors
{
    /// <summary>
    /// The message of the error that running the source gives, the text its caret is under, and the whole of what is
    /// shown. Every one is checked for a short title, a label at the caret and nothing of the library's.
    /// </summary>
    public static (string Message, string Underlined, string Shown) Of(string source)
    {
        using var evaluator = new Evaluator();
        var error = Assert.Throws<EvalException>(() => evaluator.EvalAll(source));
        var text = DiagnosticRenderer.Render(error);
        var shown = text.Split('\n');
        Assert.DoesNotContain(shown, line => line.Contains('%') || line.Contains("lispish-lib"));
        Assert.StartsWith("error: ", shown[0]);
        Assert.True(shown[0].Length <= 50 && !shown[0].Contains("f/"), "Not a short title: " + shown[0]);

        for (var i = 1; i < shown.Length; i++)
        {
            var at = shown[i].IndexOf('^');
            if (at < 0) continue;
            var length = shown[i].Skip(at).TakeWhile(c => c == '^').Count();
            Assert.True(shown[i].Length > at + length, "No label at the caret:\n" + text);
            // Other labels on the same line come between the caret and its source.
            var above = shown.Take(i).Last(line => System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*\d+ │"));
            return (error.Message, above.Substring(at, length), text);
        }

        Assert.Fail("Nothing is underlined:\n" + text);
        return default;
    }
}
