using System.Text;
using System.Text.Json.Nodes;
using Lispish.LanguageServer;

namespace Lispish.LanguageServer.Tests;

public class JsonRpcTests
{
    private static MemoryStream Framed(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        return new MemoryStream(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n").Concat(body).ToArray());
    }

    [Fact]
    public void ReadsOneFramedMessage()
    {
        var message = new JsonRpc(Framed("""{"jsonrpc":"2.0","id":1,"method":"ping"}"""), new MemoryStream()).Read();
        Assert.Equal("ping", (string?)message?["method"]);
    }

    [Fact]
    public void ReadsMultiByteBodiesByByteLength()
    {
        var message = new JsonRpc(Framed("""{"text":"λ→é"}"""), new MemoryStream()).Read();
        Assert.Equal("λ→é", (string?)message?["text"]);
    }

    [Fact]
    public void ReadsNullAtTheEndOfTheInput() =>
        Assert.Null(new JsonRpc(new MemoryStream(), new MemoryStream()).Read());

    [Fact]
    public void ReadsMessagesOneAfterAnother()
    {
        var both = new MemoryStream();
        Framed("""{"n":1}""").CopyTo(both);
        Framed("""{"n":2}""").CopyTo(both);
        both.Position = 0;
        var rpc = new JsonRpc(both, new MemoryStream());
        Assert.Equal(1, (int?)rpc.Read()?["n"]);
        Assert.Equal(2, (int?)rpc.Read()?["n"]);
        Assert.Null(rpc.Read());
    }

    [Fact]
    public void WritesAFramedMessage()
    {
        var output = new MemoryStream();
        new JsonRpc(new MemoryStream(), output).Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 7 });
        var written = Encoding.UTF8.GetString(output.ToArray());
        var json = """{"jsonrpc":"2.0","id":7}""";
        Assert.Equal($"Content-Length: {json.Length}\r\n\r\n{json}", written);
    }
}
