namespace Lispish;

public static partial class Parser
{
    internal sealed class SExpressionReader : ILispReader
    {
        public ReaderCapabilities Capabilities => ReaderCapabilities.All;

        public SExprBase? Read(string text, ref TextPoint at, int file, int entry)
        {
            var stack = RentStack();
            try
            {
                var cursor = new Cursor(text, stack, this, at) { File = file, Entry = entry };
                cursor.SkipTrivia();
                var form = cursor.AtEnd ? null : cursor.ReadExpr();
                at = cursor.Point;
                return form;
            }
            finally
            {
                ReturnStack(stack);
            }
        }

        /// <summary>The form that is all of a text.</summary>
        /// <exception cref="ParseException">The text does not read, or does not hold exactly one form.</exception>
        public SExprBase ReadOne(string text)
        {
            var stack = RentStack();
            try
            {
                var cursor = new Cursor(text, stack, this, TextPoint.Start);
                cursor.SkipTrivia();
                if (cursor.AtEnd) throw cursor.Error("Expected an expression but found end of input");
                var result = cursor.ReadExpr();
                cursor.SkipTrivia();
                return cursor.AtEnd ? result : throw cursor.Error("Unexpected input after expression");
            }
            finally
            {
                ReturnStack(stack);
            }
        }

        public int? EndOfExpression(string text, int start)
        {
            if (start >= text.Length || IsBlank(text[start])) return null;
            var stack = RentStack();
            try
            {
                return new Cursor(text, stack, this, TextPoint.Start).EndOfExpression(start);
            }
            catch (ParseException)
            {
                return null;
            }
            finally
            {
                ReturnStack(stack);
            }
        }

        public bool IsBlank(char c) => char.IsWhiteSpace(c) || c == ',';

        // #(f %) is a function, and #C(1 2) is a complex number.
        public (int Length, bool IsData) ListMarkerAt(string text, int offset) => text.AsSpan(offset) switch
        {
            ['#', '(', ..] => (1, false),
            ['#', 'C' or 'c', '(', ..] => (2, true),
            _ => default
        };

        public int PrefixLength(string text, int offset) => Scanning.PrefixLength(text.AsSpan(offset));

        public string? Spelling(string text, int offset) => text.AsSpan(offset) switch
        {
            ['~', '@', ..] => "~@",
            ['~', ..] => "~",
            ['[', ..] => "[",
            ['#', '(', ..] => "#(",
            _ => null
        };

        public Diagnostic Describe(ParseException error) => ParseDiagnostics.Describe(error);
    }
}
