using Lispish;

namespace Lispish.Web;

/// <summary>Web support for Lispish: endpoints defined in .lsp files, served by ASP.NET Core and Wolverine.</summary>
public static class LispishWeb
{
    /// <summary>An evaluator that also has the web forms, such as <c>defendpoints</c>.</summary>
    public static Evaluator NewEvaluator() => throw new NotImplementedException();

    /// <summary>Starts serving what the evaluator has defined.</summary>
    public static Task<RunningServer> Start(Evaluator evaluator, string urls = "http://127.0.0.1:0") =>
        throw new NotImplementedException();
}

/// <summary>A server that is listening.</summary>
public sealed class RunningServer : IAsyncDisposable
{
    public Uri BaseAddress => throw new NotImplementedException();
    public IServiceProvider Services => throw new NotImplementedException();
    public ValueTask DisposeAsync() => throw new NotImplementedException();
}
