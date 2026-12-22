namespace Lispish.LanguageServer;

/// <summary>A reference to the output of a node, as written after :in: its id, the port it reads, and where it is written.</summary>
internal sealed record FlowRef(string From, string? Port, int? Buffer, string? Overflow, string? Into, int Start, int End);

/// <summary>A node of a flow form as it is written: where, and what it reads.</summary>
internal sealed record FlowNode(string Id, string Kind, string Op, string Label, string Detail, int Start, int End, int IdStart, int IdEnd,
    IReadOnlyList<FlowRef> In);

/// <summary>A problem a flow form has, which the graph's validation would report, with where to show it.</summary>
internal sealed record FlowProblem(string Code, string Message, int Start, int End, bool IsWarning);

/// <summary>A flow or pipeline form of a document: its nodes and what is wrong with it, found from the text alone.</summary>
internal sealed record FlowForm(string Name, bool IsPipeline, int Start, int End, int NameStart, int NameEnd,
    IReadOnlyList<FlowNode> Nodes, IReadOnlyList<FlowProblem> Problems);

internal static class Flows
{
    public static IReadOnlyList<FlowForm> Find(string text) => [];

    public static string Mermaid(FlowForm form) => "";
}
