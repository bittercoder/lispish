using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lispish.Playground;

[assembly: SupportedOSPlatform("browser")]

namespace Lispish.Wasm;

/// <summary>
/// The playground as JavaScript calls it. What there is to show is given to a function, as a kind (printed, value,
/// error, clear or rich), a text and, for an error, how its parts are coloured as a JSON array (or, when it can be put
/// right, a JSON object {spans, fixes: [{title, source}]}) or, for rich output, a JSON
/// object {mediaType, updateId, bundle}; the text of a rich output is its plain-text fallback. These are given while the code runs and possibly after it has.
/// </summary>
public static partial class Exports
{
    private static Action<string, string, string>? _replOutput;
    private static readonly PlaygroundSession Repl;
    private static readonly PlaygroundChecker Checker = new();

    static Exports()
    {
        // There is no folder of the runtime's libraries to search here, so those likely to be wanted are named.
        PlaygroundSession.LoadAssemblies(
            "System.Collections",
            "System.Collections.Concurrent",
            "System.Collections.Immutable",
            "System.ComponentModel.Primitives",
            "System.Linq",
            "System.Net.Http",
            "System.Net.Primitives",
            "System.Private.Uri",
            "System.Private.Xml",
            "System.Private.Xml.Linq",
            "System.Runtime.Numerics",
            "System.Text.Json",
            "System.Text.RegularExpressions",
            "System.Threading.Channels");

        Repl = new PlaygroundSession(output => Send(_replOutput, output));
    }

    /// <summary>Runs an example on its own, with a limit on the steps it may take, or none if that is 0.</summary>
    [JSExport]
    public static Task RunAsync(
        string source, int steps, [JSMarshalAs<JSType.Function<JSType.String, JSType.String, JSType.String>>] Action<string, string, string> output) =>
        PlaygroundSession.RunOnceAsync(source, shown => Send(output, shown), steps > 0 ? steps : null);

    /// <summary>
    /// Runs input in the REPL, which keeps what earlier input defined. What is left running is heard from through the
    /// function given last.
    /// </summary>
    [JSExport]
    public static Task ReplRunAsync(
        string source, [JSMarshalAs<JSType.Function<JSType.String, JSType.String, JSType.String>>] Action<string, string, string> output)
    {
        _replOutput = output;
        return Repl.RunAsync(source);
    }

    /// <summary>
    /// Runs a program on its own and gives all of the run as JSON, for the page to step through: {steps, output, flow,
    /// truncated, failed, trees}. The watches are a JSON array of expressions. Each output is {kind, text, spans}, as a run
    /// gives them. A variable or watch says which of the trees is its value.
    /// </summary>
    [JSExport]
    public static async Task<string> RecordAsync(string source, string watches)
    {
        var recording = await PlaygroundSession.RecordAsync(source, JsonSerializer.Deserialize<string[]>(watches) ?? []);
        return JsonSerializer.Serialize(
            new
            {
                recording.Steps,
                output = recording.Output.Select(o => new { kind = Kind(o), text = o.Text, spans = Extra(o) }),
                recording.Flow,
                recording.Truncated,
                recording.Failed,
                recording.Trees
            },
            Recorded);
    }

    private static readonly JsonSerializerOptions Recorded =
        new(JsonSerializerOptions.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    [JSExport]
    public static void ReplReset() => Repl.Reset();

    /// <summary>The module the REPL is in, or null at the top level.</summary>
    [JSExport]
    public static string? ReplModuleName() => Repl.ModuleName;

    [JSExport]
    public static bool IsIncomplete(string source) => PlaygroundSession.IsIncomplete(source);

    /// <summary>The closing brackets to type at the cursor to finish what is open there, or null if something else is missing.</summary>
    [JSExport]
    public static string? Closers(string source, int cursor) => PlaygroundSession.Closers(source, cursor);

    /// <summary>
    /// What Parinfer makes of the text, as JSON: {text, cursor, success}. The mode is "indent", "paren" or "smart", which takes
    /// the text as it was before the edit and where the cursor was in it (or -1) to know what the edit was.
    /// </summary>
    [JSExport]
    public static string ApplyParinfer(string mode, string previous, string text, int cursor, int previousCursor)
    {
        var chosen = mode switch { "paren" => Lispish.Parinfer.Mode.Paren, "smart" => Lispish.Parinfer.Mode.Smart, _ => Lispish.Parinfer.Mode.Indent };
        var result = PlaygroundSession.ParinferTyped(chosen, previous.Length == 0 ? null : previous, text, cursor, previousCursor < 0 ? null : previousCursor);
        return JsonSerializer.Serialize(new { text = result.Text, cursor = result.Cursor, success = result.Success }, JsonSerializerOptions.Web);
    }

    /// <summary>The indentation for a new line at the cursor.</summary>
    [JSExport]
    public static string ParinferIndent(string text, int cursor) => Lispish.Parinfer.NextIndent(text, cursor);

    /// <summary>The code formatted to a width, or null if it does not parse.</summary>
    [JSExport]
    public static string? Format(string source, int width) => PlaygroundSession.Format(source, width);

    /// <summary>What could be typed at the cursor in the REPL, as JSON: {start, items}. All offers every name where none is started.</summary>
    [JSExport]
    public static string Complete(string source, int cursor, bool all)
    {
        var found = Repl.Complete(source, Math.Clamp(cursor, 0, source.Length), all);
        return JsonSerializer.Serialize(new { start = found.Start, items = found.Items, details = found.Items.Select((_, i) => found.Detail(i)), kinds = found.Items.Select((_, i) => found.Kind(i)) }, JsonSerializerOptions.Web);
    }

    /// <summary>
    /// How the calls around the cursor are written, innermost first, as a JSON array of {label, parameters: [[start, end]...],
    /// active, hint, result, name, start}. The array is empty outside a call.
    /// </summary>
    [JSExport]
    public static string Signatures(string source, int cursor) => JsonSerializer.Serialize(
        Repl.Signatures(source, Math.Clamp(cursor, 0, source.Length)).Select(call => new
        {
            label = call.Label,
            parameters = call.Parameters.Select(p => new[] { p.Start, p.End }),
            active = call.Active,
            hint = call.Hint,
            result = call.Result,
            name = call.Name,
            start = call.Start,
        }), JsonSerializerOptions.Web);

    /// <summary>All that is written of a name that completion offered, or an empty string if nothing is known of it.</summary>
    [JSExport]
    public static string Documentation(string name, string source, int cursor) =>
        Repl.Help(name, source, Math.Clamp(cursor, 0, source.Length)) is { } help ? JsonSerializer.Serialize(help, JsonSerializerOptions.Web) : "";

    /// <summary>What is wrong with a program, as JSON: an array of {start, length, severity, message, fixes: [{title, source}]}.</summary>
    [JSExport]
    public static string Check(string source) => JsonSerializer.Serialize(Checker.Check(source), JsonSerializerOptions.Web);

    /// <summary>What the name at an offset is, as JSON: {start, length, markdown}, or an empty string.</summary>
    [JSExport]
    public static string Hover(string source, int offset) =>
        Checker.Hover(source, offset) is { } hover ? JsonSerializer.Serialize(hover, JsonSerializerOptions.Web) : "";

    /// <summary>The highlighted parts of the text, as JSON: an array of {start, length, class}.</summary>
    [JSExport]
    public static string Highlight(string source) =>
        JsonSerializer.Serialize(Highlighting.Spans(source), JsonSerializerOptions.Web);

    private static void Send(Action<string, string, string>? output, PlaygroundOutput shown) =>
        output?.Invoke(Kind(shown), shown.Text, Extra(shown));

    private static string Kind(PlaygroundOutput shown) => shown.Kind.ToString().ToLowerInvariant();

    private static string Extra(PlaygroundOutput shown) =>
        shown.Kind == OutputKind.Rich
            ? JsonSerializer.Serialize(
                new { mediaType = shown.MediaType, updateId = shown.UpdateId, bundle = shown.Bundle }, JsonSerializerOptions.Web)
            : shown.Fixes.Count > 0
                ? JsonSerializer.Serialize(new { spans = shown.Spans, fixes = shown.Fixes }, JsonSerializerOptions.Web)
                : shown.Spans.Count == 0 ? "" : JsonSerializer.Serialize(shown.Spans, JsonSerializerOptions.Web);
}
