using System.Collections.Immutable;
using Lispish.LanguageServer;

namespace Lispish;

// What (check form) and (infer expression) answer. Neither runs what it is given.
public sealed partial class Evaluator
{
    internal SExprBase CheckForm(SExprBase form, Environment env)
    {
        // Read by what reads a file for an editor, with the names of this scope, so that both find the same.
        var server = Server.ForCheck(() => this, session: env);
        var findings = server.CheckText("file:///check.lsp", form.ToSyntax());
        // A severity of 1 is an error and of 2 a warning.
        return new List([.. findings.Where(f => f.Severity <= 2).OrderBy(f => f.Range.Start).Select(Data)]);

        static SExprBase Data(Finding finding)
        {
            var entries = new (string Key, SExprBase? Value)[]
            {
                ("title", new StringValue(finding.Whole?.Title ?? finding.Message)),
                ("message", new StringValue(finding.Message)),
                ("hint", finding.Hint is { Length: > 0 } hint ? new StringValue(hint) : null),
                ("meant", finding.Fixes is [{ Confidence: Confidence.Likely, Edits: [var edit] }]
                    ? Parser.ParseAll(edit.Text) is [var meant] ? meant : null
                    : null)
            };
            return MapOf(entries);
        }
    }

    internal SExprBase Infer(SExprBase code, Environment env)
    {
        SExprBase Known(SExprBase type) => MapOf(("type", type), ("knowledge", new KeywordValue("known")));

        SExprBase Unknown(string because) => MapOf(("type", new Symbol("Any")), ("knowledge", new KeywordValue("unknown")),
            ("because", new StringValue(because)));

        return code switch
        {
            Symbol symbol => env.TryLookup(symbol.Name, out var value)
                ? Known(TypeOf(value))
                : Unknown(Missing(symbol)),
            List { Count: 2, First: Symbol { Name: "quote" } } quoted => Known(TypeOf(quoted[1])),
            List { IsEmpty: false, First: Symbol head } => Unknown(env.TryLookup(head.Name, out _) || SpecialFormOf(head.Name) is not null
                ? $"{head.Name} does not say what it returns"
                : Missing(head)),
            List { IsEmpty: false } => Unknown("what is called is only known when it runs"),
            _ => Known(TypeOf(code))
        };
    }

    // A name with a dot, a colon or a capital is .NET's, which is not looked into here.
    private static string Missing(Symbol name) =>
        name.Package is not null || name.Name.Contains('.') || name.Name.Length > 0 && char.IsUpper(name.Name[0])
            ? "what a .NET member gives is not known"
            : $"{name.Name} is not defined";

    private static MapValue MapOf(params (string Key, SExprBase? Value)[] entries) => new(entries
        .Where(e => e.Value is not null)
        .ToImmutableDictionary(e => (SExprBase)new KeywordValue(e.Key), e => e.Value!));
}
