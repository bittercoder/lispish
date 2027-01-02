using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Lispish;

/// <summary>
/// A diagnostic as data, for programs that run Lispish to read: one JSON object on one line. Lines and columns count
/// from 1, columns in UTF-16 characters, and an end is just past the last character. The shape is described in
/// site/errors-as-json.md.
/// </summary>
public static class DiagnosticJson
{
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <param name="source">What reported it: "script", "process", "async" or "callback".</param>
    /// <param name="process">The process that crashed, as Lispish writes it.</param>
    public static string Render(Exception error, string source = "script", string? process = null) =>
        Render(error, source, json =>
        {
            if (process is not null) json.WriteString("process", process);
        });

    /// <summary>The failure of a flow that nothing waited for or looked at.</summary>
    internal static string FlowFailed(Exception error, string flow, string node) => Render(error, "flow", json =>
    {
        json.WriteString("flow", flow);
        json.WriteString("node", node);
    });

    /// <summary>The failure of a task of go, ch/each or ch/sink that nothing looked at.</summary>
    internal static string TaskFailed(Exception error, Diagnostic diagnostic, string task) =>
        Render(error, "task", json => json.WriteString("task", task), diagnostic);

    // What only some sources have comes after the source.
    private static string Render(Exception error, string source, Action<Utf8JsonWriter> of, Diagnostic? said = null)
    {
        var diagnostic = said ?? error switch
        {
            EvalException e => e.Diagnostic,
            ParseException e => e.Diagnostic,
            _ => new Diagnostic(error.Message)
        };
        var message = error switch
        {
            EvalException e => e.Detail,
            ParseException e => e.Detail,
            _ => error.Message
        };
        return Write(json =>
        {
            json.WriteString("severity", "error");
            json.WriteString("source", source);
            of(json);
            json.WriteString("title", diagnostic.Title);
            json.WriteString("message", message);
            Body(json, diagnostic);
        });
    }

    /// <summary>What <c>lispish check</c> found: an error or a warning, with its places.</summary>
    internal static string Finding(Diagnostic diagnostic, string? message = null) => Write(json =>
    {
        json.WriteString("severity", diagnostic.IsWarning ? "warning" : "error");
        json.WriteString("source", "check");
        json.WriteString("title", diagnostic.Title);
        json.WriteString("message", message ?? diagnostic.Title);
        Body(json, diagnostic);
    });

    /// <summary>A warning that has no place in the source.</summary>
    public static string Warning(string message) => Write(json =>
    {
        json.WriteString("severity", "warning");
        json.WriteString("source", "script");
        json.WriteString("title", message);
        json.WriteString("message", message);
        Body(json, new Diagnostic(message));
    });

    private static string Write(Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, Options))
        {
            json.WriteStartObject();
            body(json);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void Body(Utf8JsonWriter json, Diagnostic diagnostic)
    {
        json.WriteStartArray("labels");
        if (diagnostic.Primary is { At.IsKnown: true } primary) Label(json, diagnostic, primary, true);
        foreach (var label in diagnostic.Secondary.Where(l => l.At.IsKnown)) Label(json, diagnostic, label, false);
        json.WriteEndArray();

        json.WriteString("explanation", diagnostic.Text);
        json.WriteString("expectedIntro", diagnostic.Expected is null ? null : diagnostic.ExpectedIntro);
        json.WriteString("expected", diagnostic.Expected);
        json.WriteString("actualIntro", diagnostic.Actual is null ? null : diagnostic.ActualIntro);
        json.WriteString("actual", diagnostic.Actual);
        json.WriteString("hint", diagnostic.Hint);

        json.WriteStartArray("fixes");
        foreach (var fix in diagnostic.Fixes)
        {
            json.WriteStartObject();
            json.WriteString("title", fix.Title);
            json.WriteString("confidence", fix.Confidence.ToString().ToLowerInvariant());
            json.WriteStartArray("edits");
            foreach (var edit in fix.Edits)
            {
                json.WriteStartObject();
                Range(json, diagnostic, edit.At, (_, start) => start + edit.Length);
                json.WriteString("newText", edit.Text);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        json.WriteEndArray();

        json.WriteStartArray("calls");
        foreach (var call in diagnostic.Calls)
        {
            json.WriteStartObject();
            json.WriteString("function", call.Function);
            json.WriteString("file", call.At.IsKnown ? FileOf(diagnostic, call.At) : null);
            if (call.At.IsKnown)
            {
                json.WriteNumber("line", call.At.Line);
                json.WriteNumber("column", call.At.Column);
            }

            // Calls with no function stand for ones that were left out of a long list.
            json.WriteNumber("times", call.Times);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    private static void Label(Utf8JsonWriter json, Diagnostic diagnostic, Label label, bool primary)
    {
        json.WriteStartObject();
        json.WriteBoolean("primary", primary);
        Range(json, diagnostic, label.At,
            (source, start) => label.Length > 0 ? start + label.Length : Parser.EndOfExpression(source, start) ?? start + 1);
        json.WriteString("text", label.Text);
        json.WriteEndObject();
    }

    // The path of a file, or null for what was typed or given.
    private static string? FileOf(Diagnostic diagnostic, SourcePosition at) =>
        (SourceStore.Find(at) ?? diagnostic.Source)?.Name ?? at.File;

    private static void Range(
        Utf8JsonWriter json, Diagnostic diagnostic, SourcePosition at, Func<SourceText, int, int> endOf)
    {
        json.WriteString("file", FileOf(diagnostic, at));
        json.WriteNumber("line", at.Line);
        json.WriteNumber("column", at.Column);
        var (line, column) = (at.Line, at.Column);
        if ((SourceStore.Find(at) ?? diagnostic.Source) is { Text: var text } source && Fix.OffsetOf(text, at) is { } start)
        {
            var end = Math.Clamp(endOf(source, start), start, text.Length);
            foreach (var c in text.AsSpan(start, end - start))
                (line, column) = c == '\n' ? (line + 1, 1) : (line, column + 1);
        }

        json.WriteNumber("endLine", line);
        json.WriteNumber("endColumn", column);
    }
}
