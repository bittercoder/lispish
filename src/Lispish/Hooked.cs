using System.Runtime.CompilerServices;

namespace Lispish;

internal static class Hooked
{
    [ModuleInitializer]
    internal static void Set()
    {
        Hooks.Shown = Blame.Shown;
        Hooks.Explain = static (blame, mapped) => blame.Explain(mapped);
        Hooks.ExpressionAt = static at =>
            SourceStore.Find(at) is { } source && Fix.OffsetOf(source.Text, at) is { } offset
            && Parser.EndOfExpression(source.Text, offset) is { } end
                ? source.Text[offset..end]
                : null;
    }
}
