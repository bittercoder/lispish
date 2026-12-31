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

        switch (code)
        {
            case Symbol symbol:
                return env.TryLookup(symbol.Name, out var value) ? Known(TypeOf(value)) : Unknown(Missing(symbol));
            case List { Count: 2, First: Symbol { Name: "quote" } } quoted:
                return Known(TypeOf(quoted[1]));
            case List { IsEmpty: false, First: Symbol head }:
                var declared = ResultOfCall(head, env);
                // What goes through the type variables of a signature depends on what is given.
                var generic = declared?.Result is { } result && Unify.HasVariables(result);
                if (declared is not null && !generic)
                    return Entries(("type", Written(declared.Result!)),
                        ("knowledge", new KeywordValue(declared.Knowledge == Knowledge.Known ? "known" : "checked")));
                if (Server.ForCheck(() => this, session: env).TypeAt($"(do {code.ToSyntax()})", 0) is { } worked
                    && !worked.Type.Equals(TypeExpr.Any))
                    return Known(Written(worked.Type));
                return Unknown(generic ? $"what {head.Name} gives depends on what it is given, which is not known"
                    : env.TryLookup(head.Name, out _) || SpecialFormOf(head.Name) is not null
                        ? $"{head.Name} does not say what it returns"
                        : Missing(head));
            case List { IsEmpty: false }:
                return Unknown("what is called is only known when it runs");
            default:
                return Known(TypeOf(code));
        }

        static SExprBase Written(TypeExpr type) => Parser.ParseAll(type.ToString())[0];
    }

    // The built-in type of what a name holds, or null.
    internal static TypeExpr? TypeOfName(string name, Environment env) =>
        !env.TryLookup(name, out var value) ? null
        : value is FrameValue frame ? new NamedType("Frame", FrameSchema.Of(frame))
        : TypeOf(value) is Symbol type && BuiltInType.All.ContainsKey(type.Name) ? new NamedType(type.Name)
        : null;

    // The library's own name, such as lispish.frames/select, of what a name of a scope calls, or null.
    internal string? LibraryNameIn(Environment env, string name) =>
        !env.TryLookup(name, out var value) ? null
        : value is MacroValue { Environment.ModuleName: { } module } macro && Libraries.IsReserved(module) ? $"{module}/{macro.Name}"
        : LibraryNameOf(Unprefixed(name), value);

    // The signature of what a name calls, where it says what it returns.
    private CallSignature? ResultOfCall(Symbol head, Environment env)
    {
        if (SpecialFormOf(head.Name) is not null || !env.TryLookup(head.Name, out var value)) return null;
        var signature = value switch
        {
            MacroValue { Returns: { } returns } => new CallSignature(head.Name, []).Returning(returns.Type),
            _ => SignatureOfValue(head.Name, value) is { } found
                ? LibraryNameOf(Unprefixed(head.Name), value) is { } own ? LibraryTypes.Apply(own, found) : found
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
