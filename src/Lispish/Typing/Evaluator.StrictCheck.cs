using Lispish.LanguageServer;

namespace Lispish;

// What (strict) and (strict-check module) need of the evaluator.
public sealed partial class Evaluator
{
    internal void RequireTopLevel(List form, Environment written)
    {
        // A module's scope is not yet among those loaded while its own file runs, so it is told by its name.
        if (ScopeAround(written) != written && written.ModuleName is null) throw StrictOutOfPlace(form);
    }

    internal static EvalException StrictOutOfPlace(List form) =>
        new("strict: it goes at the top level of a file", form.Position)
        {
            Explain = _ => new Diagnostic("Strict mode out of place")
            {
                Primary = new Label(default, "strict mode is for a whole file"),
                Hint = "Write (strict) by itself at the top of the file, after (module ...) if there is one."
            }
        };

    internal SExprBase StrictCheck(Symbol? module, Environment written, SourcePosition at)
    {
        var found = new System.Collections.Generic.List<SExprBase>();
        if (module is null)
        {
            var scope = ScopeAround(written);
            // The texts that hold this and what is defined here, each once.
            var sources = scope.Bindings()
                .Select(b => b.Value as ClosureValue ?? (b.Value as BuiltinFunction)?.Async)
                .Where(c => c is not null && ReferenceEquals(c.Environment, scope) && c.Body.Length > 0)
                .Select(c => c!.Body[0].Position).Prepend(at)
                .Select(p => SourceStore.TextFrom(p)?.Source).OfType<SourceText>().DistinctBy(s => (object?)s.Name ?? s);
            var server = Server.ForCheck(() => this, session: scope).AsStrict();
            foreach (var source in sources)
                // A file is checked where it is, so that what it requires is found beside it.
                if (source.Name is { } file && File.Exists(file)) AddFile(server, file);
                else Add(server.CheckText("file:///check.lsp", source.Text), source.Text, null);
        }
        else
        {
            var (scope, path) = ModuleNamed(module.Name) ?? throw NoModule(module, "strict-check");
            if (!File.Exists(path))
                throw new EvalException($"strict-check: {module.Name} is not a file of yours", module.Position)
                {
                    Explain = _ => new Diagnostic("Nothing to check")
                    {
                        Primary = new Label(default, "this module is not read from a file"),
                        Hint = "Name a module of your own, one that require read from a .lsp file."
                    }
                };
            AddFile(Server.ForCheck(() => this, session: scope).AsStrict(), path);
        }

        return new List([.. found]);

        void AddFile(Server server, string path)
        {
            server.Reach(path);
            var (text, findings) = server.Check(path);
            Add(findings, text, path);
        }

        void Add(IReadOnlyList<Finding> findings, string text, string? file)
        {
            var index = new TextIndex(text);
            foreach (var finding in findings.Where(f => f.Code is "strict" or "incomplete-match" && f.Severity <= 2).OrderBy(f => f.Range.Start))
            {
                var entries = new System.Collections.Generic.List<(string, SExprBase)>();
                if (file is not null) entries.Add(("file", new StringValue(file)));
                entries.Add(("line", new IntValue(index.PositionOf(finding.Range.Start).Line + 1)));
                entries.Add(("title", new StringValue(finding.Whole?.Title ?? finding.Message)));
                entries.Add(("message", new StringValue(finding.Message)));
                if (finding.Hint is { Length: > 0 } hint) entries.Add(("hint", new StringValue(hint)));
                found.Add(Entries([.. entries]));
            }
        }
    }
}
