using P = Lispish.CoreFormParts;

namespace Lispish;

/// <summary>
/// (raise-error message option...) raises an error with the parts of a diagnostic. One that blames a parameter is shown at
/// what the caller wrote for that argument, which the function's scope remembers, so a call that succeeds does nothing more
/// for it. check-arg, in lib/core, names the usual requirement.
/// </summary>
internal sealed class RaiseErrorForm() : KernelForm("raise-error")
{
    protected override Evaluator.SpecialForm Describe() => new("(raise-error message [:title text] [:blame parameter] [:expected text] [:actual value] [:explanation text] [:label text] [:hint text] [:exception exception] [:fix code] [:fixes codes] [:fix-title text] [:confidence level])", "Raises an error with the parts of a diagnostic. One that blames a parameter is shown at what the caller wrote for it.")
    {
        Parts = [P.Value("message"), P.Option(":blame"), P.Value("[option...]")],
        Arity = new(1, int.MaxValue, "message")
    };

    private const string RaiseUsage =
        "raise-error expects (raise-error message [:title text] [:blame parameter] [:expected text] [:actual value] " +
        "[:explanation text] [:label text] [:hint text] [:exception exception] [:fix code] [:fixes codes] [:fix-title text] " +
        "[:confidence level] [:item index])";

    public override Step Evaluate(EvalContext context, List form)
    {
        var (evaluator, env) = Reach(context);
        if (form.Count % 2 != 0) throw new EvalException(RaiseUsage, form.Position);

        var raised = new Raised { Message = TextOf(evaluator.Eval(form[1], env)) };
        for (var i = 2; i < form.Count; i += 2)
        {
            var option = (form[i] as KeywordValue)?.Name;
            if (option == "blame")
            {
                raised = Blaming.Blame(raised, form[i + 1], env);
                continue;
            }

            var value = evaluator.Eval(form[i + 1], env);
            raised = option switch
            {
                "title" => raised with { Title = TextOf(value) },
                "expected" => raised with { Expected = TextOf(value) },
                "actual" => raised with { Actual = value },
                "explanation" => raised with { Explanation = value },
                "label" => raised with { Label = TextOf(value) },
                "hint" => raised with { Hint = TextOf(value) },
                "exception" => value is DotNetObject { Value: Exception exception }
                    ? raised with { Exception = exception }
                    : throw new EvalException(
                        $"raise-error: :exception expects an exception, got {value.ToSyntax()}", form[i + 1].Position),
                "fix" => value is NilValue ? raised : raised with { Fixes = [CodeFrom(value, form[i + 1].Position)] },
                "fixes" => value is NilValue ? raised
                    : raised with { Fixes = [.. ListOfCode(value, form[i + 1].Position)] },
                "fix-title" => raised with { FixTitle = TextOf(value) },
                "item" => value switch
                {
                    NilValue => raised,
                    IntValue { Value: >= 0 and <= int.MaxValue } index => raised with { Item = (int)index.Value },
                    _ => throw Blaming.BadOption($"raise-error: :item counts from 0, got {value.ToSyntax()}",
                        form[i + 1].Position, "this is not the number of an argument",
                        "Give which of the rest arguments is wrong, as in :item 0.")
                },
                "confidence" => raised with
                {
                    Confidence = (value as KeywordValue)?.Name switch
                    {
                        "certain" => Confidence.Certain,
                        "likely" => Confidence.Likely,
                        "suggestion" => Confidence.Suggestion,
                        _ => throw Blaming.BadOption("raise-error: :confidence is :certain, :likely or :suggestion",
                            form[i + 1].Position, "this is none of them", "Leave :confidence out for :likely.")
                    }
                },
                _ => throw new EvalException(RaiseUsage, form[i].Position)
            };
        }

        if (raised.Fixes.Count > 0 && raised.Scope is null)
            throw Blaming.BadOption("raise-error: :fix replaces the argument that :blame names, so it needs :blame",
                form.Position, "this has a :fix and no :blame",
                "Add :blame with the parameter to replace, or say what to do in :hint.");

        throw evaluator.Observed(form, raised.Error(form.Position));

        static string CodeFrom(SExprBase value, SourcePosition at)
        {
            var code = value is StringValue text ? text.Value : value.ToSyntax();
            try
            {
                if (Parser.ParseAll(code).Count == 1) return code;
            }
            catch (ParseException)
            {
            }

            throw Blaming.BadOption($"raise-error: :fix expects one expression of code, got {value.ToSyntax()}", at,
                "this does not read as code", "Write the code that should replace the argument, as in :fix \"10\".");
        }

        static IEnumerable<string> ListOfCode(SExprBase value, SourcePosition at)
        {
            if (value is IEnumerable<SExprBase> codes) return codes.Select(code => CodeFrom(code, at));
            throw Blaming.BadOption($"raise-error: :fixes expects a list of code, got {value.ToSyntax()}", at,
                "this is not a list", "Give each piece of code as a string, as in :fixes (list \"1\" \"2\").");
        }

        static string? TextOf(SExprBase value) => value switch
        {
            NilValue => null,
            StringValue text => text.Value,
            _ => value.ToSyntax()
        };
    }
}
