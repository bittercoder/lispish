namespace Lispish;

// How a macro written in Lispish underlines a part of what it was given, which raise-error can't: it is shown where it
// is written, or at the macro's call if it was made by another macro.
public sealed partial class Evaluator
{
    private void DefineSyntaxErrors()
    {
        // (%syntax-error part title message label hint [other other-label])
        DefineBuiltin("%syntax-error", args =>
        {
            var (part, title, message, label) = (args[0], Said(args[1])!, Said(args[2])!, Said(args[3]));
            var hint = Said(args[4]);
            var other = args.Count > 5 ? new Label(args[5].Position, Said(args[6])) : null;
            throw new EvalException(message, part.Position)
            {
                Explain = _ => new Diagnostic(title)
                {
                    Primary = new Label(default, label),
                    Secondary = other is null ? [] : [other],
                    Hint = hint
                }
            };
        });

        // (%unknown-word word title message label known what): suggests a near one, and lists them all.
        DefineBuiltin("%unknown-word", args =>
        {
            var (word, title, message, label) = (args[0], Said(args[1])!, Said(args[2])!, Said(args[3]));
            var known = new System.Collections.Generic.List<string>();
            for (var rest = AsSequence(args[4], "%unknown-word", 4); rest.TryUncons(out var item, out rest);)
                known.Add(Said(item)!);
            var what = Said(args[5]);
            throw new EvalException(message, word.Position)
            {
                Explain = _ =>
                {
                    var near = Suggest.DidYouMean(Suggest.Similar(Said(word)!, known));
                    var all = $"The {what} are {Suggest.Join(known)}.";
                    return new Diagnostic(title)
                    {
                        Primary = new Label(default, label),
                        Hint = near is null ? all : $"{near} {all}"
                    };
                }
            };
        });

        // (%unknown-pattern part title message label written patterns list): the nearest pattern, and what there is.
        DefineBuiltin("%unknown-pattern", args =>
        {
            var (part, title, message, label) = (args[0], Said(args[1])!, Said(args[2])!, Said(args[3]));
            var (written, listed) = (Said(args[4])!, Said(args[6])!);
            var known = new System.Collections.Generic.List<string>();
            for (var rest = AsSequence(args[5], "%unknown-pattern", 5); rest.TryUncons(out var item, out rest);)
                known.Add(Said(item)!);
            throw new EvalException(message, part.Position)
            {
                Explain = _ =>
                {
                    var near = Suggest.DidYouMean(Suggest.Similar(written, known));
                    return new Diagnostic(title)
                    {
                        Primary = new Label(default, label),
                        Hint = near is null ? listed : $"{near} {listed}"
                    };
                }
            };
        });

        static string? Said(SExprBase value) => value switch
        {
            NilValue => null,
            StringValue text => text.Value,
            _ => value.ToSyntax()
        };
    }
}
