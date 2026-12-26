using System.Runtime.CompilerServices;

namespace Lispish;

internal static class Hooked
{
    [ModuleInitializer]
    internal static void Set()
    {
        Hooks.Shown = Blame.Shown;
        Hooks.Explain = static (blame, mapped) => blame.Explain(mapped);
        Hooks.ExpressionAt = SourceStore.ExpressionAt;
    }
}
