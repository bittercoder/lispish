namespace Lispish;

public static partial class Parser
{
    /// <summary>What the s-expression reader takes differently in one dialect from another.</summary>
    internal enum Dialect
    {
        Lispish,

        /// <summary>~ and @ are ordinary characters of names.</summary>
        CommonLisp
    }

    internal sealed class SExpressionReader(Dialect dialect) : ILispReader
    {
        public ReaderCapabilities Capabilities => ReaderCapabilities.All;

        public bool KeepsOldForms => dialect == Dialect.CommonLisp;

        public Dialect Dialect => dialect;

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

        public bool IsBlank(char c) => char.IsWhiteSpace(c) || c == ',' && dialect == Dialect.Lispish;

        public string Unquote => dialect == Dialect.Lispish ? "~" : ",";

        public string UnquoteSplicing => Unquote + "@";

        // #(f %) is a function, where Common Lisp's #(1 2) is a vector, and #C(1 2) is a complex number.
        public (int Length, bool IsData) ListMarkerAt(string text, int offset) => text.AsSpan(offset) switch
        {
            ['#', '(', ..] => (1, dialect == Dialect.CommonLisp),
            ['#', 'C' or 'c', '(', ..] => (2, true),
            _ => default
        };

        public int PrefixLength(string text, int offset) =>
            Scanning.PrefixLength(text.AsSpan(offset), lispish: dialect == Dialect.Lispish);

        public string? Spelling(string text, int offset)
        {
            var rest = text.AsSpan(offset);
            return rest switch
            {
                [',', '@', ..] when dialect == Dialect.CommonLisp => ",@",
                ['~', '@', ..] when dialect == Dialect.Lispish => "~@",
                [',', ..] when dialect == Dialect.CommonLisp => ",",
                ['~', ..] when dialect == Dialect.Lispish => "~",
                ['[', ..] => "[",
                ['#', '(', ..] when dialect == Dialect.Lispish => "#(",
                _ => null
            };
        }

        public Diagnostic Describe(ParseException error) => ParseDiagnostics.Describe(error);
    }
}
