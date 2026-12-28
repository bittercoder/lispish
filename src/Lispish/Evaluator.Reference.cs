using System.Text;

namespace Lispish;

/// <summary>
/// A name of the language as a reference lists it.
/// </summary>
/// <param name="Kind">What it is: macro, function, special-form and so on, as names gives.</param>
/// <param name="Signature">How a call of it is written, or null if it has none (a type, for one).</param>
/// <param name="Doc">What it does, or null if that was not written.</param>
/// <param name="Area">The file of the core library that defines it; null if it is not defined in Lispish.</param>
/// <param name="Definition">Its code, formatted, if the core library defines it; null if it is built in.</param>
/// <param name="Expansion">For a macro, what a call that uses its own parameter names expands to, if that can be told.</param>
public sealed record ReferenceEntry(
    string Name, string Kind, string? Signature, string? Doc, string? Area, string? Definition, string? Expansion);

public sealed partial class Evaluator
{
    // What defines a name in a file of the core library: the first definition of it, and the file.
    private static readonly Lazy<Dictionary<string, (string Area, SExprBase Form)>> CoreDefinitions = new(() =>
    {
        var found = new Dictionary<string, (string, SExprBase)>();
        foreach (var file in Core.Files)
        foreach (var form in file.Forms)
            if (form is List { Count: >= 2 } list && list.First() is Symbol { Name: var head }
                && (DefinitionHeads.IsDefinition(head) || head is "defmacro" or "defgeneric" or "defexception" or "defunion" or "defprotocol" or "defrecord")
                && NameDefinedBy(list) is { } name)
                found.TryAdd(name, (file.Name, form));
        return found;
    });

    // The doc string in the formatted code, which the formatter cannot break, is laid over several lines, its words
    // lined up under the first one.
    private static string WrapDoc(string definition, string? doc, int width)
    {
        if (string.IsNullOrEmpty(doc)) return definition;
        var quoted = new StringValue(doc).ToSyntax();
        var at = definition.IndexOf(quoted, StringComparison.Ordinal);
        if (at < 0) return definition;
        var indent = at - (definition.LastIndexOf('\n', at) + 1);
        if (indent + quoted.Length <= width) return definition;

        var lines = new List<string>();
        var line = new StringBuilder("\"");
        var first = true;
        foreach (var word in quoted[1..^1].Split(' '))
        {
            // The first line starts at the indent, and the others one further in, under the first word.
            var used = (lines.Count == 0 ? indent : indent + 1) + line.Length + word.Length + 1;
            if (!first && used > width)
            {
                lines.Add(line.ToString());
                line.Clear();
                first = true;
            }

            line.Append(first ? "" : " ").Append(word);
            first = false;
        }

        lines.Add(line + "\"");
        return definition[..at] + string.Join("\n" + new string(' ', indent + 1), lines) + definition[(at + quoted.Length)..];
    }

    private static string? NameDefinedBy(List form) =>
        form.Skip(1).First() switch
        {
            Symbol symbol => symbol.Name,
            List { Count: > 0 } signature => (signature.First() as Symbol)?.Name,
            _ => null
        };

    /// <summary>Every name the language has, which is what <c>names</c> lists, with what a reference says of each.</summary>
    public IReadOnlyList<ReferenceEntry> Reference() =>
    [
        // An exception the core library defines is a type, which names does not list.
        .. CoreDefinitions.Value
            .Where(d => d.Value.Form is List { Count: > 0 } form && form.First() is Symbol { Name: "defexception" })
            .Select(d => new ReferenceEntry(d.Key, "exception", null, null, d.Value.Area,
                Formatter.Format(d.Value.Form.ToSyntax(), null, _forms), null)),
        .. NamesIn(_replScope ?? _global)
            .Where(n => !IsRemovedName(n.Name))
            .OrderBy(n => n.Name, StringComparer.Ordinal)
            .ThenBy(n => n.Kind is "record-type" ? 0 : 1)
            .Select(n =>
            {
                CoreDefinitions.Value.TryGetValue(n.Name, out var core);
                var isCore = core.Form is not null && n.Kind is "function" or "macro" or "generic" or "value" or "protocol";
                return new ReferenceEntry(
                    n.Name, n.Kind, SignatureOf(n.Name, n.Kind), DocOf(n.Name),
                    isCore ? core.Area : null,
                    isCore ? WrapDoc(Formatter.Format(core.Form!.ToSyntax(), 88, _forms), DocOf(n.Name), 88) : null,
                    n.Kind == "macro" ? ExpansionOf(n.Name) : null);
            })
    ];

    private string? SignatureOf(string name, string kind) =>
        kind == "macro"
            ? !TakenInSession(name) && WrittenSignatures.TryGetValue(name, out var written) ? written
            : (_replScope ?? _global).Bindings().FirstOrDefault(b => b.Name == name).Value is MacroValue macro
                ? $"({name}{(macro.Parameters.Count > 0 ? " " + string.Join(" ", macro.Parameters.Select(BindingList.SuggestedPattern)) : "")})"
                : null
            : Describe(name) is { Signature: { } signature } ? signature : FormOf(name)?.Signature;

    // A call of the macro with its parameters as the arguments, such as (when test body-1 body-2), expanded once.
    private string? ExpansionOf(string name)
    {
        if ((_replScope ?? _global).Bindings().FirstOrDefault(b => b.Name == name).Value is not MacroValue macro) return null;
        try
        {
            var call = new List([new Symbol(name), .. ArgumentsFor(macro.Parameters)]);
            var expanded = Eval(new List(new Symbol("macroexpand-1"), new List(new Symbol("quote"), call)));
            return Equals(expanded, call) ? null : expanded.ToSyntax();
        }
        catch (Exception e) when (e is EvalException or InvalidOperationException)
        {
            return null;
        }
    }

    // The parameters as arguments: a parameter after & stands for two, and a list of parameters is a list of arguments.
    private static IEnumerable<SExprBase> ArgumentsFor(IEnumerable<SExprBase> parameters)
    {
        var rest = false;
        foreach (var parameter in parameters)
        {
            if (parameter is Symbol { Name: "&" }) { rest = true; continue; }
            var argument = BindingList.Items(parameter) is { } inner ? new List([.. ArgumentsFor(inner)]) : parameter;
            if (rest && parameter is Symbol symbol)
            {
                yield return new Symbol(symbol.Name + "-1");
                yield return new Symbol(symbol.Name + "-2");
            }
            else yield return argument;
            rest = false;
        }
    }
}
