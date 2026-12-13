using System.Text;

namespace Lispish.Playground;

/// <summary>
/// The console belongs to the whole process, so it is replaced once, by a writer that gives what is written to the
/// session whose code is writing it. That is known by an AsyncLocal, which goes with the code to continuations, timers
/// and tasks that run after the evaluation that started them. Anything else is written where it was before.
/// </summary>
internal sealed class ConsoleRouter(TextWriter fallback) : TextWriter
{
    private static readonly AsyncLocal<Action<string>?> Sink = new();

    private static readonly Lazy<bool> Installed = new(() =>
    {
        Console.SetOut(new ConsoleRouter(Console.Out) { NewLine = "\n" });
        Console.SetError(new ConsoleRouter(Console.Error) { NewLine = "\n" });
        return true;
    });

    /// <summary>Sends what the calling async method writes, and what it starts, to the sink.</summary>
    public static void SendTo(Action<string> sink)
    {
        _ = Installed.Value;
        Sink.Value = sink;
    }

    public override Encoding Encoding => fallback.Encoding;

    public override void Write(char value) => Write(value.ToString());

    public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

    public override void Write(string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        if (Sink.Value is { } sink) sink(value);
        else fallback.Write(value);
    }

    // In one piece, rather than the text and then the end of the line.
    public override void WriteLine(string? value) => Write(value + NewLine);

    public override void Flush() => fallback.Flush();
}
