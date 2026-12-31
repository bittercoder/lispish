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
            var entries = new System.Collections.Generic.List<(string, SExprBase)>
            {
                ("title", new StringValue(finding.Whole?.Title ?? finding.Message)),
                ("message", new StringValue(finding.Message))
            };
            if (finding.Hint is { Length: > 0 } hint) entries.Add(("hint", new StringValue(hint)));
            if (finding.Fixes is [{ Confidence: Confidence.Likely, Edits: [var edit] }] && Parser.ParseAll(edit.Text) is [var meant])
                entries.Add(("meant", meant));
            return Entries([.. entries]);
        }
    }

    internal SExprBase Infer(SExprBase code, Environment env)
    {
        SExprBase Known(SExprBase type) => Entries(("type", type), ("knowledge", new KeywordValue("known")));

        SExprBase Unknown(string because) => Entries(("type", new Symbol("Any")), ("knowledge", new KeywordValue("unknown")),
            ("because", new StringValue(because)));

        // What goes through the type variables of a signature is worked out from what is given.
        if (code is List { IsEmpty: false, First: Symbol called } call && ResultOfCall(called, env)?.Result is { } generic
            && Unify.HasVariables(generic))
            return new Inference(new SessionTypes(this, env)).TypeOf(call) is { } worked
                ? Known(Parser.ParseAll(worked.Type.ToString())[0])
                : Unknown($"what {called.Name} gives depends on what it is given, which is not known");

        return code switch
        {
            Symbol symbol => env.TryLookup(symbol.Name, out var value)
                ? Known(TypeOf(value))
                : Unknown(Missing(symbol)),
            List { Count: 2, First: Symbol { Name: "quote" } } quoted => Known(TypeOf(quoted[1])),
            List { IsEmpty: false, First: Symbol head } => ResultOfCall(head, env) is { } result
                ? Entries(("type", Parser.ParseAll(result.Result!.ToString())[0]),
                    ("knowledge", new KeywordValue(result.Knowledge == Knowledge.Known ? "known" : "checked")))
                : Unknown(env.TryLookup(head.Name, out _) || SpecialFormOf(head.Name) is not null
                    ? $"{head.Name} does not say what it returns"
                    : Missing(head)),
            List { IsEmpty: false } => Unknown("what is called is only known when it runs"),
            _ => Known(TypeOf(code))
        };
    }

    // The names of a session as inference asks of them.
    private sealed class SessionTypes(Evaluator evaluator, Environment env) : ITypeSource
    {
        public Inferred? Declared(Symbol name) =>
            env.TryLookup(name.Name, out var value) && TypeOf(value) is Symbol type && BuiltInType.All.ContainsKey(type.Name)
                ? new(new NamedType(type.Name))
                : null;

        public int? BindingOf(Symbol name) => null;

        public Callable? CalleeOf(Symbol head)
        {
            if (SpecialFormOf(head.Name) is not null || !env.TryLookup(head.Name, out var value)) return null;
            if (evaluator.ResultOfCall(head, env) is not { } signature) return null;
            return value is ClosureValue closure && !evaluator.IsLibrarys(Unprefixed(head.Name), value)
                ? new Callable.Program(closure)
                : new Callable.Library(signature);
        }

        public bool IsLanguage(Symbol head) => false;

        public Inferred? ResultOf(Symbol head) => null;

        public TypeExpr? ReadType(SExprBase type) => null;

        public void Report(string message, SourcePosition at, string label, Inferred origin, string hint)
        {
        }
    }

    // The signature of what a name calls, where it says what it returns.
    private CallSignature? ResultOfCall(Symbol head, Environment env)
    {
        if (SpecialFormOf(head.Name) is not null || !env.TryLookup(head.Name, out var value)) return null;
        var signature = value switch
        {
            MacroValue { Returns: { } returns } => new CallSignature(head.Name, []).Returning(returns.Type),
            _ => SignatureOfValue(head.Name, value) is { } found
                ? IsLibrarys(Unprefixed(head.Name), value) ? LibraryTypes.Apply(Unprefixed(head.Name), found) : found
                : null
        };
        // What an async function declares is what await gives, and the call itself gives a task.
        return signature is { Result: not null, IsAwaited: false } ? signature : null;
    }

    // A name with a dot, a colon or a capital is .NET's, which is not looked into here.
    private static string Missing(Symbol name) =>
        name.Package is not null || name.Name.Contains('.') || name.Name.Length > 0 && char.IsUpper(name.Name[0])
            ? "what a .NET member gives is not known"
            : $"{name.Name} is not defined";

}
