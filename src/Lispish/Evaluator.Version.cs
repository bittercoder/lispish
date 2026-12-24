namespace Lispish;

public sealed partial class Evaluator
{
    private void DefineVersion() => DefineBuiltin("lispish-version", args => args.Count == 0
            ? new StringValue(LispishVersion.Current)
            : throw EvalException.Misused("lispish-version takes no arguments"),
        signature: "", doc: "The version of Lispish that is running, as a string such as \"0.1.0\" or \"0.2.0-rc.1\".");
}
