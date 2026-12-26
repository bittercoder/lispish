using System.Text.RegularExpressions;

namespace Lispish.Rewrite;

// Tells what text holds without reading it, for prose and for code that cannot be read.
internal static partial class Detection
{
    private static readonly string Head = $@"\((?:{string.Join('|', Forms.OldHeads.Select(Regex.Escape))})(?=[\s()\[])";

    private static readonly Regex Heads = new(Head);
    private static readonly Regex Syntax = new($@"{Head}|#\(|#\\\S|,@");
    private static readonly Regex Literal = new($@"{Head}|#\(|#\\\S");

    public static bool HasOldSyntax(ReadOnlySpan<char> text) => Syntax.IsMatch(text);

    // As HasOldSyntax, but for code in another language, where ,@ means nothing.
    public static bool LooksOld(string code) => Literal.IsMatch(code);

    public static bool LooksUnfinished(string code) => code.TrimStart().StartsWith('(') && Heads.IsMatch(code);

    public static bool LooksCommonLisp(ReadOnlySpan<char> code) => CommonLisp().IsMatch(code);

    [GeneratedRegex(@"\(require lispish\.common-lisp|\((defun|defparameter|defvar|setf|defstruct) ")]
    private static partial Regex CommonLisp();
}
