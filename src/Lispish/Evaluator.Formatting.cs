namespace Lispish;

public partial class Evaluator
{
    // (format-code text) and (format-code text :width columns)
    private void DefineFormatting()
    {
        DefineFormatCode();
        DefineParinfer();
        DefineReadInterpolation();
    }

    // (%read-interpolation template) gives the control string for format, followed by the expressions for it.
    private void DefineReadInterpolation() => DefineBuiltin("%read-interpolation", args =>
    {
        if (args is not [StringValue template])
            throw new EvalException("%read-interpolation expects a string", default);
        try
        {
            var (control, expressions) = Parser.ParseInterpolation(template.Value);
            var result = List.Empty;
            for (var i = expressions.Count - 1; i >= 0; i--) result = List.Cons(expressions[i], result);
            return List.Cons(new StringValue(control), result, default);
        }
        catch (FormatException e)
        {
            throw new EvalException($"$: {e.Message}", default, e);
        }
    });

    private void DefineFormatCode() => DefineBuiltin("format-code", args =>
    {
        var width = args switch
        {
            [StringValue] => (int?)null,
            [StringValue, KeywordValue { Name: "width" }, IntValue { Value: > 0 and <= int.MaxValue } columns] =>
                (int)columns.Value,
            _ => throw new EvalException(
                "format-code expects (format-code text) or (format-code text :width columns)", default)
        };
        try
        {
            return new StringValue(Formatter.Format(((StringValue)args[0]).Value, width));
        }
        catch (ParseException e)
        {
            throw new EvalException($"format-code: {e.Message}", default, e);
        }
    },
            signature: "text [:width columns]", doc: "Gives the code in the text re-indented and tidied, keeping its comments and line breaks. With a width, lines longer than it are broken where the forms allow.");

    // (parinfer-indent text), (parinfer-paren text), (parinfer-smart previous text) and (parinfer-next-indent text position)
    private void DefineParinfer()
    {
        DefineParinferMode("parinfer-indent", Parinfer.Mode.Indent,
            "Gives the text with the closing brackets that its indentation calls for (Parinfer's Indent Mode). With :cursor, gives (text cursor), the cursor moved with the text.");
        DefineParinferMode("parinfer-paren", Parinfer.Mode.Paren,
            "Gives the text with its lines indented to agree with its brackets (Parinfer's Paren Mode). Brackets that do not match are an error. With :cursor, gives (text cursor).");
        DefineParinferMode("parinfer-smart", Parinfer.Mode.Smart,
            "Gives the text, which is the previous text as edited, with the closing brackets that its indentation calls for, and the code in a line that is indented or dedented moving with it (Parinfer's Smart Mode). With :cursor, gives (text cursor); :previous-cursor says where the cursor was before the edit.");

        DefineBuiltin("parinfer-next-indent", args =>
        {
            if (args is not [StringValue text, IntValue { Value: >= 0 and <= int.MaxValue } position])
                throw new EvalException("parinfer-next-indent expects (parinfer-next-indent text position)", default);
            return new StringValue(Parinfer.NextIndent(text.Value, (int)position.Value));
        },
            signature: "text position", doc: "Gives the spaces to start a new line at the position in the text with: those of the body of the form that the position is in. See parinfer-indent.");
    }

    private void DefineParinferMode(string name, Parinfer.Mode mode, string doc)
    {
        var smart = mode == Parinfer.Mode.Smart;
        var usage = smart
            ? $"{name} expects ({name} previous text) with the options :cursor and :previous-cursor"
            : $"{name} expects ({name} text) or ({name} text :cursor position)";
        DefineBuiltin(name, args =>
        {
            var texts = smart ? 2 : 1;
            if (args.Count < texts || args.Take(texts).Any(a => a is not StringValue) || (args.Count - texts) % 2 != 0)
                throw new EvalException(usage, default);
            int? cursor = null, previousCursor = null;
            for (var i = texts; i < args.Count; i += 2)
            {
                if (args[i + 1] is not IntValue { Value: >= 0 and <= int.MaxValue } position) throw new EvalException(usage, default);
                switch (args[i])
                {
                    case KeywordValue { Name: "cursor" }: cursor = (int)position.Value; break;
                    case KeywordValue { Name: "previous-cursor" } when smart: previousCursor = (int)position.Value; break;
                    default: throw new EvalException(usage, default);
                }
            }

            var text = ((StringValue)args[texts - 1]).Value;
            var previous = smart ? ((StringValue)args[0]).Value : null;
            var result = Parinfer.Apply(mode, previous, text, cursor ?? text.Length, previousCursor);
            if (!result.Success)
            {
                var error = Parinfer.Run(mode, text, new ParinferOptions()).Error;
                throw new EvalException(error is null ? $"{name}: {result.Error}"
                    : $"{name}: {error.Name} (line {error.LineNo + 1}, column {error.X + 1})", default);
            }

            return cursor is null ? new StringValue(result.Text)
                : List.Cons(new StringValue(result.Text), List.Cons(new IntValue(result.Cursor), List.Empty));
        },
            signature: smart ? "previous text [:cursor position] [:previous-cursor position]" : "text [:cursor position]", doc: doc);
    }
}
