namespace Lispish;

public sealed partial class Evaluator
{
    // *args* is what the command line gave the script, after its name.
    internal void DefineArguments(IReadOnlyList<string> args) =>
        _global.Define("*args*", new List(args.Select(a => (SExprBase)new StringValue(a)).ToArray()));

    /// <summary>Reads a file and evaluates each expression in it in the global environment.</summary>
    /// <returns>The value of the last expression.</returns>
    internal SExprBase EvalFile(string path)
    {
        var text = File.ReadAllText(path);
        // A first line such as #!/usr/bin/env lispish is for the shell. Its newline stays, to keep the line numbers.
        if (text.StartsWith("#!", StringComparison.Ordinal))
            text = text.IndexOf('\n') is >= 0 and var end ? text[end..] : "";

        IReadOnlyList<SExprBase> expressions;
        try
        {
            expressions = Parser.ParseAll(text);
        }
        catch (ParseException e)
        {
            throw new EvalException($"Parse error in {path}: {e.Message}", default, e);
        }

        SExprBase result = NilValue.Instance;
        foreach (var expression in expressions)
            result = Eval(expression.MapPositions(at => at.IsKnown ? at.In(path) : at));
        return result;
    }
}
