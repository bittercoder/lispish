using System.Text;
using System.Text.Json.Nodes;

namespace Lispish.LanguageServer;

/// <summary>JSON-RPC messages framed with a Content-Length header, as the Language Server Protocol sends them.</summary>
internal sealed class JsonRpc(Stream input, Stream output)
{
    private readonly object _writing = new();

    /// <summary>
    /// Takes standard input and output for the protocol. Anything else that reads them afterwards finds nothing, and
    /// what it writes goes to standard error.
    /// </summary>
    public static JsonRpc OnStandardStreams()
    {
        var (input, output) = StandardStreams.Take();
        Console.SetIn(TextReader.Null);
        Console.SetOut(Console.Error);
        return new JsonRpc(input, output);
    }

    /// <summary>The next message, or null when the input has ended.</summary>
    public JsonNode? Read()
    {
        var length = -1;
        while (true)
        {
            var line = ReadHeaderLine();
            if (line is null) return null;
            if (line.Length == 0)
            {
                if (length < 0) continue; // a blank line with no header before it
                break;
            }

            var colon = line.IndexOf(':');
            if (colon > 0 && line[..colon].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                length = int.Parse(line[(colon + 1)..].Trim());
        }

        var body = new byte[length];
        for (var read = 0; read < length;)
        {
            var count = input.Read(body, read, length - read);
            if (count == 0) return null;
            read += count;
        }

        return JsonNode.Parse(body);
    }

    public void Write(JsonNode message)
    {
        var body = Encoding.UTF8.GetBytes(message.ToJsonString());
        lock (_writing)
        {
            try
            {
                output.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
                output.Write(body);
                output.Flush();
            }
            catch (IOException)
            {
                // The client has gone, and reading from it will find that the input has ended.
            }
        }
    }

    // A header line without its line break, or null at the end of the input.
    private string? ReadHeaderLine()
    {
        var line = new StringBuilder();
        while (true)
        {
            var b = input.ReadByte();
            if (b < 0) return line.Length == 0 ? null : line.ToString();
            if (b == '\n') return line.ToString().TrimEnd('\r');
            line.Append((char)b);
        }
    }
}
