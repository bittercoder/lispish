namespace Lispish;

// How a macro written in Lispish underlines a part of what it was given, which raise-error can't: it is shown where it
// is written, or at the macro's call if it was made by another macro.
public sealed partial class Evaluator
{
    // An option of a name that is not one of those there are, underlined where it is written if that is known.
    internal static Diagnostic UnknownOption(
        string who, string word, IReadOnlyList<string> known, SourcePosition written)
    {
        var similar = Suggest.Similar(word, known);
        return new Diagnostic("Unknown option")
        {
            Primary = new Label(written, $"{who} has no {word} option"),
            Hint = Suggest.DidYouMean(similar)
                ?? (known.Count == 1 ? $"Its only option is {known[0]}." : $"Its options are {Suggest.Join(known)}."),
            Fixes = written.IsKnown ? FixEdits.Renames(written, word, similar) : []
        };
    }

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

        // (%old-option clause who) and (%old-attributes body who) refuse (:attributes ...), which (:meta ...) replaced.
        DefineBuiltin("%old-option", args =>
        {
            OldForms.RefuseAttributesMember(args[0], Said(args[1])!);
            return NilValue.Instance;
        });

        DefineBuiltin("%old-attributes", args =>
        {
            if (args[0] is List written) OldForms.RefuseAttributes(written, Said(args[1])!);
            return NilValue.Instance;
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
                    var similar = Suggest.Similar(Said(word)!, known);
                    var near = Suggest.DidYouMean(similar);
                    var all = $"The {what} are {Suggest.Join(known)}.";
                    return new Diagnostic(title)
                    {
                        Primary = new Label(default, label),
                        Hint = near is null ? all : $"{near} {all}",
                        Fixes = FixEdits.Renames(word.Position, Said(word)!, similar)
                    };
                }
            };
        });

        // (%unknown-option who word known exception): for a function that reads its own options, which are only values
        // by then. The keyword is marked where the call that fails has it written, and put right there.
        DefineBuiltin("%unknown-option", args =>
        {
            var (who, word) = (Said(args[0])!, args[1].ToSyntax());
            var known = new System.Collections.Generic.List<string>();
            for (var rest = AsSequence(args[2], "%unknown-option", 2); rest.TryUncons(out var item, out rest);)
                known.Add(item.ToSyntax());
            var cause = (args[3] as DotNetObject)?.Value as Exception;
            throw new EvalException($"{who}: unknown option {word}", default, cause)
            {
                Explain = call => UnknownOption(who, word, known, WordIn(call, word))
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

        // Where a word is written among the items of the call at a position, or nowhere if it is not there to be seen.
        static SourcePosition WordIn(SourcePosition call, string word)
        {
            if (SourceStore.TextFrom(call) is not var (source, start)
                || Parser.EndOfExpression(source, start) is not { } end)
                return default;
            try
            {
                if (SourceReading.ReadSlice(source, start, end) is not [List form]) return default;
                var found = form.FirstOrDefault(item => item.Position.IsKnown && item.ToSyntax() == word)?.Position
                    ?? default;
                return !found.IsKnown ? default
                    : call.Moved(call.Line + found.Line - 1, found.Line == 1 ? call.Column + found.Column - 1 : found.Column);
            }
            catch (ParseException)
            {
                return default;
            }
        }

        static string? Said(SExprBase value) => value switch
        {
            NilValue => null,
            StringValue text => text.Value,
            _ => value.ToSyntax()
        };
    }
}
